using BiUM.Contract.Models;
using BiUM.Core.Authorization;
using BiUM.Core.Common.Configs;
using BiUM.Core.Common.Utils;
using BiUM.Core.Compensation;
using BiUM.Core.Constants;
using BiUM.Core.Database;
using BiUM.Core.MessageBroker;
using BiUM.Core.MessageBroker.EntityEvents;
using BiUM.Core.MessageBroker.Events;
using BiUM.Core.MessageBroker.RabbitMQ;
using BiUM.Core.Serialization;
using BiUM.Infrastructure.Common.Services;
using BiUM.Infrastructure.Services.MessageBroker.EntityEvents;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Infrastructure.Services.MessageBroker.RabbitMQ;

internal sealed class RabbitMQClient : IRabbitMQClient, IAsyncDisposable
{
    private static readonly ConcurrentDictionary<Type, EventAttribute?> _eventAttrCache = new();

    private static EventAttribute? GetEventAttribute(Type type)
        => _eventAttrCache.GetOrAdd(type, static t => t.GetCustomAttribute<EventAttribute>());

    private const string RetryCountHeader = "x-retry-count";
    private const string OriginalQueueHeader = "x-original-queue";
    private const string FailureReasonHeader = "x-failure-reason";
    private const string FailureTimestampHeader = "x-failure-timestamp";

    private const string DeadLetterExchange = "common.dlx";

    private const string DefaultContentType = "application/x-memorypack";
    private const string DefaultContentEncoding = "brotli";

    private static readonly HashSet<string> EventsExcludedFromPublishLog =
    [
        "AuditLogEvent",
        "ServiceCalledEvent"
    ];

    private readonly RabbitMQConnectionProvider _connectionProvider;
    private readonly RabbitMQPublisherChannelPool _publisherChannelPool;
    private readonly IRabbitMQSerializer _serializer;
    private readonly ICorrelationContextAccessor _correlationContextAccessor;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly ICorrelationContextSerializer _correlationContextSerializer;
    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly IDateTimeService _dateTimeService;
    private readonly BiAppOptions _appOptions;
    private readonly RabbitMqOptions _rabbitMqOptions;
    private readonly ILogger<RabbitMQClient> _logger;

    private readonly ConcurrentBag<IChannel> _consumerChannels = [];


    public RabbitMQClient(
        RabbitMQConnectionProvider connectionProvider,
        RabbitMQPublisherChannelPool publisherChannelPool,
        IRabbitMQSerializer serializer,
        ICorrelationContextAccessor correlationContextAccessor,
        IHttpContextAccessor httpContextAccessor,
        ICorrelationContextSerializer correlationContextSerializer,
        IServiceScopeFactory serviceScopeFactory,
        IDateTimeService dateTimeService,
        IOptions<BiAppOptions> appOptionsAccessor,
        IOptionsMonitor<RabbitMqOptions> rabbitMqClientOptionsMonitor,
        string rabbitMqClientKey,
        ILogger<RabbitMQClient> logger)
    {
        _connectionProvider = connectionProvider;
        _publisherChannelPool = publisherChannelPool;
        _serializer = serializer;
        _correlationContextAccessor = correlationContextAccessor;
        _httpContextAccessor = httpContextAccessor;
        _correlationContextSerializer = correlationContextSerializer;
        _serviceScopeFactory = serviceScopeFactory;
        _dateTimeService = dateTimeService;
        _appOptions = appOptionsAccessor.Value;
        _rabbitMqOptions = rabbitMqClientOptionsMonitor.Get(rabbitMqClientKey);
        _logger = logger;
    }

    private CorrelationContext? GetAmbientCorrelationContext()
    {
        if (_correlationContextAccessor.CorrelationContext is not null)
        {
            return _correlationContextAccessor.CorrelationContext;
        }

        var httpContext = _httpContextAccessor.HttpContext;

        if (httpContext is null)
        {
            return null;
        }

        var headerValue = httpContext.Request.Headers[HeaderKeys.CorrelationContext].ToString();

        if (string.IsNullOrEmpty(headerValue))
        {
            return null;
        }

        try
        {
            var bytes = Convert.FromBase64String(headerValue);

            return _correlationContextSerializer.Deserialize(bytes);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to deserialize CorrelationContext from header");

            return null;
        }
    }

