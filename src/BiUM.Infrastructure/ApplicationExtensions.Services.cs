using BiUM.Core.Authorization;
using BiUM.Core.Common.Configs;
using BiUM.Core.Constants;
using BiUM.Core.File;
using BiUM.Core.Serialization;
using BiUM.Infrastructure.Common.Services;
using BiUM.Infrastructure.MagicOnion.Client;
using BiUM.Infrastructure.MagicOnion.Filters.Client;
using BiUM.Infrastructure.MagicOnion.Filters.Server;
using BiUM.Infrastructure.MagicOnion.Serialization;
using BiUM.Infrastructure.Services.Authorization;
using BiUM.Infrastructure.Services.Diagnostics;
using BiUM.Infrastructure.Services.File;
using BiUM.Infrastructure.Services.Serialization;
using Grpc.Net.Client;
using MagicOnion;
using MagicOnion.Client;
using MagicOnion.Serialization;
using MagicOnion.Server;
using MemoryPack;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using SimpleHtmlToPdf;
using SimpleHtmlToPdf.Interfaces;
using SimpleHtmlToPdf.UnmanagedHandler;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Threading;

namespace Microsoft.Extensions.DependencyInjection;

public static partial class ApplicationExtensions
{
    private static readonly TimeSpan FastRedisDurationLimit = TimeSpan.FromMilliseconds(100);

