# Agents.Bolt.md - BiUM.Bolt (System definitions dev → Bolt → other environments)

Bolt carries **System tenant definitions** (parameters, screens, services, BiUM base tables …) from the **dev** environment to every other environment. It is one-way: dev writes, every other environment reads. Tenant/operational data never goes to Bolt.

## 1. Roles (`BoltOptions`)

`BoltOptions` (`BiUM.Core.Common.Configs`) is bound from the `BoltOptions` section. `AddBolt` post-configures `Environment` (from `BiAppOptions:Environment`) and `MainDatabaseName` (database of `Databases:Default`); config cannot override them.

| Property | Meaning |
|---|---|
| `DatabaseName` | Standard database name of the ms (e.g. `parameters`). Set in the repo `appsettings.json`. |
| `BoltDatabaseName` | `DatabaseName`, or `MainDatabaseName` when empty. The Bolt connection string uses it for `{0}`, so a local DB with another name still reads the standard Bolt DB. |
| `ForceRead` | Local-only opt-in (`false` in the repo `appsettings.json`, absent in environment yaml). Lets a developer fill an empty local DB from Bolt. |
| `IsForceReadValid` | `ForceRead` and `MainDatabaseName` differs from `BoltDatabaseName` (case-insensitive). When they are equal (pointing at the dev/standard DB) `ForceRead` is ignored and `BoltEqualizeHostedService` logs a warning. |
| `CanWrite` | `Enable && Branch == "Development" && Environment == Development` — only the dev cluster writes to Bolt and owns the Bolt DB schema. Local runs (`Branch = "Local"`) never write. |
| `CanRead` | `Enable && !CanWrite && (Environment != Development \|\| IsForceReadValid)` — every non-dev environment (prod, pre-dev, sandbox) applies Bolt; dev never reads; local reads only with a valid `ForceRead`. |

- All `IBaseBoltDbContext.AddOrUpdate` / `Delete` helpers (`Database/Extensions.cs`) return `false` unless `CanWrite`.
- Write permission for every Bolt endpoint (bulk and single): `BoltOptions.GetWriteDeniedMessageCode(tenantId, applicationId)` (extension method in `BiUM.Bolt.Services.BoltPermissions`; `BoltOptions` in Core only holds settings and `CanWrite` / `CanRead`) returns `bolt_write_not_allowed` unless `CanWrite`, `bolt_system_application_required` unless tenant is System **and** application is BiDynamic (`Ids.Application.BiDynamic.Id`), else `null`. Check it first, before touching the Bolt DB.
- Readers never create or migrate the Bolt DB; a missing Bolt DB only logs an equalize error. The Bolt DB health check is registered only on the writer.
- `SyncBolt()` (called from the ms `SyncAll`) only runs on the writer: `InitialiseAsync` (Bolt DB `MigrateAsync` when `BiApp.<Domain>.Migrations.<Provider>.Bolt` exists, else `EnsureCreated`; the `.Bolt` suffix is `BoltMigrations.AssemblySuffix`, passed to `EfMigrationsAssemblyResolver` / `EfDatabaseInitialiser`) + `SeedAsync`, under the `startup-bolt` distributed lock ([Agents.DistributedLock.md](Agents.DistributedLock.md)). Errors propagate (startup fails like a main-DB migration error).
- Reading is **not** part of startup: `BoltEqualizeHostedService` (registered by `AddBolt`) runs `EqualizeAsync` once after `ApplicationStarted`, in the background, when `CanRead`, through `BoltEqualizeRunner` under the `bolt-equalize` distributed lock (`TryAcquireAsync`: with several pods only one applies, the others log and skip; `LockLost` cancels). Failures are logged and written to `__BOLT_STATUS`; the app keeps running. The same runner applies Bolt on demand while the ms is running (§9).
- Read permission for the on-demand endpoints: `BoltOptions.GetReadDeniedMessageCode(tenantId, applicationId)` (`BoltPermissions`) returns `bolt_read_not_allowed` unless `CanRead`, `bolt_system_application_required` unless System tenant + BiDynamic application.

## 2. Writing (dev)