    public Task PublishAsync<T>(T message, CancellationToken cancellationToken)
        where T : IBaseEvent
        => PublishCoreAsync(message, cancellationToken);

    public Task PublishAsync(IBaseEvent message, CancellationToken cancellationToken = default)
        => PublishCoreAsync(message, cancellationToken);

    public async Task PublishAfterCommitAsync<T>(T message, CancellationToken cancellationToken = default)
        where T : IBaseEvent
    {
        var sessionId = _correlationContextAccessor.CorrelationContext?.CompensationSessionId;

        if (sessionId is null || sessionId == Guid.Empty)
        {
            var afterCommitScope = AfterCommitEventScope.Current;

            if (afterCommitScope is not null)
            {
                afterCommitScope.Enqueue(message);

                return;
            }

            await PublishCoreAsync(message, cancellationToken);

            return;
        }

        var typeName = message.GetType().Name;

        using var scope = _serviceScopeFactory.CreateScope();

        var pendingEventStore = scope.ServiceProvider.GetService<IPendingEventStore>();

        if (pendingEventStore is null)
        {
            _logger.LogWarning(
                "PublishAfterCommitAsync: IPendingEventStore not resolvable, publishing {MessageType} immediately instead of deferring (session {SessionId})",
                typeName,
                sessionId);

            await PublishCoreAsync(message, cancellationToken);

            return;
        }

        EnsureEventTimestamps(message);

        var type = message.GetType();

        var payload = await _serializer.SerializeAsync(message!, type, cancellationToken);

        var eventClrTypeName = type.AssemblyQualifiedName ?? type.FullName!;
        var payloadArray = payload.ToArray();

        var unitOfWorkRunner = scope.ServiceProvider.GetService<ITransactionalUnitOfWorkRunner>();

        if (unitOfWorkRunner is not null)
        {
            await unitOfWorkRunner.RunAsync(
                () => pendingEventStore.AddAsync(sessionId.Value, eventClrTypeName, payloadArray, cancellationToken),
                cancellationToken);
        }
        else
        {
            await pendingEventStore.AddAsync(sessionId.Value, eventClrTypeName, payloadArray, cancellationToken);
        }
    }

    private async Task PublishCoreAsync(IBaseEvent message, CancellationToken cancellationToken)
    {
        if (!_rabbitMqOptions.Enable)
        {
            return;
        }

        EnsureEventTimestamps(message);

        var type = message.GetType();

        var eventAttribute = GetEventAttribute(type);

        var correlationContext = GetAmbientCorrelationContext() ?? CorrelationContext.Empty;

        if (message is CompensationSessionFinalizedEvent compensationSessionFinalized)
        {
            await PublishCompensationSessionFinalizedFanoutAsync(compensationSessionFinalized, correlationContext, cancellationToken);

            return;
        }

        if (message is EntityEvent entityEvent)
        {
            await PublishBroadcastFanoutAsync(
                message,
                type,
                _appOptions.Domain.ToLowerInvariant(),
                correlationContext,
                cancellationToken,
                EntityEventNames.GetMessageKey(entityEvent.Entity, entityEvent.Kind));

            return;
        }

        if (!string.IsNullOrWhiteSpace(eventAttribute?.Exchange)) // Commands: Multiple publishers to single consumer
        {
            var body = await _serializer.SerializeAsync(message, type, cancellationToken);

            var correlationContextData = await _serializer.SerializeAsync(correlationContext, cancellationToken: cancellationToken);

            var properties = new BasicProperties
            {
                AppId = _appOptions.Domain,
                Type = type.Name,
                ContentType = DefaultContentType,
                ContentEncoding = DefaultContentEncoding,
                Persistent = true,
                MessageId = GuidGenerator.New().ToString("N"),
                CorrelationId = correlationContext.CorrelationId.ToString("N"),
                Timestamp = new AmqpTimestamp(_dateTimeService.OffsetNow.ToUnixTimeSeconds()),
                Headers = new Dictionary<string, object?>()
            };

            properties.Headers[HeaderKeys.CorrelationContext] = correlationContextData.ToArray();
            properties.Headers[HeaderKeys.BiUMVersion] = Encoding.UTF8.GetBytes(VersionHelper.Version);
            properties.Headers[HeaderKeys.BiAppDomain] = Encoding.UTF8.GetBytes(_appOptions.Domain);

            var exchange = PrefixIfNecessary(eventAttribute.Exchange);
            var messageKey = type.Name.ToSnakeCase();
            var routingKey = $"{eventAttribute.Exchange}.{messageKey}";

            using var channel = await _publisherChannelPool.GetChannelAsync();

            await channel.Channel.ExchangeDeclareAsync(
                exchange: exchange,
                type: ExchangeType.Direct,
                durable: true,
                autoDelete: false,
                cancellationToken: cancellationToken);

            await channel.Channel.BasicPublishAsync(
                exchange: exchange,
                routingKey: routingKey,
                mandatory: false,
                basicProperties: properties,
                body: body,
                cancellationToken: cancellationToken);

            if (!EventsExcludedFromPublishLog.Contains(type.Name))
            {
                _logger.LogInformation("{MessageType} message published to exchange {Exchange} with routingKey {RoutingKey}",
                    type.Name,
                    exchange,
                    routingKey);
            }
        }
        else // Events: Single publisher to multiple consumers (broadcast)
        {
            await PublishBroadcastFanoutAsync(
                message,
                type,
                _appOptions.Domain.ToLowerInvariant(),
                correlationContext,
                cancellationToken);
        }
    }