    public static WebApplicationBuilder ConfigureInfrastructureServices(this WebApplicationBuilder builder)
    {
        var appOptionsSection = builder.Configuration.GetSection(BiAppOptions.Name);

        builder.Services.Configure<BiAppOptions>(appOptionsSection);

        var appOptions = appOptionsSection.Get<BiAppOptions>();

        var serviceName = $"BiApp.{appOptions?.Domain ?? "Unknown"}";
        var deploymentEnvironment = string.IsNullOrEmpty(appOptions?.Environment) ? builder.Environment.EnvironmentName : appOptions.Environment;

        void ConfigureTelemetryResource(ResourceBuilder resource)
        {
            resource
                .AddService(serviceName, serviceInstanceId: Environment.MachineName)
                .AddAttributes(new Dictionary<string, object>
                {
                    ["deployment.environment"] = deploymentEnvironment,
                    ["k8s.pod.name"] = Environment.MachineName
                });
        }

        var unhandledExceptionReporter = UnhandledExceptionReporter.Attach(builder.Configuration, ConfigureTelemetryResource);

        var isNotProductionLike =
            builder.Environment.IsDevelopment() ||
            appOptions is not { Environment: BiAppEnvironments.Production or BiAppEnvironments.Sandbox or "Staging" or "QA" };

        var isSwaggerEnabled = builder.Environment.IsSwaggerEnabled(appOptions);

        builder.Services.Configure<HttpClientsOptions>(builder.Configuration.GetSection(HttpClientsOptions.Name));
        builder.Services.Configure<BiGrpcOptions>(builder.Configuration.GetSection(BiGrpcOptions.Name));

        builder.Services.AddHttpContextAccessor();

        builder.Services.AddHttpClient();
        builder.Services.ConfigureHttpClientDefaults(defaults =>
        {
            defaults.ConfigureHttpClient(client =>
            {
                client.DefaultRequestVersion = HttpVersion.Version20;
                client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
            });
            defaults.ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                EnableMultipleHttp2Connections = true,
                PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            });
            defaults.SetHandlerLifetime(Timeout.InfiniteTimeSpan);
        });

        builder.Services.AddHealthChecks();

        builder.Services.AddSingleton(_ => new ActivitySource(serviceName));

        builder.Logging.ClearProviders();
        builder.Logging.AddOpenTelemetry(logging =>
        {
            logging.IncludeScopes = true;
            logging.IncludeFormattedMessage = true;
            logging.AddProcessor(unhandledExceptionReporter);
            logging.AddOtlpExporter();
            logging.AddConsoleExporter(builder.Environment);
        });

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(ConfigureTelemetryResource)
            .WithMetrics(metrics =>
                metrics
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation()
                    .AddProcessInstrumentation()
                    .AddMeter("Microsoft.AspNetCore.Hosting")
                    .AddMeter("Microsoft.AspNetCore.Server.Kestrel")
                    .AddOtlpExporter()
                    .AddConsoleExporter(builder.Configuration, builder.Environment))
            .WithTracing(tracing =>
                tracing
                    .AddSource(serviceName)
                    .AddSource(BiUM.Core.Common.Utils.EncryptionHelper.ActivitySourceName)
                    .AddAspNetCoreInstrumentation(options => options.Filter = context => !context.Request.Path.StartsWithSegments("/health"))
                    .AddHttpClientInstrumentation(options =>
                    {
                        options.EnrichWithException = (activity, exception) =>
                        {
                            activity.SetTag("error.stack_trace", exception.StackTrace);
                        };
                    })
                    .AddEntityFrameworkCoreInstrumentation(options =>
                    {
                        options.EnrichWithIDbCommand = (activity, command) =>
                        {
                            activity.SetTag("db.name", command.Connection?.Database);
                        };
                    })
                    .AddGrpcCoreInstrumentation()
                    .AddGrpcClientInstrumentation(options =>
                    {
                        options.EnrichWithHttpRequestMessage = (activity, httpRequestMessage) =>
                        {
                            activity.SetTag("grpc.request.uri", httpRequestMessage.RequestUri);
                        };
                        options.EnrichWithHttpResponseMessage = (activity, httpResponseMessage) =>
                        {
                            activity.SetTag("grpc.response.status_code", (int)httpResponseMessage.StatusCode);
                        };
                    })
                    .AddRabbitMQInstrumentation()
                    .AddRedisInstrumentation(options =>
                        options.Enrich = (activity, context) =>
                        {
                            activity.SetTag("redis.duration", context.ProfiledCommand.ElapsedTime.TotalMilliseconds);

                            if (context.ProfiledCommand.ElapsedTime < FastRedisDurationLimit)
                            {
                                activity.SetTag("redis.is_fast", true);
                            }
                        })
                    .AddOtlpExporter()
                    .AddConsoleExporter(builder.Configuration, builder.Environment));

        builder.Services.AddEndpointsApiExplorer();

        if (isSwaggerEnabled)
        {
            builder.Services.AddSwaggerGen(options =>
            {
                options.SwaggerDoc(
                    appOptions?.DomainVersion ?? "v1",
                    new OpenApiInfo
                    {
                        Title = $"BiApp {appOptions?.Domain} APIs",
                        Version = appOptions?.DomainVersion ?? "v1"
                    });
            });
        }

        // Health Checks
        builder.Services.AddHealthChecks()
            .AddApplicationLifecycleHealthCheck()
            .AddManualHealthCheck()
            .AddCheck("self", () => HealthCheckResult.Healthy(), tags: ["live", "ready"]);

        builder.Services.AddTelemetryHealthCheckPublisher();

        // Customise default API behaviour
        builder.Services.Configure<ApiBehaviorOptions>(options => options.SuppressModelStateInvalidFilter = true);

        // Configure MagicOnion Rpc
        var magicOnionSerializerProvider = MemoryPackWithBrotliSerializerProvider.Create(MemoryPackSerializerOptions.Default, CompressionLevel.Optimal);

        MagicOnionSerializerProvider.Default = magicOnionSerializerProvider;

        builder.Services.AddSingleton<IMagicOnionSerializerProvider>(magicOnionSerializerProvider);

        builder.Services.AddSingleton<GlobalApiResponseFilter>();
        builder.Services.AddSingleton<TransactionalUnitOfWorkFilter>();

        builder.Services.AddMagicOnion(options =>
        {
            options.MessageSerializer = magicOnionSerializerProvider;
            options.IsReturnExceptionStackTraceInErrorDetail = isNotProductionLike;
            options.EnableCurrentContext = true;

            options.GlobalFilters.Add<GlobalApiResponseFilter>();
            options.GlobalFilters.Add<TransactionalUnitOfWorkFilter>();
        });

        builder.Services.AddBiUMRedisClients(builder.Configuration);

        builder.Services.AddBiUMInMemoryClient();

        builder.Services.AddBiUMRabbitMqClients(builder.Configuration);

        builder.Services.AddTransient<IDateTimeService, DateTimeService>();
        builder.Services.AddTransient<IRandomGeneratorService, RandomGeneratorService>();

        builder.Services.AddScoped<ICorrelationContextProvider, CorrelationContextProvider>();
        builder.Services.AddSingleton<ICorrelationContextAccessor, CorrelationContextAccessor>();
        builder.Services.AddSingleton<ICorrelationContextSerializer, CorrelationContextSerializer>();

        return builder;
    }

    public static IServiceCollection AddFileServices(this IServiceCollection services)
    {
        services.AddSingleton<BindingWrapper>();
        services.AddSingleton<IConverter, HtmlConverter>();
        services.AddTransient<IFileService, FileService>();

        return services;
    }

    public static IServiceCollection AddRpcClient<TClient, TProviderWrapper>(this IServiceCollection services, string serviceKey)
        where TClient : class, IService<TClient>
        where TProviderWrapper : class, IClientFactoryProviderWrapper<TClient>
    {
        services.TryAddKeyedSingleton(
            serviceKey,
            (sp, objectKey) =>
            {
                ArgumentNullException.ThrowIfNull(objectKey);

                if (objectKey is not string key)
                {
                    throw new InvalidOperationException($"Expected string key but provided {objectKey.GetType().Name}");
                }

                var grpcOptionsAccessor = sp.GetRequiredService<IOptions<BiGrpcOptions>>();

                var grpcOptions = grpcOptionsAccessor.Value;

                var url = grpcOptions.GetServiceUrl(key);

                return GrpcChannel.ForAddress(url);
            });

        services.TryAddScoped<CorrelationContextFilter>();
        services.TryAddScoped<ForwardHeadersFilter>();

        TProviderWrapper.TryRegisterProviderFactory();
        TProviderWrapper.RegisterMemoryPackFormatters();

        services.AddScoped<TClient>(sp =>
        {
            var channel = sp.GetRequiredKeyedService<GrpcChannel>(serviceKey);
            var correlationContextFilter = sp.GetRequiredService<CorrelationContextFilter>();
            var forwardHeadersFilter = sp.GetRequiredService<ForwardHeadersFilter>();
            var serializerProvider = sp.GetRequiredService<IMagicOnionSerializerProvider>();

            var client = MagicOnionClient.Create<TClient>(
                channel,
                clientFactoryProvider: TProviderWrapper.ClientFactoryProvider,
                serializerProvider: serializerProvider,
                clientFilters: [forwardHeadersFilter, correlationContextFilter]);

            return client;
        });

        return services;
    }
}