- Each ms exposes `UpdateBolt<Entity>(id)` repository methods: load the dev row + children (`AsNoTracking`), compute Bolt rows to delete, call `_boltContext.AddOrUpdate(order, nameof(DbSet), …)` / `Delete(…)`, then `_boltContext.SaveChangesAsync()`. They must call `GetWriteDeniedMessageCode` first and reject non-System records (`bolt_system_record_required`).
- **Deletes** (`Delete` overloads, shared `DeleteCoreAsync`): the Bolt row is read ignoring query filters. Live `IBaseEntity` row → `DELETED = true` + delete transaction; already deleted or missing → nothing (no transaction); non-`IBaseEntity` rows (translations) are removed from Bolt. Returns `true` only when a transaction was added.
- **Tombstones** (`DeleteOrTombstone`, bulk push only): same as `Delete`, but a dev-deleted `IBaseEntity` that was never in Bolt is added to Bolt once with `DELETED = true` plus a delete transaction, so environments that still have the record (created before Bolt) delete it. The next push finds it already deleted and writes nothing. `IBaseBoltDbContext.DeleteOrTombstone` has a default implementation that falls back to `Delete`; a ms implements it in its `BoltDbContext` to enable tombstones.
- **Push sources include deleted roots**: `GetIdsAsync` returns System roots ignoring query filters; `UpdateBolt<Entity>` loads children ignoring filters, upserts live rows, sends deleted rows through `DeleteOrTombstone` (a deleted root deletes all its children) and `Delete`s Bolt rows that no longer exist in dev.
- **Delete APIs**: the ms delete endpoints (e.g. Parameters `DeleteParameter`, `DeleteParameterValue`) call `Delete` for the deleted row after the main transaction commits (`AfterCommitEventScope.RunAfterCommitAsync`), only when `GetWriteDeniedMessageCode` is `null` and the record is System; nothing is written when the row is not live in Bolt.
- **Same-data skip**: `AddOrUpdate` compares the dev row with the Bolt row via `BoltEntityComparer` (all mapped scalar properties except `CorrelationId`, `Created`, `CreatedTime`, `CreatedBy`, `Updated`, `UpdatedTime`, `UpdatedBy`). Unchanged rows are neither updated nor listed in `__BOLT_TRANSACTION.IDS`; if nothing changed no transaction row is written. Saving a record without changing data therefore produces no Bolt traffic.
- **Environment-local columns (`[BoltLocal]`)**: `BiUM.Core.Common.Attributes.BoltLocalAttribute` on an entity property marks a value that belongs to each environment (credentials, secrets, environment URLs/hosts, Firebase config). The writer sends a shallow copy with these properties emptied (`null`; non-nullable string `""`; value type `default`) — the dev entity is not modified — in `AddOrUpdate` and tombstones (`BoltLocalProperties.ForBolt`). `BoltEntityComparer` ignores them, so changing only a local value in dev produces no Bolt traffic. The reader inserts new rows with the empty values (fill them on screen in that environment) and, when updating an existing row, keeps the local values (`BoltLocalProperties.KeepLocalValues`). Other columns of a System row edited in a reader environment are overwritten by the next push of that row. Example: Configuration `SERVICE_AUTHENTICATION`, `EVENT_CREDENTIAL`, `APPLICATION_CLIENT.CLIENT_SECRET`, `APPLICATION_REGISTRATION_CONFIG.REGISTER_WEB_URL`, `APPLICATION_FIREBASE`.
- The Bolt context does **not** use `LazyTransactionBeginInterceptor` (only the main context does); each Bolt `SaveChanges` is its own EF transaction.

## 3. Bulk push ("Tümünü Bolt'a Gönder")

- `IBoltPushSource` (`Name`, `Order`, `GetIdsAsync`, `PushAsync(id)`): one per root entity type. Register with `services.AddBoltPushSource<TSource>()` after `AddBolt`. BiUM registers its own sources for `__TRANSLATION*` (`DomainTranslations`, order 1000), `__CRUD*` (`DomainCruds`, 1001) and `__DYNAMIC_API*` (`DomainDynamicApis`, 1002) via `IBoltBaseTablesService`.
- `IBoltBulkPushService.StartAsync()` (`GetWriteDeniedMessageCode`: dev writer + System tenant + BiDynamic application) starts a background job in the singleton `BoltBulkPushJobRunner` and returns immediately (`BoltBulkPushJobDto`: `Id`, `Status` Running/Completed/CompletedWithErrors/Failed, `Total`, `Processed`, `Failed`, `Errors`). One job at a time across all pods (`bolt-bulk-push` distributed lock, held until the job ends; `LockLost` cancels the job). When the lock is held, start returns the current running job, or `bolt_push_already_running` when it cannot be read.
- Job state: `BoltBulkPushJobStore` writes progress (at most once a second and at the end) to Redis when `IRedisClient` is registered (`bium:bolt-push:{environment}:{domain}:{jobId}` and `…:current`, TTL 1 day), so `GetBoltAllJob` works from any pod; otherwise in pod memory.
- Each root is pushed in its own DI scope with the caller's correlation context but a **new `CorrelationId`** (`CorrelationContext.WithCorrelationId`), so the reader applies roots as separate groups.
- `GetAsync(jobId)` returns progress (`bolt_push_job_not_found` when unknown). Message codes are constants on `BoltBulkPushService` (`AlreadyRunningMessageCode`, `JobNotFoundMessageCode`).
- HTTP: `BoltController` under `/api/base/Bolt/` — `UpdateBoltAll`, `GetBoltAllJob?jobId=`, `UpdateBoltDomainTranslation`, `UpdateBoltDomainCrud`, `UpdateBoltDomainDynamicApi` (`{ id }`; the Domain Translations screen has an "Update Bolt" row action calling `UpdateBoltDomainTranslation` with `{ id, microserviceId }`). The job runs **all** push sources of the ms that receives the request (its own tables + BiUM base tables), so there is no per-ms `UpdateBoltAll` endpoint: the gateway maps `/api/<ms>/base/*` to `/api/base/*`, and the BiDynamic frontend routes `api/base/Bolt/...?microserviceId=<id>` to that ms (`BASE_ENDPOINTS_REQUIRING_MS_ID`). The "Tümünü Bolt'a Gönder" action lives on the Configuration Microservices list as a row action (`microserviceId = row.id`, dev only).
- Message codes above are seeded by BiUM (see §7); they also travel to other environments through the `DomainTranslations` source.

