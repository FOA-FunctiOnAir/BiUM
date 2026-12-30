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
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Infrastructure.Services.MessageBroker.RabbitMQ;

internal sealed class RabbitMQClient : IRabbitMQClient, IRabbitMQConsumerSupervisor, IAsyncDisposable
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

    private const ushort DefaultPrefetchCount = 100;
    private const int DefaultBatchSize = 500;
    private const int MaxBatchSize = 5000;
    private const int DefaultBatchWindowMs = 1000;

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

    private readonly ConcurrentDictionary<string, RabbitMQConsumerRegistration> _consumers = new(StringComparer.Ordinal);

    private volatile bool _disposed;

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

    private CancellationTokenSource CreatePublishTimeout(CancellationToken cancellationToken)
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        source.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, _rabbitMqOptions.PublishTimeoutSeconds)));

        return source;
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
                afterCommitScope.Enqueue(message, GetAmbientCorrelationContext());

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

        if (eventAttribute is { Broadcast: true } && !string.IsNullOrWhiteSpace(eventAttribute.Exchange))
        {
            await PublishBroadcastFanoutAsync(
                message,
                type,
                eventAttribute.Exchange.Trim().ToLowerInvariant(),
                correlationContext,
                cancellationToken);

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

            using var publishTimeout = CreatePublishTimeout(cancellationToken);
            using var channel = await _publisherChannelPool.GetChannelAsync();

            await EnsurePublisherExchangeAsync(channel.Channel, exchange, ExchangeType.Direct, publishTimeout.Token);

            await channel.Channel.BasicPublishAsync(
                exchange: exchange,
                routingKey: routingKey,
                mandatory: false,
                basicProperties: properties,
                body: body,
                cancellationToken: publishTimeout.Token);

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

        var key = $"event:{eventType.FullName}:{handlerType.FullName}";

        var registration = _consumers.GetOrAdd(
            key,
            static (k, state) => new RabbitMQConsumerRegistration(k, ct => state.Client.StartEventConsumerAsync(state.EventType, state.HandlerType, ct)),
            (Client: this, EventType: eventType, HandlerType: handlerType));

        await StartRegistrationAsync(registration, throwOnFailure: true, cancellationToken);
    }

    public async Task StartConsumingEntityEventsAsync(EntityEventSubscription subscription, CancellationToken cancellationToken)
    {
        if (!_rabbitMqOptions.Enable)
        {
            return;
        }

        var key = $"entity:{subscription.SourceDomain}.{subscription.Entity}.{subscription.Kind}:{subscription.HandlerImplementationType.FullName}";

        var registration = _consumers.GetOrAdd(
            key,
            static (k, state) => new RabbitMQConsumerRegistration(k, ct => state.Client.StartEntityEventConsumerAsync(state.Subscription, ct)),
            (Client: this, Subscription: subscription));

        await StartRegistrationAsync(registration, throwOnFailure: true, cancellationToken);
    }

    public async Task EnsureConsumersAsync(CancellationToken cancellationToken)
    {
        if (_disposed)
        {
            return;
        }

        foreach (var registration in _consumers.Values)
        {
            if (cancellationToken.IsCancellationRequested || _disposed)
            {
                return;
            }

            if (registration.IsActive)
            {
                continue;
            }

            var now = _dateTimeService.OffsetNow;

            if (registration.InactiveSince is null)
            {
                registration.InactiveSince = now;

                _logger.LogWarning("RabbitMQ consumer {ConsumerKey} is not active; restarting it", registration.Key);
            }

            if (now < registration.NextAttemptAt)
            {
                continue;
            }

            await StartRegistrationAsync(registration, throwOnFailure: false, cancellationToken);
        }
    }

    public RabbitMQConsumerHealth GetConsumerHealth()
    {
        var total = 0;
        var inactive = 0;
        DateTimeOffset? oldestInactiveSince = null;

        foreach (var registration in _consumers.Values)
        {
            total++;

            if (registration.IsActive)
            {
                continue;
            }

            inactive++;

            var since = registration.InactiveSince ?? _dateTimeService.OffsetNow;

            if (oldestInactiveSince is null || since < oldestInactiveSince)
            {
                oldestInactiveSince = since;
            }
        }

        return new RabbitMQConsumerHealth(total, inactive, oldestInactiveSince);
    }

    private async Task StartRegistrationAsync(RabbitMQConsumerRegistration registration, bool throwOnFailure, CancellationToken cancellationToken)
    {
        await registration.Gate.WaitAsync(cancellationToken);

        try
        {
            if (registration.IsActive || _disposed)
            {
                return;
            }

            if (registration.Session is not null)
            {
                await registration.Session.DisposeAsync();

                registration.Session = null;
            }

            try
            {
                registration.Session = await registration.StartAsync(cancellationToken);

                if (registration.FailureCount > 0 || registration.InactiveSince is not null)
                {
                    _logger.LogInformation("RabbitMQ consumer {ConsumerKey} restarted", registration.Key);
                }

                registration.FailureCount = 0;
                registration.InactiveSince = null;
                registration.NextAttemptAt = DateTimeOffset.MinValue;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                registration.FailureCount++;
                registration.InactiveSince ??= _dateTimeService.OffsetNow;
                registration.NextAttemptAt = _dateTimeService.OffsetNow + GetRetryDelay(registration.FailureCount);

                _logger.LogError(
                    ex,
                    "RabbitMQ consumer {ConsumerKey} could not be started (attempt {Attempt}); next attempt at {NextAttemptAt:O}",
                    registration.Key,
                    registration.FailureCount,
                    registration.NextAttemptAt);

                if (throwOnFailure)
                {
                    throw;
                }
            }
        }
        finally
        {
            registration.Gate.Release();
        }
    }

    private TimeSpan GetRetryDelay(int failureCount)
    {
        var maxDelaySeconds = Math.Max(1, _rabbitMqOptions.ConsumerRecoveryMaxDelaySeconds);
        var exponent = Math.Min(Math.Max(failureCount - 1, 0), 10);
        var delaySeconds = Math.Min(Math.Pow(2, exponent), maxDelaySeconds);

        return TimeSpan.FromSeconds(delaySeconds);
    }

    private async Task<RabbitMQConsumerSession> StartEventConsumerAsync(Type eventType, Type handlerType, CancellationToken cancellationToken)
    {
        var eventAttribute = GetEventAttribute(eventType);

        var isBatchHandler = RabbitMQUtils.IsBatchHandlerInterface(handlerType);

        var consumerConcurrency = isBatchHandler
            ? (ushort)1
            : Math.Max((ushort)1, eventAttribute?.ConsumerConcurrency ?? 1);

        var batchSize = isBatchHandler ? ResolveBatchSize(eventAttribute) : 0;

        var prefetchCount = ResolvePrefetchCount(eventAttribute?.PrefetchCount ?? 0, consumerConcurrency, batchSize);

        var channel = await CreateConsumerChannelAsync(consumerConcurrency, prefetchCount, cancellationToken);

        try
        {
            var (queueName, queueArguments) = await DeclareEventQueueAsync(channel, eventType, eventAttribute, cancellationToken);

            if (isBatchHandler)
            {
                return await StartBatchQueueConsumerAsync(
                    channel,
                    queueName,
                    queueArguments,
                    eventType,
                    handlerType,
                    batchSize,
                    ResolveBatchWindow(eventAttribute),
                    cancellationToken);
            }

            return await StartQueueConsumerAsync(
                channel,
                queueName,
                queueArguments,
                eventType,
                eventType.Name,
                (serviceProvider, message, ct) => DispatchToHandlersAsync(serviceProvider, handlerType, message, ct),
                cancellationToken);
        }
        catch
        {
            await CloseChannelQuietlyAsync(channel);

            throw;
        }
    }

    private async Task<(string QueueName, Dictionary<string, object?>? QueueArguments)> DeclareEventQueueAsync(
        IChannel channel,
        Type eventType,
        EventAttribute? eventAttribute,
        CancellationToken cancellationToken)
    {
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
        else if (eventAttribute.Broadcast || !string.Equals(eventAttribute.Exchange, localDomain, StringComparison.OrdinalIgnoreCase)) // Subscribe to another domain's broadcast (fanout publisherDomain.{event})
        {
            var messageKey = eventType.Name.ToSnakeCase();
            var publisherDomainSegment = eventAttribute.Exchange.Trim().ToLowerInvariant();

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

        return (queueName, queueArguments);
    }

    private async Task<RabbitMQConsumerSession> StartEntityEventConsumerAsync(EntityEventSubscription subscription, CancellationToken cancellationToken)
    {
        var consumerConcurrency = Math.Max((ushort)1, subscription.ConsumerConcurrency);

        var prefetchCount = ResolvePrefetchCount(0, consumerConcurrency, 0);

        var channel = await CreateConsumerChannelAsync(consumerConcurrency, prefetchCount, cancellationToken);

        try
        {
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

            return await StartQueueConsumerAsync(
                channel,
                queueName,
                queueArguments,
                typeof(EntityEvent),
                $"{subscription.SourceDomain}.{subscription.Entity}.{subscription.Kind}",
                (serviceProvider, message, ct) => EntityEventDispatcher.DispatchAsync(serviceProvider, subscription, (EntityEvent)message, _logger, ct),
                cancellationToken);
        }
        catch
        {
            await CloseChannelQuietlyAsync(channel);

            throw;
        }
    }

    private ushort ResolvePrefetchCount(ushort eventPrefetchCount, ushort consumerConcurrency, int batchSize)
    {
        var prefetchCount = eventPrefetchCount > 0
            ? eventPrefetchCount
            : _rabbitMqOptions.PrefetchCount > 0
                ? _rabbitMqOptions.PrefetchCount
                : DefaultPrefetchCount;

        var minimum = Math.Max(consumerConcurrency, batchSize > 0 ? batchSize * 2 : 0);

        return (ushort)Math.Min(ushort.MaxValue, Math.Max(prefetchCount, minimum));
    }

    private static int ResolveBatchSize(EventAttribute? eventAttribute)
    {
        var batchSize = eventAttribute?.BatchSize ?? DefaultBatchSize;

        return batchSize > 0 ? Math.Min(batchSize, MaxBatchSize) : DefaultBatchSize;
    }

    private static TimeSpan ResolveBatchWindow(EventAttribute? eventAttribute)
    {
        var windowMs = eventAttribute?.BatchWindowMs ?? DefaultBatchWindowMs;

        return TimeSpan.FromMilliseconds(windowMs > 0 ? windowMs : DefaultBatchWindowMs);
    }

    private async Task<(object Message, CorrelationContext? CorrelationContext)> ReadMessageAsync(
        BasicDeliverEventArgs args,
        Type messageType,
        CancellationToken cancellationToken)
    {
        var message =
            await _serializer.DeserializeAsync(args.Body.ToArray(), messageType, cancellationToken) ??
            throw new SerializationException("Deserialized message is null");

        var rawCorrelationContext = GetHeaderValue(args.BasicProperties.Headers, HeaderKeys.CorrelationContext);

        var correlationContext =
            rawCorrelationContext is not null
                ? await _serializer.DeserializeAsync<CorrelationContext>(rawCorrelationContext, cancellationToken)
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

        return (message, correlationContext);
    }

    private static string GetBiUMVersion(BasicDeliverEventArgs args)
    {
        var rawBiUMVersion = GetHeaderValue(args.BasicProperties.Headers, HeaderKeys.BiUMVersion);

        return rawBiUMVersion is not null ? Encoding.UTF8.GetString(rawBiUMVersion) : string.Empty;
    }

    private void LogHandlingError(Exception exception, string messageName, string biUMVersion)
    {
        if (biUMVersion != VersionHelper.Version)
        {
            _logger.LogError(
                exception,
                "Error handling {EventType}. Message received from another version of BiUM ({BiUMVersion}), current version is {CurrentBiUMVersion}",
                messageName,
                biUMVersion,
                VersionHelper.Version);
        }
        else
        {
            _logger.LogError(exception, "Error handling {EventType}", messageName);
        }
    }

    internal static async Task DispatchToHandlersAsync(IServiceProvider serviceProvider, Type handlerType, object message, CancellationToken cancellationToken)
    {
        var handlers = serviceProvider.GetServices(handlerType).Where(h => h is not null).ToList();

        if (handlers.Count == 0)
        {
            throw new InvalidOperationException($"No handler is registered for {handlerType.FullName}.");
        }

        foreach (var handler in handlers)
        {
            dynamic typedHandler = handler!;
            dynamic typedMessage = message;

            await (Task)typedHandler.HandleAsync(typedMessage, cancellationToken);
        }
    }

    private async Task<RabbitMQConsumerSession> StartQueueConsumerAsync(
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

            var biUMVersion = GetBiUMVersion(args);

            try
            {
                var rawAppDomain = GetHeaderValue(args.BasicProperties.Headers, HeaderKeys.BiAppDomain);
                var appDomain = rawAppDomain is not null ? Encoding.UTF8.GetString(rawAppDomain) : string.Empty;

                if (!EventsExcludedFromPublishLog.Contains(messageName))
                {
                    _logger.LogInformation("Event {EventType} received from {AppDomain}", messageName, appDomain);
                }

                var (message, correlationContext) = await ReadMessageAsync(args, messageType, scopeCancellationToken);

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
                await HandleMessageErrorAsync(channel, args.DeliveryTag, args.BasicProperties, args.Body, queueName, ex, scopeCancellationToken);

                LogHandlingError(ex, messageName, biUMVersion);
            }
        };

        var session = new RabbitMQConsumerSession(channel, consumer, null);

        await DeclareDeadLetterQueueAsync(channel, queueName, queueArguments, cancellationToken);

        await DeclareRetryTopologyAsync(channel, cancellationToken);

        await channel.BasicConsumeAsync(
            queue: queueName,
            autoAck: false,
            consumer: consumer,
            cancellationToken: cancellationToken);

        _logger.LogInformation("Started listening to {Queue}", queueName);

        return session;
    }

    private async Task<RabbitMQConsumerSession> StartBatchQueueConsumerAsync(
        IChannel channel,
        string queueName,
        Dictionary<string, object?>? queueArguments,
        Type eventType,
        Type handlerType,
        int batchSize,
        TimeSpan batchWindow,
        CancellationToken cancellationToken)
    {
        var consumer = new AsyncEventingBasicConsumer(channel);

        var invoker = RabbitMQBatchInvoker.Get(eventType);

        var batch = new RabbitMQBatchBuffer(
            batchSize,
            (items, ct) => FlushBatchAsync(channel, queueName, eventType.Name, handlerType, invoker, items, ct));

        consumer.ReceivedAsync += async (_, args) =>
        {
            var biUMVersion = GetBiUMVersion(args);

            try
            {
                var (message, correlationContext) = await ReadMessageAsync(args, eventType, CancellationToken.None);

                await batch.AddAsync(
                    new RabbitMQBatchItem(
                        args.DeliveryTag,
                        new BasicProperties(args.BasicProperties),
                        args.Body.ToArray(),
                        message,
                        correlationContext ?? CorrelationContext.Empty),
                    CancellationToken.None);
            }
            catch (Exception ex)
            {
                await HandleMessageErrorAsync(channel, args.DeliveryTag, args.BasicProperties, args.Body, queueName, ex, CancellationToken.None);

                LogHandlingError(ex, eventType.Name, biUMVersion);
            }
        };

        var session = new RabbitMQConsumerSession(channel, consumer, batch);

        batch.StartTimer(batchWindow, ex => _logger.LogError(ex, "Batch flush failed for {EventType}", eventType.Name));

        await DeclareDeadLetterQueueAsync(channel, queueName, queueArguments, cancellationToken);

        await DeclareRetryTopologyAsync(channel, cancellationToken);

        await channel.BasicConsumeAsync(
            queue: queueName,
            autoAck: false,
            consumer: consumer,
            cancellationToken: cancellationToken);

        _logger.LogInformation(
            "Started batch listening to {Queue} (batch size {BatchSize}, window {BatchWindowMs} ms)",
            queueName,
            batchSize,
            batchWindow.TotalMilliseconds);

        return session;
    }

    private async Task FlushBatchAsync(
        IChannel channel,
        string queueName,
        string messageName,
        Type handlerType,
        RabbitMQBatchInvoker invoker,
        IReadOnlyList<RabbitMQBatchItem> items,
        CancellationToken cancellationToken)
    {
        if (items.Count == 0)
        {
            return;
        }

        try
        {
            await DispatchBatchAsync(handlerType, invoker, items, cancellationToken);

            await channel.BasicAckAsync(items[^1].DeliveryTag, multiple: true, cancellationToken: cancellationToken);

            return;
        }
        catch (Exception ex) when (items.Count > 1)
        {
            _logger.LogWarning(ex, "Batch of {Count} {EventType} messages failed; retrying them one by one", items.Count, messageName);
        }
        catch (Exception ex)
        {
            await HandleBatchItemErrorAsync(channel, queueName, messageName, items[0], ex, cancellationToken);

            return;
        }

        foreach (var item in items)
        {
            try
            {
                await DispatchBatchAsync(handlerType, invoker, [item], cancellationToken);

                await channel.BasicAckAsync(item.DeliveryTag, multiple: false, cancellationToken: cancellationToken);
            }
            catch (Exception ex)
            {
                await HandleBatchItemErrorAsync(channel, queueName, messageName, item, ex, cancellationToken);
            }
        }
    }

    private async Task HandleBatchItemErrorAsync(
        IChannel channel,
        string queueName,
        string messageName,
        RabbitMQBatchItem item,
        Exception exception,
        CancellationToken cancellationToken)
    {
        await HandleMessageErrorAsync(channel, item.DeliveryTag, item.Properties, item.Body, queueName, exception, cancellationToken);

        var rawBiUMVersion = GetHeaderValue(item.Properties.Headers, HeaderKeys.BiUMVersion);

        LogHandlingError(exception, messageName, rawBiUMVersion is not null ? Encoding.UTF8.GetString(rawBiUMVersion) : string.Empty);
    }

    private async Task DispatchBatchAsync(
        Type handlerType,
        RabbitMQBatchInvoker invoker,
        IReadOnlyList<RabbitMQBatchItem> items,
        CancellationToken cancellationToken)
    {
        using var serviceScope = _serviceScopeFactory.CreateScope();

        var scopedServiceProvider = serviceScope.ServiceProvider;

        var correlationContextAccessor = scopedServiceProvider.GetService<ICorrelationContextAccessor>();

        correlationContextAccessor?.CorrelationContext = CorrelationContext.Empty;

        var handler = scopedServiceProvider.GetRequiredService(handlerType);

        var unitOfWorkRunner = scopedServiceProvider.GetService<ITransactionalUnitOfWorkRunner>();

        if (unitOfWorkRunner is not null)
        {
            await unitOfWorkRunner.RunAsync(() => invoker.InvokeAsync(handler, items, cancellationToken), cancellationToken);
        }
        else
        {
            await invoker.InvokeAsync(handler, items, cancellationToken);
        }
    }

    private async Task DeclareDeadLetterQueueAsync(
        IChannel channel,
        string queueName,
        Dictionary<string, object?>? queueArguments,
        CancellationToken cancellationToken)
    {
        if (!_rabbitMqOptions.DeadLetterQueueEnabled)
        {
            return;
        }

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

    private async Task DeclareRetryTopologyAsync(IChannel channel, CancellationToken cancellationToken)
    {
        foreach (var delaySeconds in RabbitMQRetryPolicy.GetUsedDelaysSeconds(_rabbitMqOptions))
        {
            var retryName = RabbitMQRetryPolicy.GetRetryName(delaySeconds);

            await channel.ExchangeDeclareAsync(
                exchange: retryName,
                type: ExchangeType.Fanout,
                durable: true,
                autoDelete: false,
                cancellationToken: cancellationToken);

            await channel.QueueDeclareAsync(
                queue: retryName,
                durable: true,
                exclusive: false,
                autoDelete: false,
                arguments: new Dictionary<string, object?>
                {
                    ["x-message-ttl"] = delaySeconds * 1000,
                    ["x-dead-letter-exchange"] = string.Empty
                },
                cancellationToken: cancellationToken);

            await channel.QueueBindAsync(
                queue: retryName,
                exchange: retryName,
                routingKey: string.Empty,
                cancellationToken: cancellationToken);
        }
    }

    internal async Task HandleMessageErrorAsync(
        IChannel channel,
        ulong deliveryTag,
        IReadOnlyBasicProperties basicProperties,
        ReadOnlyMemory<byte> body,
        string queueName,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var retryCount = GetRetryCount(basicProperties);

        if (retryCount >= _rabbitMqOptions.MaxRetryCount)
        {
            if (_rabbitMqOptions.DeadLetterQueueEnabled)
            {
                try
                {
                    var properties = new BasicProperties(basicProperties)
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
                        body: body,
                        cancellationToken: cancellationToken);

                    await channel.BasicAckAsync(deliveryTag, multiple: false, cancellationToken: cancellationToken);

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
                        deliveryTag,
                        multiple: false,
                        requeue: true,
                        cancellationToken: cancellationToken);
                }
            }
            else
            {
                await channel.BasicNackAsync(
                    deliveryTag,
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
            var properties = new BasicProperties(basicProperties)
            {
                Persistent = true
            };

            var retryNumber = retryCount + 1;
            var delaySeconds = RabbitMQRetryPolicy.GetDelaySeconds(_rabbitMqOptions, retryNumber);

            SetRetryCount(properties, retryNumber);

            await channel.BasicPublishAsync(
                exchange: delaySeconds > 0 ? RabbitMQRetryPolicy.GetRetryName(delaySeconds) : string.Empty,
                routingKey: queueName,
                mandatory: false,
                basicProperties: properties,
                body: body,
                cancellationToken: cancellationToken);

            await channel.BasicAckAsync(deliveryTag, multiple: false, cancellationToken: cancellationToken);

            _logger.LogWarning("Message scheduled for retry {RetryCount}/{MaxRetryCount} in {DelaySeconds} s. Queue: {Queue}",
                retryNumber,
                _rabbitMqOptions.MaxRetryCount,
                delaySeconds,
                queueName);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;

        _logger.LogInformation("RabbitMQClient disposed");

        foreach (var registration in _consumers.Values)
        {
            if (registration.Session is null)
            {
                continue;
            }

            try
            {
                await registration.Session.DisposeAsync();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error closing consumer channel");
            }

            registration.Session = null;
        }

        _consumers.Clear();
    }

    private async Task<IChannel> CreateConsumerChannelAsync(ushort consumerConcurrency, ushort prefetchCount, CancellationToken cancellationToken)
    {
        var connection = await _connectionProvider.GetConsumerConnectionAsync();

        var channelOptions = new CreateChannelOptions(
            publisherConfirmationsEnabled: false,
            publisherConfirmationTrackingEnabled: false,
            consumerDispatchConcurrency: consumerConcurrency);

        var channel = await connection.CreateChannelAsync(channelOptions, cancellationToken);

        try
        {
            await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: prefetchCount, global: false, cancellationToken: cancellationToken);
        }
        catch
        {
            await CloseChannelQuietlyAsync(channel);

            throw;
        }

        channel.ChannelShutdownAsync += (_, args) =>
        {
            if (!_disposed)
            {
                _logger.LogWarning("RabbitMQ consumer channel shutdown: {Reason}", args.ReplyText);
            }

            return Task.CompletedTask;
        };

        return channel;
    }

    private static async Task CloseChannelQuietlyAsync(IChannel channel)
    {
        try
        {
            if (channel.IsOpen)
            {
                await channel.CloseAsync();
            }

            await channel.DisposeAsync();
        }
        catch
        {
        }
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

        using var publishTimeout = CreatePublishTimeout(cancellationToken);
        using var channel = await _publisherChannelPool.GetChannelAsync();

        await EnsurePublisherExchangeAsync(channel.Channel, exchange, ExchangeType.Fanout, publishTimeout.Token);

        await channel.Channel.BasicPublishAsync(
            exchange: exchange,
            routingKey: string.Empty,
            mandatory: false,
            basicProperties: properties,
            body: body,
            cancellationToken: publishTimeout.Token);

        if (!EventsExcludedFromPublishLog.Contains(type.Name))
        {
            _logger.LogInformation("{MessageType} message broadcasted to fanout exchange {Exchange}",
                type.Name,
                exchange);
        }
    }

    private async Task EnsurePublisherExchangeAsync(IChannel channel, string exchange, string type, CancellationToken cancellationToken)
    {
        if (_connectionProvider.IsPublisherExchangeDeclared(exchange))
        {
            return;
        }

        await channel.ExchangeDeclareAsync(
            exchange: exchange,
            type: type,
            durable: true,
            autoDelete: false,
            cancellationToken: cancellationToken);

        _connectionProvider.MarkPublisherExchangeDeclared(exchange);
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

        using var publishTimeout = CreatePublishTimeout(cancellationToken);
        using var channel = await _publisherChannelPool.GetChannelAsync();

        await EnsurePublisherExchangeAsync(channel.Channel, exchange, ExchangeType.Fanout, publishTimeout.Token);

        await channel.Channel.BasicPublishAsync(
            exchange: exchange,
            routingKey: string.Empty,
            mandatory: false,
            basicProperties: properties,
            body: body,
            cancellationToken: publishTimeout.Token);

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