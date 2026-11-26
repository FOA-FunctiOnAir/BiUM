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
- Write permission for every Bolt endpoint (bulk and single): `BoltOptions.GetWriteDeniedMessageCode(tenantId, applicationId)` returns `bolt_write_not_allowed` unless `CanWrite`, `bolt_system_application_required` unless tenant is System **and** application is BiDynamic (`Ids.Application.BiDynamic.Id`), else `null`. Check it first, before touching the Bolt DB.
- Readers never create or migrate the Bolt DB; a missing Bolt DB only logs an equalize error. The Bolt DB health check is registered only on the writer.
- `SyncBolt()` (called from the ms `SyncAll`) only runs on the writer: `InitialiseAsync` (Bolt DB `MigrateAsync` when `BiApp.<Domain>.Migrations.<Provider>.Bolt` exists, else `EnsureCreated`) + `SeedAsync`. Errors propagate (startup fails like a main-DB migration error).
- Reading is **not** part of startup: `BoltEqualizeHostedService` (registered by `AddBolt`) runs `EqualizeAsync` once after `ApplicationStarted`, in the background, when `CanRead`. Failures are logged and written to `__BOLT_STATUS`; the app keeps running.

## 2. Writing (dev)

- Each ms exposes `UpdateBolt<Entity>(id)` repository methods: load the dev row + children (`AsNoTracking`), compute Bolt rows to delete, call `_boltContext.AddOrUpdate(order, nameof(DbSet), …)` / `Delete(…)`, then `_boltContext.SaveChangesAsync()`. They must call `GetWriteDeniedMessageCode` first and reject non-System records (`bolt_system_record_required`).
- **Same-data skip**: `AddOrUpdate` compares the dev row with the Bolt row via `BoltEntityComparer` (all mapped scalar properties except `CorrelationId`, `Created`, `CreatedTime`, `CreatedBy`, `Updated`, `UpdatedTime`, `UpdatedBy`). Unchanged rows are neither updated nor listed in `__BOLT_TRANSACTION.IDS`; if nothing changed no transaction row is written. Saving a record without changing data therefore produces no Bolt traffic.
- The Bolt context does **not** use `LazyTransactionBeginInterceptor` (only the main context does); each Bolt `SaveChanges` is its own EF transaction.

## 3. Bulk push ("Tümünü Bolt'a Gönder")

- `IBoltPushSource` (`Name`, `Order`, `GetIdsAsync`, `PushAsync(id)`): one per root entity type. Register with `services.AddBoltPushSource<TSource>()` after `AddBolt`. BiUM registers its own sources for `__TRANSLATION*` (`DomainTranslations`, order 1000), `__CRUD*` (`DomainCruds`, 1001) and `__DYNAMIC_API*` (`DomainDynamicApis`, 1002) via `IBoltBaseTablesService`.
- `IBoltBulkPushService.StartAsync()` (`GetWriteDeniedMessageCode`: dev writer + System tenant + BiDynamic application) starts a background job in the singleton `BoltBulkPushJobRunner` and returns immediately (`BoltBulkPushJobDto`: `Id`, `Status` Running/Completed/CompletedWithErrors/Failed, `Total`, `Processed`, `Failed`, `Errors`). One job at a time per pod; a second start returns the running job. Job state is in memory (per pod).
- Each root is pushed in its own DI scope with the caller's correlation context but a **new `CorrelationId`** (`CorrelationContext.WithCorrelationId`), so the reader applies roots as separate groups.
- `GetAsync(jobId)` returns progress (`bolt_push_job_not_found` when unknown).
- HTTP: `BoltController` under `/api/base/Bolt/` — `UpdateBoltAll`, `GetBoltAllJob?jobId=`, `UpdateBoltDomainTranslation`, `UpdateBoltDomainCrud`, `UpdateBoltDomainDynamicApi` (`{ id }`). Microservices also expose their own route (e.g. Parameters `POST /api/parameters/Parameter/UpdateBoltAll`, `GET …/GetBoltAllJob`) for screen page actions.
- Message codes above must exist in the ms `__TRANSLATION` table (they travel to other environments through the `DomainTranslations` source).

## 4. Reading (`EqualizeAsync`)

- Reads `__BOLT_STATUS` (active row → `LAST_TRANSACTION_ID`). If that transaction is not found in Bolt (e.g. Bolt DB recreated) all Bolt transactions are replayed.
- Transactions are grouped by `CorrelationId`; each group is saved in one transaction (`ITransactionalUnitOfWorkRunner`). Entities are taken from the **current** Bolt row (not a snapshot), upserted/deleted by `Id`, parents ordered by `ParentId` when present.
- Same-data skip also applies here (rows equal to the local row are not updated → no entity events). If the same entity appears in several transactions of one group, the last instance wins.
- Runs inside `AuditSuppressionScope` (`BiUM.Core.Audit`): `EntitySaveChangesInterceptor` publishes no `AuditLogEvent` for Bolt-applied changes. Entity Created/Updated/Deleted events are still published (consumers rely on them). The ms AutoMapper profile must include the Domain assembly so entity events can be mapped.
- On error a new active `__BOLT_STATUS` row stores the last successful transaction and the error; the next start resumes from there.

## 5. Schema

- Bolt DB name = `BoltOptions.BoltDatabaseName` (`DatabaseName`, else main DB name) on the Bolt server (`BoltOptions:ConnectionString` with `{0}`).
- With migrations (`add-migration.ps1` creates `<Domain>.Migrations.Postgres.Bolt` / `.Mssql.Bolt` when `AddBolt<BoltDbContext` is present) only the writer migrates the Bolt DB. An existing Bolt DB created by `EnsureCreated` must be dropped before the first migration-based start.
- A ms `BoltDbContext` subclasses the main context; the main context's Bolt-options constructor must be `protected` so design-time tools and DI see a single public constructor.