    public async Task PublishToDomainAsync<T>(string domain, T message, CancellationToken cancellationToken)
        where T : IBaseEvent
    {
        if (!_rabbitMqOptions.Enable)
        {
            return;
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(domain);

        EnsureEventTimestamps(message);

        var type = message.GetType();

        var correlationContext = GetAmbientCorrelationContext() ?? CorrelationContext.Empty;

        if (message is CompensationSessionFinalizedEvent compensationSessionFinalized)
        {
            await PublishCompensationSessionFinalizedFanoutAsync(compensationSessionFinalized, correlationContext, cancellationToken);

            return;
        }

        var eventAttribute = GetEventAttribute(type);

        if (!string.IsNullOrWhiteSpace(eventAttribute?.Exchange))
        {
            throw new InvalidOperationException(
                $"PublishToDomainAsync is for broadcast events (empty [Event] Exchange). Type {type.Name} uses Exchange '{eventAttribute!.Exchange}'. Use PublishAsync instead.");
        }

        var normalizedDomain = domain.Trim().ToLowerInvariant();

        await PublishBroadcastFanoutAsync(message, type, normalizedDomain, correlationContext, cancellationToken);
    }

    public async Task StartConsumingAsync(Type eventType, Type handlerType, CancellationToken cancellationToken)
    {
        if (!_rabbitMqOptions.Enable)
        {
            return;
        }

        var eventAttribute = eventType.GetCustomAttribute<EventAttribute>();

        var consumerConcurrency = Math.Max((ushort)1, eventAttribute?.ConsumerConcurrency ?? 1);

        var channel = await CreateConsumerChannelAsync(consumerConcurrency, cancellationToken);

        Dictionary<string, object?>? queueArguments = null;

        string queueName;

        var localDomain = _appOptions.Domain.ToLowerInvariant();

        if (string.IsNullOrWhiteSpace(eventAttribute?.Exchange)) // Broadcast from this microservice identity (publish path uses fanout localDomain.{event})
        {
            var messageKey = eventType.Name.ToSnakeCase();
            var broadcastExchange = PrefixIfNecessary($"{localDomain}.{messageKey}");

            queueName = PrefixIfNecessary($"{localDomain}.{localDomain}.{messageKey}");

            await channel.ExchangeDeclareAsync(
                exchange: broadcastExchange,
                type: ExchangeType.Fanout,
                durable: true,
                autoDelete: false,
                cancellationToken: cancellationToken);

            if (_rabbitMqOptions.DeadLetterQueueEnabled)
            {
                queueArguments = new()
                {
                    ["x-dead-letter-exchange"] = DeadLetterExchange,
                    ["x-dead-letter-routing-key"] = queueName
                };
            }

            await channel.QueueDeclareAsync(
                queue: queueName,
                durable: true,
                exclusive: false,
                autoDelete: false,
                arguments: queueArguments,
                cancellationToken: cancellationToken);

            await channel.QueueBindAsync(
                queue: queueName,
                exchange: broadcastExchange,
                routingKey: string.Empty,
                cancellationToken: cancellationToken);

            _logger.LogInformation("Broadcast event queue {Queue} created and bound to fanout exchange {Exchange}",
                queueName,
                broadcastExchange);
        }
        else if (!string.Equals(eventAttribute.Exchange, localDomain, StringComparison.OrdinalIgnoreCase)) // Subscribe to another domain's broadcast (fanout publisherDomain.{event})
        {
            var messageKey = eventType.Name.ToSnakeCase();
            var publisherDomainSegment = eventAttribute.Exchange.ToLowerInvariant();

            var exchange = PrefixIfNecessary($"{publisherDomainSegment}.{messageKey}");

            queueName = PrefixIfNecessary($"{localDomain}.{publisherDomainSegment}.{messageKey}");

            await channel.ExchangeDeclareAsync(
                exchange: exchange,
                type: ExchangeType.Fanout,
                durable: true,
                autoDelete: false,
                cancellationToken: cancellationToken);

            if (_rabbitMqOptions.DeadLetterQueueEnabled)
            {
                queueArguments = new()
                {
                    ["x-dead-letter-exchange"] = DeadLetterExchange,
                    ["x-dead-letter-routing-key"] = queueName
                };
            }

            await channel.QueueDeclareAsync(
                queue: queueName,
                durable: true,
                exclusive: false,
                autoDelete: false,
                arguments: queueArguments,
                cancellationToken: cancellationToken);

            await channel.QueueBindAsync(
                queue: queueName,
                exchange: exchange,
                routingKey: string.Empty,
                cancellationToken: cancellationToken);

            _logger.LogInformation("Event queue {Queue} created and bound to foreign fanout exchange {Exchange}",
                queueName,
                exchange);
        }
        else // Hub: Multiple publishers → single logical consumer cluster (same exchange name string as Domain)
        {
            var exchange = PrefixIfNecessary(localDomain);
            var messageKey = eventType.Name.ToSnakeCase();
            var routingKey = $"{localDomain}.{messageKey}";

            queueName = PrefixIfNecessary($"{localDomain}.{messageKey}");

            await channel.ExchangeDeclareAsync(
                exchange: exchange,
                type: ExchangeType.Direct,
                durable: true,
                autoDelete: false,
                cancellationToken: cancellationToken);

            if (_rabbitMqOptions.DeadLetterQueueEnabled)
            {
                queueArguments = new()
                {
                    ["x-dead-letter-exchange"] = DeadLetterExchange,
                    ["x-dead-letter-routing-key"] = queueName
                };
            }

            await channel.QueueDeclareAsync(
                queue: queueName,
                durable: true,
                exclusive: false,
                autoDelete: false,
                arguments: queueArguments,
                cancellationToken: cancellationToken);

            await channel.QueueBindAsync(
                queue: queueName,
                exchange: exchange,
                routingKey: routingKey,
                cancellationToken: cancellationToken);

            _logger.LogInformation("Hub-direct message queue {Queue} created and bound to exchange {Exchange} with routing key {RoutingKey}",
                queueName,
                exchange,
                routingKey);
        }

        await StartQueueConsumerAsync(
            channel,
            queueName,
            queueArguments,
            eventType,
            eventType.Name,
            (serviceProvider, message, ct) =>
            {
                dynamic handler = serviceProvider.GetRequiredService(handlerType);
                dynamic typedMessage = message;

                return (Task)handler.HandleAsync(typedMessage, ct);
            },
            cancellationToken);
    }

    public async Task StartConsumingEntityEventsAsync(EntityEventSubscription subscription, CancellationToken cancellationToken)
    {
        if (!_rabbitMqOptions.Enable)
        {
            return;
        }

        var consumerConcurrency = Math.Max((ushort)1, subscription.ConsumerConcurrency);

        var channel = await CreateConsumerChannelAsync(consumerConcurrency, cancellationToken);

        var localDomain = _appOptions.Domain.ToLowerInvariant();
        var sourceDomain = subscription.SourceDomain.ToLowerInvariant();
        var messageKey = EntityEventNames.GetMessageKey(subscription.Entity, subscription.Kind);

        var exchange = PrefixIfNecessary($"{sourceDomain}.{messageKey}");
        var queueName = PrefixIfNecessary($"{localDomain}.{sourceDomain}.{messageKey}");

        Dictionary<string, object?>? queueArguments = null;

        await channel.ExchangeDeclareAsync(
            exchange: exchange,
            type: ExchangeType.Fanout,
            durable: true,
            autoDelete: false,
            cancellationToken: cancellationToken);

        if (_rabbitMqOptions.DeadLetterQueueEnabled)
        {
            queueArguments = new()
            {
                ["x-dead-letter-exchange"] = DeadLetterExchange,
                ["x-dead-letter-routing-key"] = queueName
            };
        }

        await channel.QueueDeclareAsync(
            queue: queueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: queueArguments,
            cancellationToken: cancellationToken);

        await channel.QueueBindAsync(
            queue: queueName,
            exchange: exchange,
            routingKey: string.Empty,
            cancellationToken: cancellationToken);

        _logger.LogInformation("Entity event queue {Queue} created and bound to fanout exchange {Exchange}",
            queueName,
            exchange);

        await StartQueueConsumerAsync(
            channel,
            queueName,
            queueArguments,
            typeof(EntityEvent),
            $"{subscription.SourceDomain}.{subscription.Entity}.{subscription.Kind}",
            (serviceProvider, message, ct) => EntityEventDispatcher.DispatchAsync(serviceProvider, subscription, (EntityEvent)message, _logger, ct),
            cancellationToken);
    }

    private async Task StartQueueConsumerAsync(
        IChannel channel,
        string queueName,
        Dictionary<string, object?>? queueArguments,
        Type messageType,
        string messageName,
        Func<IServiceProvider, object, CancellationToken, Task> dispatchAsync,
        CancellationToken cancellationToken)
    {
        var consumer = new AsyncEventingBasicConsumer(channel);

        consumer.ReceivedAsync += async (_, args) =>
        {
            using var serviceScope = _serviceScopeFactory.CreateScope();

            var scopedServiceProvider = serviceScope.ServiceProvider;

            var cancellationTokenSource = scopedServiceProvider.GetService<CancellationTokenSource>();

            var scopeCancellationToken = cancellationTokenSource?.Token ?? CancellationToken.None;

            var correlationContextAccessor = scopedServiceProvider.GetService<ICorrelationContextAccessor>();

            var rawBiUMVersion = GetHeaderValue(args.BasicProperties.Headers, HeaderKeys.BiUMVersion);
            var biUMVersion = rawBiUMVersion is not null ? Encoding.UTF8.GetString(rawBiUMVersion) : string.Empty;

            try
            {
                var rawAppDomain = GetHeaderValue(args.BasicProperties.Headers, HeaderKeys.BiAppDomain);
                var appDomain = rawAppDomain is not null ? Encoding.UTF8.GetString(rawAppDomain) : string.Empty;

                if (!EventsExcludedFromPublishLog.Contains(messageName))
                {
                    _logger.LogInformation("Event {EventType} received from {AppDomain}", messageName, appDomain);
                }

                var message =
                    await _serializer.DeserializeAsync(args.Body.ToArray(), messageType, scopeCancellationToken) ??
                    throw new SerializationException("Deserialized message is null");

                var rawCorrelationContext = GetHeaderValue(args.BasicProperties.Headers, HeaderKeys.CorrelationContext);

                var correlationContext =
                    rawCorrelationContext is not null
                        ? await _serializer.DeserializeAsync<CorrelationContext>(rawCorrelationContext, scopeCancellationToken)
                        : (message is IBaseEvent baseEvent && baseEvent.CorrelationId != Guid.Empty
                            ? new CorrelationContext
                            {
                                CorrelationId = baseEvent.CorrelationId,
                                ApplicationId = Guid.Empty,
                                LanguageId = CorrelationContext.DefaultLanguageId,
                            }
                            : CorrelationContext.Empty);

                if (message is not CompensationSessionFinalizedEvent)
                {
                    correlationContext = correlationContext?.WithoutCompensationSessionId();
                }

                correlationContextAccessor?.CorrelationContext = correlationContext;

                var unitOfWorkRunner = scopedServiceProvider.GetService<ITransactionalUnitOfWorkRunner>();

                if (unitOfWorkRunner is not null)
                {
                    await unitOfWorkRunner.RunAsync(() => dispatchAsync(scopedServiceProvider, message, scopeCancellationToken), scopeCancellationToken);
                }
                else
                {
                    await dispatchAsync(scopedServiceProvider, message, scopeCancellationToken);
                }

                await channel.BasicAckAsync(args.DeliveryTag, multiple: false, cancellationToken: scopeCancellationToken);
            }
            catch (Exception ex)
            {
                await HandleMessageErrorAsync(channel, args, queueName, ex, scopeCancellationToken);

                if (biUMVersion != VersionHelper.Version)
                {
                    _logger.LogError(
                        ex,
                        "Error handling {EventType}. Message received from another version of BiUM ({BiUMVersion}), current version is {CurrentBiUMVersion}",
                        messageName,
                        biUMVersion,
                        VersionHelper.Version);
                }
                else
                {
                    _logger.LogError(ex, "Error handling {EventType}", messageName);
                }
            }
        };

        if (_rabbitMqOptions.DeadLetterQueueEnabled)
        {
            var deadLetterQueueName = $"{queueName}.dlq";

            await channel.ExchangeDeclareAsync(
                exchange: DeadLetterExchange,
                type: ExchangeType.Direct,
                durable: true,
                autoDelete: false,
                cancellationToken: cancellationToken);

            await channel.QueueDeclareAsync(
                queue: deadLetterQueueName,
                durable: true,
                exclusive: false,
                autoDelete: false,
                arguments: queueArguments,
                cancellationToken: cancellationToken);

            await channel.QueueBindAsync(
                queue: deadLetterQueueName,
                exchange: DeadLetterExchange,
                routingKey: queueName,
                cancellationToken: cancellationToken);
        }

        await channel.BasicConsumeAsync(
            queue: queueName,
            autoAck: false,
            consumer: consumer,
            cancellationToken: cancellationToken);

        _logger.LogInformation("Started listening to {Queue}", queueName);
    }

    private async Task HandleMessageErrorAsync(
        IChannel channel,
        BasicDeliverEventArgs args,
        string queueName,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var retryCount = GetRetryCount(args.BasicProperties);

        if (retryCount >= _rabbitMqOptions.MaxRetryCount)
        {
            if (_rabbitMqOptions.DeadLetterQueueEnabled)
            {
                try
                {
                    var properties = new BasicProperties(args.BasicProperties)
                    {
                        Persistent = true
                    };

                    properties.Headers ??= new Dictionary<string, object?>();
                    properties.Headers[OriginalQueueHeader] = queueName;
                    properties.Headers[FailureReasonHeader] = exception.Message;
                    properties.Headers[FailureTimestampHeader] = _dateTimeService.OffsetNow.ToUnixTimeSeconds();

                    await channel.BasicPublishAsync(
                        exchange: DeadLetterExchange,
                        routingKey: queueName,
                        mandatory: false,
                        basicProperties: properties,
                        body: args.Body,
                        cancellationToken: cancellationToken);

                    await channel.BasicAckAsync(args.DeliveryTag, multiple: false, cancellationToken: cancellationToken);

                    _logger.LogWarning(
                        "Message sent to DLX after {RetryCount} retries. Queue: {Queue}, Error: {Error}",
                        retryCount,
                        queueName,
                        exception.Message);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to send message to DLX. Requeuing message.");

                    await channel.BasicNackAsync(
                        args.DeliveryTag,
                        multiple: false,
                        requeue: true,
                        cancellationToken: cancellationToken);
                }
            }
            else
            {
                // No DLX configured, reject without requeue
                await channel.BasicNackAsync(
                    args.DeliveryTag,
                    multiple: false,
                    requeue: false,
                    cancellationToken: cancellationToken);

                _logger.LogWarning("Message rejected after {RetryCount} retries (no DLX configured). Queue: {Queue}",
                    retryCount,
                    queueName);
            }
        }
        else
        {
            var properties = new BasicProperties(args.BasicProperties)
            {
                Persistent = true
            };

            SetRetryCount(properties, retryCount + 1);

            await channel.BasicPublishAsync(
                exchange: string.Empty,
                routingKey: queueName,
                mandatory: false,
                basicProperties: properties,
                body: args.Body, cancellationToken: cancellationToken);

            await channel.BasicAckAsync(args.DeliveryTag, multiple: false, cancellationToken: cancellationToken);

            _logger.LogInformation("Message requeued (retry {RetryCount}/{MaxRetryCount}). Queue: {Queue}",
                retryCount + 1,
                _rabbitMqOptions.MaxRetryCount,
                queueName);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _logger.LogInformation("RabbitMQClient disposed");

        foreach (var channel in _consumerChannels)
        {
            try
            {
                if (channel.IsOpen)
                {
                    await channel.CloseAsync();
                }

                await channel.DisposeAsync();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error closing consumer channel");
            }
        }

        _consumerChannels.Clear();
    }

    private async Task<IChannel> CreateConsumerChannelAsync(ushort consumerConcurrency, CancellationToken cancellationToken)
    {
        var connection = await _connectionProvider.GetConsumerConnectionAsync();

        var channelOptions = new CreateChannelOptions(
            publisherConfirmationsEnabled: false,
            publisherConfirmationTrackingEnabled: false,
            consumerDispatchConcurrency: consumerConcurrency);

        var channel = await connection.CreateChannelAsync(channelOptions, cancellationToken);

        if (consumerConcurrency > 1)
        {
            await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: consumerConcurrency, global: false, cancellationToken: cancellationToken);
        }

        channel.ChannelShutdownAsync += (_, args) =>
        {
            _logger.LogWarning("RabbitMQ consumer channel shutdown: {Reason}", args.ReplyText);

            return Task.CompletedTask;
        };

        _consumerChannels.Add(channel);

        return channel;
    }

    private string PrefixIfNecessary(string name) =>
        string.IsNullOrWhiteSpace(_rabbitMqOptions.Prefix)
            ? name
            : $"{_rabbitMqOptions.Prefix}.{name}";

    private static int GetRetryCount(IReadOnlyBasicProperties properties)
    {
        if (properties.Headers?.TryGetValue(RetryCountHeader, out var value) != true)
        {
            return 0;
        }

        return value switch
        {
            byte[] bytes => int.Parse(Encoding.UTF8.GetString(bytes)),
            int count => count,
            _ => 0
        };
    }

    private static void SetRetryCount(IBasicProperties properties, int count)
    {
        properties.Headers ??= new Dictionary<string, object?>();
        properties.Headers[RetryCountHeader] = count;
    }

    private async Task PublishBroadcastFanoutAsync(
        IBaseEvent message,
        Type type,
        string fanoutPublisherDomainLower,
        CorrelationContext correlationContext,
        CancellationToken cancellationToken,
        string? messageKeyOverride = null)
    {
        var body = await _serializer.SerializeAsync(message, type, cancellationToken);

        var correlationContextData = await _serializer.SerializeAsync(correlationContext, cancellationToken: cancellationToken);

        var properties = new BasicProperties
        {
            AppId = _appOptions.Domain,
            Type = type.Name,
            ContentType = DefaultContentType,
            ContentEncoding = DefaultContentEncoding,
            Persistent = true,
            MessageId = GuidGenerator.New().ToString("N"),
            CorrelationId = correlationContext.CorrelationId.ToString("N"),
            Timestamp = new AmqpTimestamp(_dateTimeService.OffsetNow.ToUnixTimeSeconds()),
            Headers = new Dictionary<string, object?>()
        };

        properties.Headers[HeaderKeys.CorrelationContext] = correlationContextData.ToArray();
        properties.Headers[HeaderKeys.BiUMVersion] = Encoding.UTF8.GetBytes(VersionHelper.Version);
        properties.Headers[HeaderKeys.BiAppDomain] = Encoding.UTF8.GetBytes(_appOptions.Domain);

        var messageKey = messageKeyOverride ?? type.Name.ToSnakeCase();
        var exchange = PrefixIfNecessary($"{fanoutPublisherDomainLower}.{messageKey}");

        using var channel = await _publisherChannelPool.GetChannelAsync();

        await channel.Channel.ExchangeDeclareAsync(
            exchange: exchange,
            type: ExchangeType.Fanout,
            durable: true,
            autoDelete: false,
            cancellationToken: cancellationToken);

        await channel.Channel.BasicPublishAsync(
            exchange: exchange,
            routingKey: string.Empty,
            mandatory: false,
            basicProperties: properties,
            body: body,
            cancellationToken: cancellationToken);

        if (!EventsExcludedFromPublishLog.Contains(type.Name))
        {
            _logger.LogInformation("{MessageType} message broadcasted to fanout exchange {Exchange}",
                type.Name,
                exchange);
        }
    }

    private async Task PublishCompensationSessionFinalizedFanoutAsync(
        CompensationSessionFinalizedEvent message,
        CorrelationContext correlationContext,
        CancellationToken cancellationToken)
    {
        var body = await _serializer.SerializeAsync(message, cancellationToken: cancellationToken);

        var correlationContextData = await _serializer.SerializeAsync(correlationContext, cancellationToken: cancellationToken);

        var properties = new BasicProperties
        {
            AppId = _appOptions.Domain,
            Type = nameof(CompensationSessionFinalizedEvent),
            ContentType = DefaultContentType,
            ContentEncoding = DefaultContentEncoding,
            Persistent = true,
            MessageId = GuidGenerator.New().ToString("N"),
            CorrelationId = correlationContext.CorrelationId.ToString("N"),
            Timestamp = new AmqpTimestamp(_dateTimeService.OffsetNow.ToUnixTimeSeconds()),
            Headers = new Dictionary<string, object?>()
        };

        properties.Headers[HeaderKeys.CorrelationContext] = correlationContextData.ToArray();
        properties.Headers[HeaderKeys.BiUMVersion] = Encoding.UTF8.GetBytes(VersionHelper.Version);
        properties.Headers[HeaderKeys.BiAppDomain] = Encoding.UTF8.GetBytes(_appOptions.Domain);

        var messageKey = nameof(CompensationSessionFinalizedEvent).ToSnakeCase();
        var exchange = PrefixIfNecessary($"compensation.{messageKey}");

        using var channel = await _publisherChannelPool.GetChannelAsync();

        await channel.Channel.ExchangeDeclareAsync(
            exchange: exchange,
            type: ExchangeType.Fanout,
            durable: true,
            autoDelete: false,
            cancellationToken: cancellationToken);

        await channel.Channel.BasicPublishAsync(
            exchange: exchange,
            routingKey: string.Empty,
            mandatory: false,
            basicProperties: properties,
            body: body,
            cancellationToken: cancellationToken);

        if (!EventsExcludedFromPublishLog.Contains(nameof(CompensationSessionFinalizedEvent)))
        {
            _logger.LogInformation("{MessageType} message broadcasted to fanout exchange {Exchange}",
                nameof(CompensationSessionFinalizedEvent),
                exchange);
        }
    }

    private void EnsureEventTimestamps<T>(T message) where T : IBaseEvent
    {
        message.Created = _dateTimeService.Today;
        message.CreatedTime = _dateTimeService.TimeNow;

        if (message.CorrelationId == Guid.Empty)
        {
            message.CorrelationId = GetAmbientCorrelationContext()?.CorrelationId ?? Guid.Empty;
        }
    }

    private static byte[]? GetHeaderValue(IDictionary<string, object?>? headers, string key)
    {
        if (headers is null)
        {
            return null;
        }

        if (!headers.TryGetValue(key, out var value))
        {
            return null;
        }

        return value switch
        {
            byte[] bytes => bytes,
            ArraySegment<byte> segment => segment.ToArray(),
            _ => null
        };
    }
}