## 3a. Generic entity push (`IBoltEntityService`)

For definition tables that need no custom logic, a ms registers push sources instead of writing `UpdateBolt*` code (`Services/BoltEntityService.cs`, registered by `AddBolt` even when Bolt is disabled, so repositories can always inject it):

| Registration | Push unit | Ids |
|---|---|---|
| `AddBoltEntityPushSource<TEntity>(order)` | one row | System rows (`ITenantBaseEntity.TenantId == System`; non-tenant entities: all rows), deleted included |
| `AddBoltEntityPushSource<TEntity, TTranslation>(order)` | row + its `TranslationBaseEntity` rows (`RECORD_ID`); Bolt translations missing in dev are deleted | same |
| `AddBoltTreePushSource<TEntity>(order)` | root + all System descendants by `ParentId` in one group (parents before children for the reader); Bolt descendants missing in dev are deleted | System roots (`ParentId == null`) |
| `AddBoltChildPushSource<TEntity, TChild>(order, x => x.ParentKey)` | row + child rows by the FK; Bolt children missing in dev are deleted | System rows |

- Every push checks `GetWriteDeniedMessageCode` and rejects non-System rows (`bolt_system_record_required`). A deleted row (or deleted root / parent: all its rows) goes through `DeleteOrTombstone`.
- The DbSet name written to `__BOLT_TRANSACTION.TABLE_NAME` is the Bolt context property of type `DbSet<TEntity>`.
- Delete APIs call `IBoltEntityService.DeleteAfterCommitAsync<TEntity>(id)` when the row is really removed (no-op unless dev writer + System tenant + BiDynamic; deletes only rows live in Bolt). Deactivated rows (`Active = false`) go with the next push like any edit.
- Do not use it for counters or environment-specific state (e.g. number sequences), or when children must be filtered or transformed; write a custom `IBoltPushSource` then.

## 4. Reading (`EqualizeAsync`)

- Queries are LINQ (`BoltTransactionQueries.Pending`), so equalize runs on PostgreSQL and MSSQL. Reads `__BOLT_STATUS` (newest active row → `LAST_TRANSACTION_ID`; older active rows, e.g. left by pods that ran concurrently before the lock, are deactivated). If that transaction is not found in Bolt (e.g. Bolt DB recreated) all Bolt transactions are replayed.
- Transactions are grouped by `CorrelationId`; each group is saved in one transaction (`ITransactionalUnitOfWorkRunner`). Entities are taken from the **current** Bolt row (not a snapshot), upserted/deleted by `Id`, parents ordered by `ParentId` when present (`OrderHierarchically`: a row whose parent is not in the same group, e.g. a resource under an unchanged menu, is treated as a root, and cyclic rows are still applied once, so no row of the group is dropped).
- Delete transactions act on the **local** rows with those ids (the Bolt row may already be gone for hard-deleted entities): rows that are missing or already deleted locally are skipped, others are removed (soft delete for `IBaseEntity`).
- Same-data skip also applies here (rows equal to the local row are not updated → no entity events). If the same entity appears in several transactions of one group, the last instance wins.
- Runs inside `AuditSuppressionScope` (`BiUM.Core.Audit`): `EntitySaveChangesInterceptor` publishes no `AuditLogEvent` for Bolt-applied changes. Runs inside `EntityEventSuppressionScope` too: no entity Created/Updated/Deleted events are published for Bolt-applied changes.
- On error a new active `__BOLT_STATUS` row stores the last successful transaction and the error; the next start resumes from there.
- `EqualizeAsync` returns `BoltEqualizeResult` (pending groups at start, applied groups, cleared cache keys, error). `GetPendingAsync` returns the groups/transactions not applied yet, the time of the last applied transaction and the error of the active status row.
- **Cache clear after equalize** (`BoltCacheCleaner`): when at least one group was applied (also when a later group failed), the reader deletes its own Redis keys `biapp:{domain}:*` (`RedisKeyPattern.DomainPrefix`: `BiAppOptions.Domain` without dots, lowercase — `EnergyTracking` / `Energy.Tracking` → `biapp:energytracking:`), so definitions changed by Bolt are not served from a stale cache (Bolt writes bypass the handlers that normally invalidate caches). Keys that are state, not cache, are kept: each ms lists them with `services.AddBoltCacheKeep("<redis glob>", …)` (e.g. Authentication keeps `biapp:authentication:revoked-login:*`). No Redis client → no-op; failures are logged, never thrown. Only the pod that holds the equalize lock clears; other pods' in-memory L1 caches expire on their own short TTL.

