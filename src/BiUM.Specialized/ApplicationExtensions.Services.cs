using BiUM.Core.Common.Configs;
using BiUM.Core.Compensation;
using BiUM.Core.Database;
using BiUM.Core.HttpClients;
using BiUM.Core.Locking;
using BiUM.Core.PlatformIntegration;
using BiUM.Core.Serialization;
using BiUM.Infrastructure.Services.HttpClients;
using BiUM.Infrastructure.Services.PlatformIntegration;
using BiUM.Specialized.Common.API;
using BiUM.Specialized.Common.Mapper;
using BiUM.Specialized.Common.MediatR;
using BiUM.Specialized.Compensation;
using BiUM.Specialized.Database;
using BiUM.Specialized.Interceptors;
using BiUM.Specialized.Services;
using BiUM.Specialized.Services.BackgroundJobs;
using BiUM.Specialized.Services.Compensation;
using BiUM.Specialized.Services.Crud;
using BiUM.Specialized.Services.DynamicApi;
using BiUM.Specialized.Services.DynamicExporter;
using BiUM.Specialized.Services.Locking;
using BiUM.Specialized.Services.PlatformIntegration;
using BiUM.Specialized.Services.RedisAdmin;
using BiUM.Specialized.Services.ServiceCatalog;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using OpenTelemetry.Trace;
using System;

namespace Microsoft.Extensions.DependencyInjection;

public static partial class ApplicationExtensions
{
    public static WebApplicationBuilder ConfigureSpecializedServices(this WebApplicationBuilder builder)
    {
        builder.Services.AddControllersWithViews();

        builder.Services.AddRazorPages();

        builder.Services.AddScoped<CompensatableApiActionFilter>();

        builder.Services.AddControllers()
            .AddApplicationPart(typeof(ApiControllerBase).Assembly)
            .AddControllersAsServices()
            .AddMvcOptions(options =>
            {
                RequestBindingFilter.Register(options);
                options.Filters.Add<ApiResponseTransactionRollbackFilter>();
                options.Filters.Add<ApiResponseLoggingFilter>();
                options.Filters.Add<CompensatableApiActionFilter>();
                options.Filters.Add<LicenseQuotaActionFilter>();
                options.Filters.Add<LicenseExceptionFilter>();
            })
            .AddJsonOptions(options =>
            {
                BiJsonOptions.Configure(options.JsonSerializerOptions);
                options.JsonSerializerOptions.Converters.Add(new JsonNullableGuidConverter());
            });

        builder.Services.AddOpenTelemetry()
            .WithTracing(tracing => tracing
                .AddNpgsql()
                .AddSqlClientInstrumentation());

        builder.Services.Configure<BiMailOptions>(builder.Configuration.GetSection(BiMailOptions.Name));

        builder.Services.Configure<EntityChangeEventOptions>(builder.Configuration.GetSection(EntityChangeEventOptions.Name));

        builder.Services.AddScoped<EntitySaveChangesInterceptor>();

        builder.Services.AddHttpClient();

        builder.Services.Configure<DynamicExporterOptions>(builder.Configuration.GetSection(DynamicExporterOptions.Name));

        builder.Services.AddMemoryCache();
        builder.Services.Configure<DynamicApiOptions>(builder.Configuration.GetSection(DynamicApiOptions.Name));
        builder.Services.AddSingleton<DynamicApiRuntimeCache>();
        builder.Services.AddScoped<IEventDefinitionProvider, HttpEventDefinitionProvider>();
        builder.Services.AddScoped<IEventIntegrationMetricRecorder, HttpEventIntegrationMetricRecorder>();
        builder.Services.AddScoped<IPlatformActionExecutor, PlatformActionExecutor>();
        builder.Services.AddScoped<IDynamicApiEventPublisher, DynamicApiEventPublisher>();
        builder.Services.AddScoped<IDynamicApiService, DynamicApiService>();
        builder.Services.AddScoped<IDynamicExporterService, DynamicExporterService>();
        builder.Services.AddScoped<DynamicExportBiUMBackgroundJob>();
        builder.Services.AddSingleton(new BiUMBackgroundJobRegistration
        {
            JobType = typeof(DynamicExportBiUMBackgroundJob),
            Interval = TimeSpan.FromSeconds(10)
        });
        builder.Services.AddHostedService<BiUMBackgroundJobHost>();

        builder.Services.AddScoped<ICrudService, CrudService>();
        builder.Services.AddScoped<ICompensationService, CompensationService>();
        builder.Services.AddScoped<IPendingEventStore, PendingEventStore>();
        builder.Services.AddScoped<ITransactionalUnitOfWorkRunner, TransactionalUnitOfWorkRunner>();
        builder.Services.AddScoped<IHttpClientsService, HttpClientService>();
        builder.Services.AddTransient<ITranslationService, TranslationService>();
        builder.Services.AddScoped<IServiceCatalogService, ServiceCatalogService>();
        builder.Services.AddOptions<RedisAdminOptions>();
        builder.Services.AddScoped<IRedisAdminService, RedisAdminService>();
        builder.Services.TryAddSingleton<IDistributedLock>(DistributedLockFactory.Create);
        builder.Services.AddBiUMLicensing();

        return builder;
    }

    public static IServiceCollection AddApplicationAdditionalServices<TMarker>(this IServiceCollection services, IConfiguration configuration)
    {
        var assembly = typeof(TMarker).Assembly;

        services.AddBiUMMapping(assembly);
        services.AddValidatorsFromAssembly(assembly);
        services.AddMediatR(config =>
        {
            config.RegisterServicesFromAssembly(assembly);
            config.AddOpenBehavior(typeof(TracingBehavior<,>));
        });

        return services;
    }
}