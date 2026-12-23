# AGENTS.md - BiUM (BiApp Universal Modules)

## 1. Project Overview

**BiUM** is the foundational shared library for the **FunctiOnAir (FOA)** microservices ecosystem. It defines the standard for logging, data access, messaging, and error handling across all business applications.

### Architecture

The library is organized hierarchically. **BiUM.Bolt** is the most specialized consumer, while **BiUM.Core** provides the base abstractions.

```mermaid
graph TD
    subgraph BiUM Library
        Core[BiUM.Core]
        Infra[BiUM.Infrastructure]
        Spec[BiUM.Specialized]
        Contract[BiUM.Contract]
        Bolt[BiUM.Bolt]
    end

    Infra --> Core
    Spec --> Infra
    Spec --> Contract
    Bolt --> Spec

    Microservice[Microservices] -.-> Spec
    Microservice -.-> Bolt
```

## 2. Technology Stack

- **Framework**: .NET 10
- **ORM**: Entity Framework Core 10 (SQL Server, PostgreSQL, InMemory, Sqlite for tests)
- **Messaging**: RabbitMQ (`RabbitMQ.Client` 7, BiUM's own client; no MassTransit)
- **Logging**: OpenTelemetry (Protocol & Console Exporters); unhandled exceptions (including startup failures) are exported synchronously by `UnhandledExceptionReporter` before the process dies — see [Agents.RequestPipeline.md](Agents.RequestPipeline.md) §0
- **gRPC**: Grpc.AspNetCore
- **Validation**: FluentValidation
- **Mapping**: engine-agnostic `IObjectMapper` (`BiUM.Core.Mapping`); engine packages `BiUM.Mapping.AutoMapper`, `BiUM.Mapping.BiMapper` (own engine, BiUM.BiMapper) and `BiUM.Mapping.Mapster` — see [Agents.Mapping.md](Agents.Mapping.md)
- **Package versions**: central (`Directory.Packages.props`, transitive pinning on). Transitive pinning only applies inside BiUM, so packages with known vulnerabilities in older transitive versions are referenced directly to flow to consuming microservices: `MessagePack` (BiUM.Contract, via MagicOnion.Abstractions), `System.Security.Cryptography.Pkcs` and `SQLitePCLRaw.lib.e_sqlite3` (BiUM.Specialized, via EF Core SqlServer / Sqlite).

## 3. Codebase Structure

### Deep-dive agent docs

- [Agents.Coding.md](Agents.Coding.md) — **C# format and layout**
- [Agents.MsStructure.md](Agents.MsStructure.md) — **Shared FOA microservice technical layout** (layers, `Program.cs`, BiUM pipeline, persistence/messaging patterns), including **§3.1 service identity**: dotted `BiAppOptions.Domain`, `BiUMRoute` slash segments, `Domains` map keys (`ToLowerInvariant()`), DB names `snake_case`, ordered local domain maps. Business domain per service stays in that service’s `AGENTS.md`.
- [Agents.DomainModelConventions.md](Agents.DomainModelConventions.md) — **Entity / column / DTO naming**: `BaseEntity.Active` only (no duplicate `IsActive`), boolean and `DateTime` naming (no `IS_` / `Utc` suffixes), translation tables with `Column` (no `TranslationCode` on parent), automatic Created/Updated/Deleted lifecycle events + `[EntityEvents]` opt-out (§6), parameter value columns with `_TYPE` / `…Type` suffix instead of `_ID` (§7). **Read this before adding or refactoring domain models.**
- [Agents.Crud.md](Agents.Crud.md) — `DomainCrud` metadata vs runtime CRUD, tenant rules, `CrudController`.
- [Agents.DynamicApi.md](Agents.DynamicApi.md) — `DomainDynamicApi` metadata vs runtime handler, Roslyn compile, `DynamicApiController`; publish-time forbidden API check + reference allow-list, `CODE` unique on its own, `ctx.Entity` on the main connection / transaction, `ctx.Events` after commit, computed `Compensatible`, timeout with injected cancellation checks, recompile of a stale assembly once (else republish required), bounded assembly cache with unload, TenantId from the body only for the System tenant; source structure pre-validation + positioned diagnostics, stack guard in lambdas / local functions, Regex timeout and large-allocation rules; firm-scoped `ctx.Db` (own + System + empty-tenant rows via `EF.Constant` filter only during Dynamic API runs, writes blocked outside System — use `ctx.Entity`), tenant in `ctx.Cache` / `ctx.MemoryCache` keys; `PublishedVersion` lifecycle (Unpublish, Republish an old version, delete only when unpublished, inactive → `dynamic_api_inactive`), Validate / Test (real DB, always rolled back, mocked `ctx.Http`, recorded events) and editor metadata endpoints.
- [Agents.PlatformIntegration.md](Agents.PlatformIntegration.md) — `IPlatformActionExecutor`, event definitions, `ctx.Events`, scheduler legacy bridge.
- [Agents.DynamicExporter.md](Agents.DynamicExporter.md) — async Excel export jobs, background worker, user-scoped requests.
- [Agents.Mapping.md](Agents.Mapping.md) — engine-agnostic mapping: `IMapFrom<T>` / neutral `Profile` / `IObjectMapper` (`BiUM.Core.Mapping`), `MappingRegistry` + `AddBiUMMapping`, engine discovery, engine packages `BiUM.Mapping.AutoMapper` / `BiUM.Mapping.Mapster`, parity tests over both engines.
- [Agents.HttpClientService.md](Agents.HttpClientService.md) — `IHttpClientsService` / `HttpClientService`, URL resolution (root path → `ToDomainKey`), target-microservice overloads for `/api/base` services, correlation header.
- [Agents.Compensation.md](Agents.Compensation.md) — compensation session, snapshots, `CompensatableApi` / `CompensatableApiActionFilter`, `CompensationSessionFinalized` event.
- [Agents.CorrelationContext.md](Agents.CorrelationContext.md) — `CorrelationContext` model, `x-correlation-context`, serializer, accessor; user time zone (§6b): `UserTimeZone` (default `Europe/Istanbul`), `IDateTimeService` user-time members (`UserToday`, `UserDayRangeUtc`), `[UserTime]` JSON attribute; date/time contract: API returns UTC `…Z`, the client converts to the user zone, calendar days are `DateOnly`.
- [Agents.EncryptedData.md](Agents.EncryptedData.md) — `[EncryptedData]`, EF value converter, `BaseDbContext` + `BiAppOptions.EncryptionKey`.
- [Agents.Database.md](Agents.Database.md) — `Databases` config (`Databases:Default` + named entries), `AddDatabase`, providers, retry, health checks, `IDbContext` registration.
- [Agents.NativeDatabase.md](Agents.NativeDatabase.md) — `AddBiUMNativeDatabase`, keyed `INativeDatabase` (PostgreSQL and MSSQL), typed native SQL statements, bulk merge (COPY / SqlBulkCopy + MERGE), range partitions (PostgreSQL partitions / MSSQL partition function SPLIT-MERGE), versioned native migrations.
- [Agents.RequestPipeline.md](Agents.RequestPipeline.md) — `UseInfrastructure`, `UseSpecialized`, request transaction, exception and rollback behavior.
- [Agents.MessageBroker.md](Agents.MessageBroker.md) — `AddBiUMRabbitMqClients`, `RabbitMQOptions:Default` + optional named brokers, `IRabbitMQClient` publish path, headers, correlation on messages.
- [Agents.Redis.md](Agents.Redis.md) — `AddBiUMRedisClients`, `RedisOptions:Default` + optional keyed clients, `IRedisClient` / `RedisClient`, `Enable` davranışı; Bolt sonrası `biapp:{domain}:*` temizliği + `AddBoltCacheKeep` (§6); Redis yönetim uçları `/api/base/Redis/*` (`IRedisKeyAdmin`, `AddBiUMRedisAdmin`, System tenant, korunan anahtarlar, §7).
- [Agents.ServiceCatalog.md](Agents.ServiceCatalog.md) — `/api/base/ServiceCatalog/*` (endpoint listesi, manifest, Configuration'a preview/apply), `[ServiceCatalog]` attribute.
- [Agents.Bolt.md](Agents.Bolt.md) — Bolt (System definitions dev → Bolt → other environments): `BoltOptions.CanWrite` / `CanRead` / local `ForceRead` + `DatabaseName`, write permission `GetWriteDeniedMessageCode` (dev + System tenant + BiDynamic), same-data skip (`BoltEntityComparer`), environment-local columns (`[BoltLocal]`: written empty to Bolt, kept by readers, §2), background `EqualizeAsync` (`BoltEqualizeHostedService`, audit suppressed, own `biapp:{domain}:*` Redis cache cleared after applying, `AddBoltCacheKeep` exceptions), bulk push (`IBoltPushSource`, `IBoltBulkPushService`, `/api/base/Bolt/*`, one job across pods, progress in Redis), deletes / tombstones (`Delete`, `DeleteOrTombstone`, delete APIs after commit), BiUM base-table sources, set-based equalize in one transaction (`BoltApplyPlan` / `BoltBulkApply`: unique ids per table, FK order, Bolt rows streamed into dropped-after-use stage tables, `INSERT … ON CONFLICT` / `MERGE`, schema check `BoltSchemaCheck`, §4), "Tümünü Bolt'a Gönder" as a Configuration Microservices row action calling `/api/base/Bolt/UpdateBoltAll?microserviceId=`, BiUM message translation seed (`BiUMTranslationSeeder`, §7), status in Redis for the Microservices list (`BoltStatusStore` / `IBoltStatusReader`, §8), dev ↔ Bolt compare by dry run (`BoltDryRunScope`, `BoltCompareEngine`, `StartBoltCompare` / `PushBoltCompareItem` / `DeleteBoltCompareItem`) and on-demand apply without restart (`Equalize` / `GetEqualizeStatus`, `BoltEqualizeRunner`, §9). Generic definition push (`IBoltEntityService`, `AddBoltEntityPushSource` / `AddBoltTreePushSource` / `AddBoltChildPushSource`, `DeleteAfterCommitAsync`, §3a).
- [Agents.DistributedLock.md](Agents.DistributedLock.md) — `IDistributedLock` (Redis when enabled, else PostgreSQL advisory lock / MSSQL `sp_getapplock`, else in-process), `StartupLocks` for `InitialiseDatabase` / `SyncDatabase` / `SyncBolt`, Bolt equalize and bulk push locks.
- [Agents.Licensing.md](Agents.Licensing.md) — platform licensing: `BiUM.Core.Licensing` types (`HolderEntitlements`, `ILicenseService`, `LicenseException`, `[LicenseQuota]`, `ILicensePendingEntity`), entitlement cache (Redis `biapp:subscription:*` + 60 s pod copy + single-flight, HTTP fallback by `Ids.Service.SubscriptionGetFwHolderEntitlements`), status gating with `StatusValidUntil` / `NextStatus`, capacity (`AddLicenseCapacity<TEntity>`, SaveChanges check under `license-capacity:{holderId}:{featureCode}` lock, `Reject` / `MarkPending`), monthly Redis quota counters, HTTP 402 mapping, `GET /api/base/License/GetUsage`, broadcast licence events and the BiUM cache handler.

### `src/` Modules

- **`BiUM.Core`**: Base abstractions and interfaces.
    - `Common/`: Utilities, Config Options (`BoltOptions`, `RedisOptions` for Redis, `RabbitMqOptions` bound per broker from `RabbitMQOptions:<ChildKey>` (`Default` required; `PublishTimeoutSeconds` default 15), `DatabaseOptions` for the `Databases` section read via `Extensions/DatabaseConfigurationExtensions`, `DynamicExporterOptions`, `DynamicApiOptions` (`TimeoutSeconds` 300, `MaxLoadedAssemblies` 1000, `AssemblySlidingExpirationMinutes` 60)); `BiAppOptions` includes `EncryptionKey` for `[EncryptedData]` conversion.
    - `Common/Attributes/`: `EncryptedDataAttribute` for marking properties as encrypted/hashed at persistence (with `Reversible` flag). `BoltLocalAttribute` marks environment-local columns (secrets, environment URLs) that Bolt never transfers (see [Agents.Bolt.md](Agents.Bolt.md) §2).
    - `Common/Utils/`: `EncryptionHelper` for Encrypt/Decrypt (byte[] or string), Hash/Verify (non-reversible), Protect/Unprotect (reversible flag); used by the value converter and by application code (e.g. login, export).
    - `Database/`: `ITransactionalUnitOfWorkRunner`; `Database/Native/`: `INativeDatabase`, `NativeSqlCommand`, `NativeSqlQuery<T>`, `NativeBulkMerge<TRow>`, `NativeRangePartitionSet`, `NativeSchemaMigration`.
    - `PlatformIntegration/`: `IPlatformEventHandler` (per `EventCode` handlers for `PlatformIntegrationEvent`).
    - `Observability/`: `ServiceCallMetricAttribute` — `[ServiceCallMetric(false)]` on a controller/action stops `ServiceCallMetricsMiddleware` from publishing `ServiceCalledEvent` for that endpoint (see [Agents.RequestPipeline.md](Agents.RequestPipeline.md)). The event carries path (`Endpoint`), `QueryString`, `StatusCode`, success rules and `x-service-id` / `x-microservice-id` from the request; hub requests are skipped.
    - `Constants/HeaderKeys.cs`: `ServiceId` (`x-service-id`), `MicroserviceId` (`x-microservice-id`) — set by BiUM `CallService` and the Gateway catalog match. `Constants/HttpContextItemKeys.cs`: `TransactionRollbackRequested`, `ApiResponseFailed` (HttpContext item flags read by `ServiceCallMetricsMiddleware`).
    - `Licensing/`: licensing contracts (`LicenseStatus`, `LicenseScope`, `CapacityExceededBehavior`, `LicenseHolderType`, `HolderEntitlements` + `HolderEntitlementsExtensions`, `EntitlementLimit`, `LicensePackageContent`, `LicenseCheckResult`, `LicenseLimitEvaluator`, `ILicenseService`, `LicenseException`, `LicenseQuotaAttribute`, `ILicensePendingEntity`, `LicenseUsageDto`, `LicenseMessageCodes`, `LicenseCacheKeys`, `LicenseCheckSuppressionScope`, `LicenseFeatureCodes`); observe mode via `HolderEntitlements.Enforced` (false = nothing blocked, denials reported as `LicenseLimitExceededEvent`, Agents.Licensing §2a); firm-defined per-user caps via `HolderEntitlements.UserQuotas` (`LicenseUserQuota`, user or role type per application, applied even in observe mode, Agents.Licensing §4a); see [Agents.Licensing.md](Agents.Licensing.md). Licence / authorization events (`LicenseChangedEvent`, `LicenseStatusChangedEvent`, `LicenseCatalogChangedEvent`, `LicenseLimitExceededEvent`, `InvoiceRequestedEvent`, `UserSessionStartedEvent`, `ResourceServiceMapChangedEvent`, `AuthorizationCacheChangedEvent`) are in `MessageBroker/Events/` with `[Event(Exchange = …, Broadcast = true)]`.
    - `Locking/`: `IDistributedLock`, `IDistributedLockHandle`, `DistributedLockExtensions.RunExclusiveAsync`, `StartupLocks` (implementations in Infrastructure `Services/Locking/` and Specialized `Services/Locking/`, registered by `ConfigureSpecializedServices`); `AcquireAsync` waits with jittered backoff (25 ms → 1 s); see [Agents.DistributedLock.md](Agents.DistributedLock.md).
    - `MessageBroker/`: `IRabbitMQClient` (`MessageBroker/RabbitMQ/`), `IEventHandler<T>`; `EventAttribute.ConsumerConcurrency` controls per-event consumer parallelism, `PrefetchCount` the per-event prefetch (else `RabbitMQOptions:<profile>:PrefetchCount`, default 100), `BatchSize` / `BatchWindowMs` the opt-in batch consuming via `IBatchEventHandler<T>` + `EventEnvelope<T>` (§4.4). Consumer recovery is owned by BiUM (`IRabbitMQConsumerSupervisor`, library auto recovery off) and `RabbitMQHealthCheck` (`ready` only) reports consumer state and a blocked publisher connection without opening connections (§4.5). `AfterCommitEventScope` (ambient after-commit queue owned by `RequestTransactionMiddleware` / `TransactionalUnitOfWorkRunner`; also after-commit actions via `RunAfterCommitAsync`); `Events/EntityChangesCommittedEvent` (one message per committed transaction, consumed by AiAssistant; `EntityChangeEvents` options; not published while `EntityChangesSuppressionScope` is active — Bolt equalize only). See [Agents.MessageBroker.md](Agents.MessageBroker.md) §4.1.1–4.1.2. A failed message returns to its original queue through the `common.retry.{delay}s` TTL queues (`RabbitMQOptions.RetryDelaysSeconds`, default [5, 30, 120]) and goes to the DLQ after `MaxRetryCount` (§6).
    - `MessageBroker/EntityEvents/`: automatic entity lifecycle events — `EntityEvent` (one type, `Fields` JSON), `[EntityEvents(EntityEventKinds…)]` opt-out, `[EventField]`, consumer side `[EntityEventSource(domain, entity)]` + `IEntityEventHandler<T>` / single-kind handlers, `EntityEventContext<T>`, `EntityEventSuppressionScope` (Bolt equalize, seed). See [Agents.MessageBroker.md](Agents.MessageBroker.md) §4.3.
    - `Mapping/`: `IMapFrom<T>`, neutral `Profile` (`CreateMap` / `ForMember` / `ForPath` / `MapFrom` / `Ignore`), `IObjectMapper`, `ProjectTo<T>(IObjectMapper)` — see [Agents.Mapping.md](Agents.Mapping.md).
    - `Audit/`: `AuditableAttribute`; `AuditSuppressionScope` (AsyncLocal; `EntitySaveChangesInterceptor` skips `AuditLogEvent`s while active — used by Bolt equalize).
    - `Constants/Ids.Role.cs`: `Ids.Role.GlobalUser`, `Ids.Role.Admin` (fixed role Ids) and `Ids.Role.Type.Values.*` (ROLE.TYPE parameter values: Student, Coach, Admin, Parent, GlobalUser).
    - `Compensation/`: `ICompensationCommitHook<TEntity>` — ms-level hook invoked inside the commit/rollback transaction of a compensation session (register with `services.AddCompensationCommitHook<TEntity, THook>()`); see [Agents.Compensation.md](Agents.Compensation.md) §3.1.
    - `Constants/Ids.Field.cs`: fixed Configuration FIELD Ids shared across services — `Ids.Field.Accounting.*` (keys of the `Fields` dictionary Accounts sends to Accounting: ItemId, ItemType, PostingDate, DocumentType, DocumentNumber, Description, Amount, CurrencyId, CurrencyRate, Source*/Target* leg values) and `Ids.Field.Bpmn.*` (ResponseMessage, ErrorCode, ErrorMessage), `Ids.Field.Dms.TemporaryRecordId` (`TemporaryDMSRecordId` form field: DMS opened before the record exists; forwarded as `temporaryDMSRecordId` in request bodies). `Constants/Ids.Service.cs` also holds cross-service SERVICE Ids called via `IHttpClientsService` (`AccountingExecute`, `AccountingExecuteReverse`, `AccountingGetFwEffectiveLedger`, `AccountsSaveAccountOperation`, `AccountsReverseAccountOperation`, `AccountsIsAccountingDocumentUsed`, `AccountsIsLedgerUsed`, `DmsChangeRecordId`) and the licensing SERVICE Ids (`Subscription*`, `Configuration*`: `SubscriptionGetFwHolderEntitlements`, `SubscriptionGetFwPackageContents`, `SubscriptionAssignDefaultLicense`, `ConfigurationGetFwUserAccessPoints`, `ConfigurationGetFwAccessPointServices`, `ConfigurationGetFwClientServices`, `ConfigurationGetFwServiceRoutes`, `ConfigurationGetFwLicensedServices`, …).

- **`BiUM.Infrastructure`**: Concrete implementations of Core.
    - `Persistence/`: EF Core base implementations, `ValueConverters/EncryptedDataValueConverter`, `Extensions/ModelBuilderEncryptedDataExtensions` (apply `[EncryptedData]` conversion from model with encryption key), `ValueConverters/UtcDateTimeValueConverter` (applied by `BaseDbContext` to every `DateTime` property on non-PostgreSQL providers; PostgreSQL `timestamptz` is already UTC).
    - `Services/`: FileService (`SimpleHtmlToPdf`), Redis: `ConfigureInfrastructureServices` registers the default client only (`AddBiUMRedisClients(configuration)` bound to `RedisOptions:Default`). `IRedisClient.IncrementAsync` provides an atomic `INCR` counter with expiry on first increment (fixed-window rate limits). `RemoveAllAsync` requires a key list (no delete-everything overload) and deletes with `UNLINK` in chunks of 500. Extra clients (`RedisOptions:<ChildKey>`): call `services.AddBiUMRedisClients(configuration, "<ChildKey>")` from the consuming microservice—repeat per additional client; duplicate keys are ignored. Details: [Agents.Redis.md](Agents.Redis.md). Extensions live in `Microsoft.Extensions.DependencyInjection` (same namespace as `IServiceCollection`). RabbitMQ: `AddBiUMRabbitMqClients(configuration)` registers the default broker (`RabbitMQOptions:Default`, required: section present, `Enable` true, non-empty `Hostname`), unkeyed `IRabbitMQClient`, shared listener/health check/event handlers; optional named brokers via `AddBiUMRabbitMqClients(configuration, "<ChildKey>")` with `[FromKeyedServices("<ChildKey>")] IRabbitMQClient` where needed. Inter-service HTTP client: named clients `ms:{MicroserviceId}` (internal) / `host:port` (URL), infinite handler lifetime + 5 min `PooledConnectionLifetime`, `ResponseHeadersRead`; see [Agents.HttpClientService.md](Agents.HttpClientService.md). `Services/Compensation/`: `CompensationSessionFinalizedPublisher`.

- **`BiUM.Mapping.AutoMapper`** / **`BiUM.Mapping.BiMapper`** / **`BiUM.Mapping.Mapster`**: mapping engine packages (`IMappingEngine` + `[assembly: MappingEngine]`); a service picks exactly one with `<BiUMMappingEngine>` in its `Directory.Build.props`. `BiUM.Mapping.BiMapper` wraps the standalone [BiUM.BiMapper](https://github.com/FOA-FunctiOnAir/BiUM.BiMapper) package (`UseLocalBiMapper` / `LocalBiMapperPath` in `Directory.Build.props` for local development). Tests: `<Engine>MappingEngine.CreateMapper(typeMaps)`.

- **`BiUM.Contract`**: Shared resources.
    - `Models/Api/`: `ApiResponse`, `ApiResponseLogSummary` (log metni için mesaj özeti).
    - gRPC contracts are MagicOnion/MemoryPack C# interfaces and models (no `.proto` files).

- **`BiUM.Specialized`**: High-level integration and features.
    - `Middlewares/`: `RequestTransactionMiddleware` wraps mutating HTTP requests (POST/PUT/PATCH/DELETE) for the scoped main `IDbContext` in `IExecutionStrategy.ExecuteAsync`; the transaction itself is opened lazily (`Interceptors/LazyTransactionBeginInterceptor`, on the first `SaveChanges`) so no-op requests never pay for a transaction, and the middleware commits (with `CancellationToken.None`, so a client disconnect after the work is done cannot cancel the commit) or rolls back whatever `Database.CurrentTransaction` ends up being after `next()`. The same lazy-begin + explicit commit/rollback pattern is mirrored for non-HTTP callers that also run `SaveChanges` (RabbitMQ event handlers, MagicOnion/gRPC service methods, `SyncDatabase` seeding) via the shared `ITransactionalUnitOfWorkRunner` (`BiUM.Core.Database` / `BiUM.Specialized.Database.TransactionalUnitOfWorkRunner`). The Bolt context (`BaseDbContext` built with `BoltEntitySaveChangesInterceptor`) does not get the lazy-begin interceptor; its `SaveChanges` uses EF's own per-call transaction. `BaseDbContext.Dispose`/`DisposeAsync` logs at **Error** if a context is ever disposed with a still-open transaction, as a safety net for any call path that doesn't go through one of these wrappers. Skips GET/HEAD/OPTIONS, gRPC, InMemory provider, `/health*`, `/swagger*`, `/version`. `EntitySaveChangesInterceptor` runs `DetectChanges` once per `SaveChanges`; the transaction-begin stack trace is captured only at Debug level. Registered in `UseSpecialized` (after `UseRouting` from `UseInfrastructure`).
    - `Common/API/`: `ApiResponseTransactionRollbackFilter` (public; `RollbackRequestedKey` public const so services can request rollback without adding an error message) sets `HttpContext.Items[ApiResponseTransactionRollbackFilter.RollbackRequestedKey] = true` when `ApiResponse.Success` is false (without throwing, so the response is written normally); `RequestTransactionMiddleware` checks this flag after `next()` and rolls back instead of committing when set. `ApiResponseLoggingFilter` logs each outbound `ApiResponse` / `ApiResponse<T>` message by severity (Error → `LogError`) with request path. `[CompensatableApi]` on a controller or action marks the **main** compensatable endpoint (`CompensatableApiActionFilter`: session + local commit/rollback + `CompensationSessionFinalized` publish). Dynamic CRUD HTTP surface: [Agents.Crud.md](Agents.Crud.md). Dynamic API: [Agents.DynamicApi.md](Agents.DynamicApi.md). Dynamic export: [Agents.DynamicExporter.md](Agents.DynamicExporter.md). Licensing: global `LicenseQuotaActionFilter` (`[LicenseQuota]` check before / consume after a successful `ApiResponse`), global `LicenseExceptionFilter` (`LicenseException` → HTTP 402 + rollback flag), `LicenseController` (`GET /api/base/License/GetUsage`); services in `Services/Licensing/` (`LicenseService`, `LicenseEntitlementStore`, `LicenseCapacityEnforcer` called from `EntitySaveChangesInterceptor`, `AddLicenseCapacity<TEntity>` / `AddBiUMLicensing`, `LicenseCacheEventHandler`) — see [Agents.Licensing.md](Agents.Licensing.md).
    - `Interceptors/`: `EntitySaveChangesInterceptor` (rejects `SaveChanges` during HTTP GET when `IHttpContextAccessor` is present and there are tracked changes), `EntityAuditStamper` (Created/Updated/CorrelationId/TenantId stamping shared with the Bolt interceptor), gRPC interceptors. `BaseDbContext` takes the Bolt interceptor as a plain `SaveChangesInterceptor`; Specialized has no Bolt types.
    - `Database/Native/`: PostgreSQL and MSSQL implementations of the native database (`NpgsqlNativeDatabase`, `SqlServerNativeDatabase`, `NativeDatabaseInitialiser`, `AddBiUMNativeDatabase`, `InitialiseNativeDatabases`) — see [Agents.NativeDatabase.md](Agents.NativeDatabase.md).
    - `Database/BiUMTranslationSeeder` + `BiUMTranslationSeedData` + `IBiUMTranslationSeedSource`: BiUM message codes (fixed-id `__TRANSLATION*` rows) inserted by `SyncDatabase()` in every ms and environment; packages add their own codes as an `IBiUMTranslationSeedSource` (Bolt: `BoltTranslationSeedData`) — see [Agents.Bolt.md](Agents.Bolt.md) §7.
    - `Services/PlatformIntegration/`: abstract `PlatformIntegrationEventDispatcher` + `AddPlatformEventHandlers(assembly)` — see [Agents.PlatformIntegration.md](Agents.PlatformIntegration.md).
    - `Database/`: `BaseDbContext` / `IDbContext` — `DomainDynamicApi*` ve `DomainDynamicExport*` DbSet'leri etkin; ayrıntı [Agents.DynamicApi.md](Agents.DynamicApi.md), [Agents.DynamicExporter.md](Agents.DynamicExporter.md).
    - `Database/Extensions.cs` (`AddDatabase`): PostgreSQL and MSSQL register `EnableRetryOnFailure` so execution strategy and request transactions align.
    - `Services/`: `ICrudService`, `ICompensationService`, and related behavior: [Agents.Crud.md](Agents.Crud.md). Uses `IHttpClientsService` for outbound calls where documented in [Agents.HttpClientService.md](Agents.HttpClientService.md).
    - `ApplicationExtensions.Services.cs`: `ConfigureSpecializedServices` (DI registrations, MVC filters); `ApplicationExtensions.App.cs`: `UseSpecialized`.
    - `Database/DatabaseConnectionStrings`: shared connection string preparation for the main / Bolt / native / lock connections — values given in the connection string are kept; otherwise PostgreSQL gets `Maximum Pool Size=30` (native: the `maxPoolSize` argument), `Keepalive=30`, and every PostgreSQL / MSSQL connection gets `Application Name=BiApp.<Domain>` (`.Bolt`, `.Native.<name>`, `.Lock` suffixes) so sessions are identifiable in `pg_stat_activity` / `sys.dm_exec_sessions`.
    - Health checks: `/health/live` = `self` only (process alive); `/health/ready` = `self` + main `IDbContext` (`AddDbContextCheck`, tag `ready`) + `rabbitmq` + native databases. A broken DB or broker makes the pod not ready instead of restarting it. Both answer only after `SyncAll` (migrations) is done, so the Kubernetes startup probe window must cover the longest migration. `/health*` requests are excluded from tracing.
    - Migrations: `EfDatabaseInitialiser` runs `MigrateAsync` with command timeout 0 (no limit) and restores the context timeout afterwards; PostgreSQL native migrations (including the advisory lock wait) also run without a command timeout (MSSQL already did).

- **`BiUM.Bolt`**: Specialized Data Access.
    - Builds on top of `Specialized` to provide specific database initialization and configuration patterns (PostgreSQL focused).
    - Everything Bolt-specific lives here, not in Core/Specialized: `Interceptors/BoltEntitySaveChangesInterceptor`, `Database/BoltDryRunScope`, `Database/BoltMigrations` (`.Bolt` migrations suffix), `Database/BoltTranslationSeedData` (`bolt_*` message codes), `Services/BoltPermissions` (`GetWriteDeniedMessageCode` / `GetReadDeniedMessageCode` extension methods on `BoltOptions` + message codes). Core keeps only `BoltOptions` (settings) and `[BoltLocal]` (needed by Domain projects).
    - Bolt writer/reader roles, same-data skip, background equalize and bulk push ("Tümünü Bolt'a Gönder"): see [Agents.Bolt.md](Agents.Bolt.md). Bulk push sends ids in chunks (`IBoltPushSource.BatchSize` / `PushBatchAsync`, `DefaultBatchSize` 500, a failed chunk is retried id by id); `__BOLT_TRANSACTION` has a pending-query index; `BoltCacheCleaner` skips `RedisAdminOptions.ProtectedPatterns`.

## 4. AI Agent Guidelines

> [!IMPORTANT]
> **Documentation Sync**: Any changes to the code must be immediately reflected in this `AGENTS.md`, the relevant `Agents.*.md` deep-dive (e.g. [Agents.Coding.md](Agents.Coding.md), [Agents.MsStructure.md](Agents.MsStructure.md), [Agents.DomainModelConventions.md](Agents.DomainModelConventions.md), [Agents.Crud.md](Agents.Crud.md), [Agents.HttpClientService.md](Agents.HttpClientService.md), [Agents.Compensation.md](Agents.Compensation.md), [Agents.CorrelationContext.md](Agents.CorrelationContext.md), [Agents.EncryptedData.md](Agents.EncryptedData.md), [Agents.Database.md](Agents.Database.md), [Agents.NativeDatabase.md](Agents.NativeDatabase.md), [Agents.RequestPipeline.md](Agents.RequestPipeline.md), [Agents.MessageBroker.md](Agents.MessageBroker.md), [Agents.Mapping.md](Agents.Mapping.md), [Agents.DistributedLock.md](Agents.DistributedLock.md), [Agents.Licensing.md](Agents.Licensing.md)), or the respective module's `README.md`.

### Critical Rules
1. **Dependency Direction**: Respect the hierarchy. `Core` should never depend on `Infrastructure`.
2. **Configuration**: Use `Options` pattern for all new configurations (defined in `Core.Common.Configs`).
3. **Logging**: All services must utilize the configured OpenTelemetry patterns.

## 5. Related Agents/Services

**BiUM** is a dependency for **ALL** FOA services.

- [BiApp.Gateway](../BiApp.Gateway/AGENTS.md)
- [BiApp.Accounting](../BiApp.Accounting/AGENTS.md)
- [BiApp.Accounts](../BiApp.Accounts/AGENTS.md)
- [BiApp.AiAssistant](../BiApp.AiAssistant/AGENTS.md)
- [BiApp.Authentication](../BiApp.Authentication/AGENTS.md)
- [BiApp.Audit](../BiApp.Audit/AGENTS.md)
- [BiApp.Board](../BiApp.Board/AGENTS.md)
- [BiApp.Bpmn](../BiApp.Bpmn/AGENTS.md)
- [BiApp.Collections](../BiApp.Collections/AGENTS.md)
- [BiApp.Configuration](../BiApp.Configuration/AGENTS.md) (see also business deep-dives in that repo)
- [BiApp.Customers](../BiApp.Customers/AGENTS.md)
- [BiApp.Device.CallGuard](../BiApp.Device.CallGuard/AGENTS.md)
- [BiApp.Diagram](../BiApp.Diagram/AGENTS.md)
- [BiApp.Dms](../BiApp.Dms/AGENTS.md)
- [BiApp.Energy.Billing](../BiApp.Energy.Billing/AGENTS.md)
- [BiApp.Energy.Management](../BiApp.Energy.Management/AGENTS.md)
- [BiApp.Energy.Tracking](../BiApp.Energy.Tracking/AGENTS.md)
- [BiApp.Expenses](../BiApp.Expenses/AGENTS.md)
- [BiApp.Foactor](../BiApp.Foactor/AGENTS.md)
- [BiApp.HumanResources.Absence](../BiApp.HumanResources.Absence/AGENTS.md)
- [BiApp.Information](../BiApp.Information/AGENTS.md)
- [BiApp.Messaging](../BiApp.Messaging/AGENTS.md)
- [BiApp.Observability](../BiApp.Observability/AGENTS.md)
- [BiApp.Offers](../BiApp.Offers/AGENTS.md)
- [BiApp.Parameters](../BiApp.Parameters/AGENTS.md)
- [BiApp.PortalConfiguration](../BiApp.PortalConfiguration/AGENTS.md)
- [BiApp.Products](../BiApp.Products/AGENTS.md)
- [BiApp.Purchases](../BiApp.Purchases/AGENTS.md)
- [BiApp.Sales](../BiApp.Sales/AGENTS.md)
- [BiApp.Scheduler](../BiApp.Scheduler/AGENTS.md)
- [BiApp.Stocks](../BiApp.Stocks/AGENTS.md)
- [BiApp.Treasury](../BiApp.Treasury/AGENTS.md)