## 5. Large roots

- **Chunked compare (writer)**: `AddOrUpdate` (list) and `Delete*` process ids in chunks of `Extensions.ExistingRowsQueryChunkSize` (1000): load that chunk's Bolt rows, compare, stage, drop. Only one chunk of Bolt rows is in memory; one transaction row per call lists all changed ids.
- **Chunked save (writer)**: `IBaseBoltDbContext.FlushAsync()` (default implementation: `SaveChangesAsync` + `ChangeTracker.Clear()`) lets a ms push a large root in parts. Each part writes its own data and transaction rows under the same `CorrelationId`, so readers still see one group. Parents must be flushed before their children (FK order across saves). A failure mid-root leaves a partial group in Bolt that readers apply; the next push completes it (already written rows are skipped as same data). Example: Parameters `UpdateBoltCountry` flushes country/states/cities/calendars first, then reads city translations from dev 100 cities at a time and flushes each part.
- **Chunked apply (reader)**: `EqualizeAsync` loads Bolt and local rows per 1000 ids and saves the group every 1000 staged rows (`ChangeTracker.Clear()` in between). Entities with `ParentId` are loaded and ordered as one chunk and not flushed mid-transaction. On error the status keeps the last fully applied group; the next run replays the group and skips rows already applied.
- The Bolt DbContext uses a 180 s command timeout (`BoltCommandTimeoutSeconds`). Ms push code should avoid `NOT IN (large list)` on Bolt: load Bolt ids by parent and diff in memory.

## 6. Schema

- Bolt DB name = `BoltOptions.BoltDatabaseName` (`DatabaseName`, else main DB name) on the Bolt server (`BoltOptions:ConnectionString` with `{0}`).
- With migrations (`add-migration.ps1` creates `<Domain>.Migrations.Postgres.Bolt` / `.Mssql.Bolt` when `AddBolt<BoltDbContext` is present) only the writer migrates the Bolt DB. An existing Bolt DB created by `EnsureCreated` must be dropped before the first migration-based start.
- A ms `BoltDbContext` subclasses the main context; the main context's Bolt-options constructor must be `protected` so design-time tools and DI see a single public constructor.

## 7. BiUM message translations

- `BiUMTranslationSeeder.SeedAsync(IDbContext, IEnumerable<IBiUMTranslationSeedSource>)` (`BiUM.Specialized/Database`) runs at the end of `SyncDatabase()` with every registered `IBiUMTranslationSeedSource` (inside the `startup-seed` lock and the same `ITransactionalUnitOfWorkRunner` transaction) in every environment and every ms. Every ms `SyncAll` must call `SyncDatabase()`.
- Data: `BiUMTranslationSeedData` (Specialized, BiUM-wide codes such as `redis_*`) plus `BoltTranslationSeedData` (`BiUM.Bolt/Database`, all `bolt_*` codes, registered by `AddBolt` as an `IBiUMTranslationSeedSource`, so only Bolt ms get them) — for the BiDynamic application in 11 languages, with **fixed UUID v7 ids** for `__TRANSLATION` and `__TRANSLATION_DETAIL`, so every environment gets the same ids and Bolt sees them as same data.
- Insert-only: an existing translation is matched by `APPLICATION_ID` + `CODE`, a detail by `TRANSLATION_ID` + `LANGUAGE_ID` (or the seed id). Existing rows and texts edited on screen are never overwritten; a seed row deleted locally (`DELETED = true`) is not re-added.
- A new BiUM message code is added to `BiUMTranslationSeedData` (or `BoltTranslationSeedData` for a `bolt_*` code) with new fixed ids; no ms script is needed. A BiUM package with its own codes adds another `IBiUMTranslationSeedSource`.

## 8. Status in Redis and the Microservices list

- `BoltStatusStore` (singleton, registered by `AddBolt` even when Bolt is disabled; `IBoltStatusReader` for other services) keeps the latest state per ms in Redis without TTL: `bium:bolt-status:{serviceKey}:push` (no environment segment, every environment has its own Redis; last bulk push, written by `BoltBulkPushJobStore`), `:compare` and `:compare-items` (last compare job and its results, TTL 1 day), `:equalize` (last Bolt apply: trigger Startup/Manual, status, pending/applied groups, cleared cache keys, error). Without Redis the values stay in pod memory.
- `serviceKey` = `BoltServiceKey.Normalize`: letters and digits only, lowercase, a leading `api/` removed. The ms domain (`Energy.Tracking`) and the Configuration microservice root path (`energy/tracking`) give the same key (`energytracking`), so Configuration reads every ms's status with one Redis `MGET` and shows it as columns of the Microservices list. The keys are protected in the Redis admin screen.

## 9. Compare (dev ↔ Bolt) and on-demand apply

**Compare (dev writer, `IBoltCompareService`)**
- Dry run: `BoltDryRunScope.Begin(rootId)` (`BiUM.Bolt.Database`, `AsyncLocal`) makes the `AddOrUpdate` / `Delete` / `DeleteOrTombstone` helpers record what they would write (`BoltDryRunChange`: order, table, row id, Add/Update/Delete/Tombstone, changed columns from `BoltEntityComparer.GetDifferences` with dev and Bolt values) instead of staging entities or transaction rows. The ms push code runs unchanged, so the compare shows exactly what "Send to Bolt" would write, including dependencies the push code sends first (e.g. Configuration field → component/data type) and `[BoltLocal]` handling. `BoltEntitySaveChangesInterceptor` (`BiUM.Bolt.Interceptors`) throws if a Bolt context tries to save changes during a dry run.
- `BoltCompareEngine.CompareAsync(source, rootId)` runs `IBoltPushSource.PushAsync` in a dry run and returns one `BoltCompareItemDto` per push unit (key `{source}:{rootId:N}`, root name from `Code`/`Name`/`Path`/`Title`, kind New/Changed/Deleted/Error, entries with a `Dependency` flag for rows written with a lower order than the root, at most 500 entries) or `null` when nothing differs. The first root seen tells the source's root table.
- Bolt-only roots: after all roots of a source, `FindBoltOnlyAsync` lists live rows of the root table in Bolt (`ParentId == null` for trees) whose id does not exist in dev at all (hard deleted), kind `BoltOnly`.
- `POST /api/base/Bolt/StartBoltCompare`: background job (`BoltCompareJobRunner`, `bolt-compare` lock, one job per ms) over all push sources in `Order`; progress and results in `BoltStatusStore`.
- `POST /api/base/Bolt/PushBoltCompareItem { key }`: pushes that one root with the source's own push code (new `CorrelationId`, so readers apply it as one group with its dependencies), then compares it again and updates/removes the stored result. Only single items, no multi-select. Refused for `BoltOnly` (`bolt_compare_item_bolt_only`) and while a compare job runs (`bolt_compare_already_running`).
- `POST /api/base/Bolt/DeleteBoltCompareItem { key }`: only for `BoltOnly` items (`bolt_compare_item_not_bolt_only`): deletes the root (and its Bolt descendants by `ParentId`) in Bolt with a delete transaction, so readers delete it too.
- All compare endpoints use `GetWriteDeniedMessageCode`; unknown keys give `bolt_compare_item_not_found`.

**On-demand apply (readers, `IBoltEqualizeService`)**
- `POST /api/base/Bolt/Equalize`: starts `EqualizeAsync` in the background without a restart (same runner, lock, audit/event suppression and cache clear as startup); `bolt_equalize_already_running` when another run holds the lock.
- `GET /api/base/Bolt/GetEqualizeStatus`: pending groups/transactions, last applied transaction time, last error and the last run.

**UI (Configuration)**
- Microservices list columns come from `IBoltStatusReader`; row actions call the endpoints above on the row's ms (`microserviceId` in the POST body). Read endpoints for the compare results and the equalize status are Configuration APIs (results from Redis, equalize status through `IHttpClientsService` with `targetMicroserviceId`), because BiDynamic routes GET calls by the service's own microservice.
