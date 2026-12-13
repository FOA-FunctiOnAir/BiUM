# Agents.MsStructure.md — FOA microservice technical structure

This document describes the **shared technical shape** of FOA microservices built on **BiUM**. It is the single place for layer names, startup patterns, and cross-cutting integration points. **Business domain** for a specific service belongs in that service’s `AGENTS.md` and any `Agents.*.md` files there.

BiUM behavior (CRUD, HTTP clients, correlation, messaging, compensation, etc.) is detailed in the other `Agents.*.md` files in this repository.

## 1. Typical solution layout (Clean Architecture)

Most `BiApp.*` services use four main projects:

| Project | Role |
|--------|------|
| `{Service}.API` | ASP.NET Core host, controllers, `Program.cs`, static files if any |
| `{Service}.Application` | Use cases, MediatR handlers, DTOs, validators, repository **interfaces**, `ConfigureServices` entry for application DI |
| `{Service}.Domain` | Entities, domain markers, minimal logic |
| `{Service}.Infrastructure` | EF Core `DbContext`, repository implementations, `ConfigureServices` / `ConfigureApps` |

Optional migration projects (lazy via repo-root **`add-migration.ps1`**): solution folder **Migrations** with `{Domain}.Migrations.Postgres`, `.Mssql`, and when `AddBolt` is used `.Postgres.Bolt` / `.Mssql.Bolt`. See [Agents.Database.md](Agents.Database.md).

Optional: `{Service}.Contract` for gRPC or shared DTOs consumed by other apps.

```mermaid
graph TD
    API[*.API] --> App[*.Application]
    App --> Domain[*.Domain]
    Infra[*.Infrastructure] --> App
    Infra --> Domain
```

Dependency rule: **Domain** has no reference to Application or Infrastructure. **Application** references Domain only. **Infrastructure** references Application and Domain to implement interfaces.

## 2. `Program.cs` and BiUM host wiring

A typical `Program.cs`:

1. Builds the web application and configuration (optional: `OverrideAppLocalServices()` in DEBUG).
2. Calls **`ConfigureCoreServices()`**, **`ConfigureInfrastructureServices()`**, **`ConfigureSpecializedServices()`** on the builder (BiUM extension pattern).
3. Registers domain-specific services, commonly:
   - `AddDomainApplicationServices(configuration)` — MediatR, application marker, mapping profile (`AddBiUMMapping`), etc.
   - `AddDomainInfrastructureServices(configuration)` — database, repositories, Bolt if used.
4. Calls **`ConfigureSpecializedHost()`** when required by the template.
5. After `Build()`:
   - Optional: `UseMigrationsEndPoint()` in Development.
   - **`await app.Services.SyncAll()`** or similar when the solution defines startup sync (database initialiser, Bolt sync).
6. Pipeline: **`UseCore()`** → **`UseInfrastructure()`** → **`UseSpecialized()`**.
7. Domain pipeline hooks: e.g. `AddDomainInfrastructureApps()`.
8. Maps controllers / Razor / gRPC / health as needed.

Exact names may vary (`AddDomain*` vs `Add*ApplicationServices`); the **idea** is: BiUM first, then domain DI, then BiUM middleware order.

## 3. API surface

### 3.1 Service identity (compound / multi-segment names)

When a microservice name has **more than one logical segment** (e.g. bounded context + feature, as in solution `BiApp.Education.Coach`), align these consistently:

| Artifact | Convention | Example (`BiApp.Education.Coach`) |
|----------|------------|-------------------------------|
| **`BiAppOptions.Domain`** | PascalCase segments **joined without a separator** (no dot). The lower-case value is the service's own RabbitMQ exchange, `EntityChangesCommitted.Domain` and the migrations assembly segment (`BiApp.{Domain}.Migrations.*`). | `EducationCoach`, `EducationAssessment` |
| **`HttpClientsOptions.Domains` / `BiGrpcOptions.Domains` keys** | Segments joined with **`-`**, lowercase | `education-coach` |
| **`[BiUMRoute("...")]`** (`BiUM.Specialized`) | Lowercase segments separated by **`/`** (URL segment under `/api/`). Resolves to `/api/{segments}/[controller]/[action]`. | `[BiUMRoute("education/coach")]` |
| **PostgreSQL database name** (and similar identifiers) | Segments joined with **underscore `_`**, lowercase | `education_coach` |

Single-segment services keep the same rules without dots (e.g. `BiAppOptions.Domain`: `Accounts`, route: `[BiUMRoute("accounts")]`, domain map key: `accounts`).

In **`appsettings.Local.json`**, list entries under `BiGrpcOptions.Domains` and `HttpClientsOptions.Domains` **in alphabetical order by key** so diffs stay predictable.

### 3.2 Controllers and responses

- Controllers often inherit **`ApiControllerBase`** (BiUM.Specialized) and use **`IMediator`** for CQRS.
- Route prefix may be set with **`[BiUMRoute("...")]`** so the service is grouped under a stable API segment (e.g. gateway routing).
- Responses commonly use **`ApiResponse<T>`** / **`ApiResponse`** from BiUM.Contract.

See [Agents.RequestPipeline.md](Agents.RequestPipeline.md) for request transactions, rollback on failed `ApiResponse`, and exception handling.

## 4. Application layer (CQRS)

- Handlers live under **`Features/{Area}/Commands/...`** and **`Features/{Area}/Queries/...`** (or equivalent folder names).
- **MediatR** dispatches commands and queries from controllers.
- **Mapping** profiles (`BiUM.Core.Mapping.Profile`, engine-agnostic — [Agents.Mapping.md](Agents.Mapping.md)) inherit BiUM’s **`MappingProfile<TApplicationMarker, TDomainMarker>`** pattern.
- **FluentValidation** may validate commands/queries where configured.

### GetFw*ForParameter (parameter select)

Endpoint-backed parameters (`BiParameterSelect` / `GetFwParameterValues`) call **`GetFw{Entity}ForParameter`** on the owning microservice. All such endpoints share one CQRS shape:

| Layer | Standard |
|-------|----------|
| **Query** | `record GetFwXForParameterQuery : BasePaginatedForValuesQueryDto<GetFwXForParameterDto>` plus optional domain filters (`CountryId`, `StateId`, `EntryId`, …). Inherits **`Q`**, **`PageStart`**, **`PageSize`**, **`SelectedIds`**, **`ExcludedIds`** from `BaseQuery`. |
| **Handler** | `IPaginatedForValuesQueryHandler<GetFwXForParameterQuery, GetFwXForParameterDto>` — forwards `query.SelectedIds`, `query.ExcludedIds`, `query.Q`, `query.PageStart`, `query.PageSize` (and domain props) to the repository. |
| **DTO** | `GetFwXForParameterDto : BaseForValuesDto<TEntity>` (`Id`, `Name`); entity → DTO mapping via base `IMapFrom<TEntity>` (override `Mapping` when needed). Same generic as ForNames. |
| **Repository** | `Task<PaginatedApiResponse<GetFwXForParameterDto>> GetFwXForParameter(IReadOnlyList<Guid>? selectedIds, IReadOnlyList<Guid>? excludedIds, string? q, int? pageStart, int? pageSize, …)` — **`selectedIds` then `excludedIds` then `q`** when no extra filters; domain filters come first when present. |
| **Repository impl** | Build filtered `IQueryable` → **`ToForParameterPaginatedListAsync<TSource,TDestination>`** (applies **`ApplyExcludedIds`**, paginates, **`MergeSelectedIdsAsync`** on unfiltered base query). Use **`ProjectToForParameterPaginatedListAsync`** when SQL projection is preferred over full entity load + map. |

Static parameter values (`BiApp.Parameters` / `GetParameterValueByParameterId`) use the same merge helper. Outbound calls from Parameters or other services must pass **`selectedIds`** and **`excludedIds`** through `IHttpClientsService` query building (see [Agents.HttpClientService.md](Agents.HttpClientService.md)).

**`ApplyExcludedIds`** / **`ApplyIncludedIds`**: `BiUM.Specialized.Database.Extensions` — `IQueryable<TSource>` where `TSource : IEntity`, plus an `IEnumerable` overload with `getId`. Use **`ApplyExcludedIds`** on the paginated query only; do not apply before `MergeSelectedIdsAsync`. Use **`ApplyIncludedIds`** when an empty allow-list should mean **no id restriction** (optional filter).

**`ApplyForNamesIds`**: For **`GetFw*ForNames`** only — null or empty **`ids`** yields **no rows**; otherwise restrict to the given id list. Optional **`Expression<Func<TSource, Guid>>`** selector when the lookup key is not entity **`Id`** (e.g. **BiApp.Energy.Tracking** `AssetId`).

**List ordering**: definition lists and select (`GetFw…ForParameter`) lists order explicitly in the repository before paging: optional `SortOrder`, then the name (translated name in `CorrelationContext.LanguageId` when the entity has a translation table: `x.XTranslations.Where(t => t.LanguageId == … && t.Column == nameof(X.Name)).Select(t => t.Translation).FirstOrDefault() ?? x.Name`), then `Id`. Activity / log lists keep the BiUM default (`Created` ↓, `CreatedTime` ↓, `Id` ↓; see [Agents.Database.md](Agents.Database.md)). `SelectToForParameterPaginatedListAsync` already orders by the projected `Name`.

**`ToForParameterPaginatedListAsync`**: single-call pipeline for ForParameter repositories (`ApplyExcludedIds` + `ToPaginatedListAsync` + `MergeSelectedIdsAsync`). Pass **`PaginationQuery.ToPageBaseQuery(pageStart, pageSize)`** (or the convenience `pageStart`/`pageSize` overload on `ToForParameterPaginatedListAsync` only).

**`ApplyContains` family** (`BiUM.Specialized.Database.Extensions`, `Extensions.Contains.cs`): Turkish/English-safe `Contains` filtering, replacing hand-rolled `field.ToLower().Contains(q.ToLower())` / `field.ToUpper().Contains(q.ToUpper())` and single-table normalization (e.g. collapsing `i/ı/İ/I` to one bucket). Builds the predicate twice — once folding `i→İ`, `ı→I` (Turkish `ToUpper` rule) and once folding only `i→I` and leaving `ı` untouched (invariant/English `ToUpper` rule), each followed by a plain `.ToUpper()` — and `OR`s the two `Contains` calls, so `ı`/`i` (English-style) match each other but never cross-match `İ`/`I` (Turkish-style), while a plain ASCII `i`/`I` search matches either. Other Turkish diacritics (Ş/Ğ/Ü/Ö/Ç) are folded to their ASCII base letter in both rules (diacritic-insensitive, not culture-ambiguous). Everything is built with `Expression.Call`/`Expression.Replace`/`Expression.OrElse` so it translates to SQL — never call `.ToUpper(CultureInfo)` directly in a query, Npgsql/EF Core cannot translate the culture-parameterized overload. Null/whitespace `search` is always a no-op (query/predicate unchanged / always-true).

- `query.ApplyContains(x => x.Name, search)` — single scalar column, chainable (ANDs with the rest of the query like any other `.Where()`).
- `query.ApplyContains(search, x => x.Name, x => x.Code, ...)` — OR across several scalar columns of the **same** entity for one search term (e.g. name-or-code lookups).
- `query.ApplyAnyContains(x => x.XTranslations, t => t.Translation, search, childFilter: t => t.LanguageId == CorrelationContext.LanguageId)` — translation-table pattern: `Any()` over a child collection navigation, matching the child's string column, optionally `&&`-ed with `childFilter` (e.g. the usual `LanguageId == CorrelationContext.LanguageId` guard). Use for any `*Translations` search (`x.FieldTranslations`, `x.ActionTranslations`, `x.ApplicationTranslations`, `x.ParameterTranslations`, `x.CountryTranslations`, …) in place of a hand-written `x.XTranslations.Any(t => t.LanguageId == … && t.Translation.ToLower().Contains(q.ToLower()))`. `childFilter` is optional (omit when there is no language/extra guard).
- `Extensions.BuildContains<T>(selector, search)` / `Extensions.BuildAnyContains<T, TChild>(collectionSelector, childSelector, search)`: the non-`IQueryable` builders, returning a raw `Expression<Func<T, bool>>` (always-true when `search` is empty, never `null`). Use these — combined with `.Or(...)` — when a single field's match must be **OR'd** with a translation-table match for the same search term (e.g. `Name` OR `XTranslations.Any(...)`), since that can't be expressed as two chained `.Where()` calls (those `AND`, not `OR`):
  ```csharp
  query.Where(Extensions.BuildContains<Action>(a => a.Name, q)
      .Or(Extensions.BuildAnyContains<Action, ActionTranslation>(a => a.ActionTranslations, t => t.Translation, q)));
  ```
- `Expression<Func<T,bool>>.Or(other)`: generic predicate combinator (parameter-safe `OrElse`), usable with any two predicates built via `BuildContains`/`BuildAnyContains`.

**`WhereExpanded` + entity-style `ApplyContains`/`ApplyAnyContains`** (`Extensions.ContainsExpand.cs`): lets a search live **inline**, mixed freely with `&&`/`||`/other conditions, inside one hand-written predicate — the thing plain chained `.Where(...).ApplyContains(...)` cannot do (chaining only `AND`s; OR-ing or nesting a search inside another condition needs `BuildContains(...).Or(...)`, which is fine for 1–2 terms but doesn't read naturally for arbitrary boolean composition). Call `.WhereExpanded(predicate)` instead of `.Where(predicate)`, then use `entity.ApplyContains(selector, search)` / `entity.ApplyAnyContains(collectionSelector, childSelector, search, childFilter?)` as plain `bool` sub-expressions anywhere inside that one predicate:
  ```csharp
  var audits = _context.Audits
      .WhereExpanded(a =>
          (!id.HasValue || a.Id == id.Value) &&
          (!tenantId.HasValue || a.TenantId == tenantId.Value) &&
          a.ApplyContains(x => x.ServiceName, serviceName));
  ```
  `WhereExpanded` runs a dedicated `ExpressionVisitor` **once, at query-build time** (not per row) that recognizes calls to these two specific methods by `MethodInfo` and rewrites them in place into the same `Replace`/`ToUpper`/`Contains`/`OrElse` subtree `BuildContains`/`BuildAnyContains` would have produced — by the time EF Core sees the tree, no custom method call remains, so it translates and runs server-side exactly like the chained form. This only works through `WhereExpanded`; a plain `.Where(a => a.ApplyContains(...))` throws "could not be translated" at query execution (EF Core cannot translate an arbitrary custom method call, and `a.ApplyContains(...)` touches the query parameter so it can't be client-evaluated either) — this is intentional: it fails loudly rather than guessing. Outside any `IQueryable` (LINQ-to-Objects, unit tests, a plain C# `if`), the **same two methods also run as real code** — a small built-in expression **interpreter** (member access, null-forgiving chains, ternary, string concatenation — no `Expression.Compile()`, so no JIT/dynamic-method cost per call) evaluates the selector directly against the live object; a selected field or a null-forgiving chain that turns out null is treated as empty/no-match, never an exception. Prefer `WhereExpanded` for anything hitting the database; the direct-call form is for composing the identical logic outside a query.

**ProjectTo helpers** (`ProjectToListAsync`, `ProjectToFirstOrDefaultAsync`, `ProjectToPaginatedListAsync`, `ProjectToForParameterPaginatedListAsync`): SQL-project via `IObjectMapper.ProjectTo`; prefer over in-memory `ToListAsync<TSource,TDestination>` when only DTO columns are needed. Paginated ProjectTo paths apply **`OrderPaginatedQuery` on the entity `IQueryable`** (SQL) before `ProjectTo`; do not sort the DTO in memory.

**BiUM.Generator** emits this pattern for entities with the ForParameter feature; new services should not hand-roll a different handler or return type (`ApiResponse<List<>>` is not valid for ForParameter).

### GetFw*ForNames (display names by id)

Framework and dynamic UI resolve stored **Guids** to human-readable labels via **`GetFw{Entity}ForNames`** on the owning microservice. All such endpoints share one CQRS shape (reference: **BiApp.Accounting** `GetFwLedgersForNames`, **BiUM** sample2 `GetFwAccountsForNames`):

| Layer | Standard |
|-------|----------|
| **Query** | `record GetFwXForNamesQuery : BaseForValuesQueryDto<GetFwXForNamesDto>`. Inherits **`Ids`** from `BaseQuery`. Optional extra props only when required (e.g. **BiApp.Parameters** `GetFwParameterValuesForNames` uses **`Id`** from `BaseQuery` for the parameter definition id). |
| **Handler** | `IForValuesQueryHandler<GetFwXForNamesQuery, GetFwXForNamesDto>` — `ValidationHelper.CheckNull(query?.Ids)` → `ApiResponse.EmptyArray<Dto>()` before the repository call; then forward `query.Ids` (and domain props such as `query.Id` when present). |
| **Controller** | `Task<ApiResponse<IList<Dto>>> GetFwXForNames([FromQuery] GetFwXForNamesQuery query)` |
| **DTO** | `GetFwXForNamesDto : BaseForValuesDto<TEntity>` (`Id`, `Name`); entity → DTO mapping via base `IMapFrom<TEntity>` (override `Mapping` when the display key is not entity `Id`, e.g. **BiApp.Energy.Tracking** `GetFwAssetIdForNames` maps `AssetId` → `Id`, `AssetName` → `Name`). |
| **Repository impl** | Build filtered `IQueryable` → **`ApplyForNamesIds(ids)`** on the stored id column (or **`ApplyForNamesIds(ids, x => x.{Column})`** when the display key is not entity `Id`). Only rows whose id is in **`ids`** are returned; null/empty **`ids`** returns no rows. Map with **`ToListAsync`** / **`ProjectToListAsync`**, **not** `ToPaginatedListAsync`; return `new ApiResponse<IList<Dto>> { Value = items }`. |

Do not use `BaseQueryDto<List<>>`, `IQueryHandler`, or `PaginatedApiResponse` for ForNames endpoints. Cross-service enrichment (e.g. **BiApp.Stocks** composed stock labels) still applies the ids filter on the local entity **before** outbound calls.

### {Verb}Fw*ForAi (AI-only endpoints)

**`Fw`** in an endpoint name means "called by the framework" (form selects, ForNames, ForParameter and similar). An endpoint bound to a screen action (filter, save, delete) or called by a BPMN flow has no `Fw` in its name: `GetCompanyAccounts`, not `GetFwCompanyAccounts`.

Every endpoint written for and called only by **BiApp.AiAssistant** is named **`{Verb}Fw{Entity}ForAi`** (`GetFwHomeworkStudentsForAi`, `GetFwScreenForAi`, `SaveFwMetadataForAi`), so the code shows which APIs the AI uses.

- The suffix is used everywhere: folder, query / command, handler, DTO (`GetFwXForAiDto`), repository method, controller action, Configuration `SERVICE` name and URL, and the service id constant in AiAssistant.
- The Gateway returns **404** for every path ending with `ForAi`. AiAssistant calls them inside the cluster with `IHttpClientsService.CallService` (service id) and the user's `CorrelationContext`. The owning service still checks the user's permission.
- The AI may call an existing `Fw` endpoint as it is (`GetFwCustomerForNames`). It must **never** call an endpoint without `Fw`: add a `…ForAi` endpoint in the owning service instead, with its own request and DTO. The new endpoint may run the same internal method as the screen / BPMN endpoint, so the rules stay in one place.
- AiAssistant enforces this: `BusinessGatewayClient` refuses an agent service whose name has no `Fw`.
- Standard response messages from AiAssistant to another service (Messaging `ReceiveAiResponse`) are not AI endpoints and keep their name.

## 5. Persistence

- **`AddDatabase<TDbContext, TInitialiser>(configuration)`** registers the main EF Core context from `Databases:Default` (see [Agents.Database.md](Agents.Database.md)).
- **`AddBiUMNativeDatabase(configuration, "<Name>", migrationAssemblies)`** registers an additional PostgreSQL database for native SQL (bulk COPY, partitions, versioned SQL migrations); call **`await services.InitialiseNativeDatabases()`** at startup. Raw SQL must go through `INativeDatabase` statements (see [Agents.NativeDatabase.md](Agents.NativeDatabase.md)).
- The context usually inherits **`BaseDbContext`** (encryption, interceptors, tenant/correlation awareness as configured).
- Repositories are **`Scoped`**, depend on **`IDbContext`** / a typed context interface, and implement interfaces declared in Application.

### Domain naming and translations

When adding or changing **entities**, **EF column mappings**, **DTOs**, and **translation tables**, follow **[Agents.DomainModelConventions.md](Agents.DomainModelConventions.md)** (`BaseEntity.Active` without a duplicate `IsActive`, boolean/`DateTime` naming, translation rows addressed by `Column`, Flow-style EF mapping). This applies to all BiApp services, not only BiUM library code.

Entity `Created` / `Updated` / `Deleted` events are produced by BiUM automatically (no event classes or overrides in services; opt out with `[EntityEvents]`): [Agents.DomainModelConventions.md §6](Agents.DomainModelConventions.md). Services contain no `*.g.cs` files; each type lives in a single `.cs` file.

## 6. Optional: Bolt

Services that sync metadata or use Bolt registers a second context via **`AddBolt<TBoltContext, TInitialiser>`** and expose **`IBoltDbContext`**. Startup may call **`SyncBolt()`** alongside database initialisation.

## 7. Optional: messaging and HTTP

- **RabbitMQ**: `RabbitMQOptions` and **`IRabbitMQClient`** for publishing events (see [Agents.MessageBroker.md](Agents.MessageBroker.md)). Not every service publishes; some only consume or use neither.
- **Inter-service HTTP**: `HttpClientsOptions` / **`IHttpClientsService`** (see [Agents.HttpClientService.md](Agents.HttpClientService.md)).
- **gRPC**: `BiGrpcOptions` where the service calls other domains via gRPC.

### 7.1 Background jobs

- Every hosted job (`BackgroundService` / `IHostedService`) of a microservice lives in **`{Service}.Infrastructure/BackgroundJobs/<JobName>/`** together with **all files used only by that job** (queue, writer, models, keys, signals …); namespace follows the folder (`BiApp.<Service>.Infrastructure.BackgroundJobs.<JobName>`). Do not add a new top-level Infrastructure folder per job, and do not put jobs in `Services/`.
- Class name suffix: **`HostedService`** (e.g. `GatewayServiceCatalogSnapshotHostedService`, `ResourcePublishHostedService`, `GenerationTimeoutHostedService`); older `Worker` / `BackgroundService` names are renamed when the job is moved.
- Register in `AddDomainInfrastructureServices` with `services.AddHostedService<…>()`. Code shared with other features (repositories, clients) stays in its normal folder.
- Simple fixed-interval jobs can instead implement BiUM `IBiUMBackgroundJob` (run by `BiUMBackgroundJobHost`, see [Agents.DynamicExporter.md](Agents.DynamicExporter.md)); jobs that need their own trigger, lease or lock keep their own `BackgroundService`.
- This rule is for microservices. BiUM's own feature jobs (Bolt equalize, dynamic export, mapping warmup, RabbitMQ listener …) stay in their feature folder in BiUM.
- Current layout: Configuration (`GatewayServiceCatalog`, `ResourcePublish`), Education.Assessment (`GenerationTimeout`), AiAssistant (`KnowledgeIndexer`, `LlmWarmup`, `QuestionGeneration`; their readers, TEI clients, LLM providers and SVG rasterizer stay in `Ai/` because other features use them through interfaces).

## 8. Configuration (`appsettings`)

Common sections (presence depends on service):

- **`BiAppOptions`** — domain name, port, environment flags.
- **`Databases`** — `Databases:Default` (`Type` + `ConnectionString`) is the main EF database; additional named entries (`Databases:<Name>`) are BiUM native databases registered with `AddBiUMNativeDatabase` (see [Agents.Database.md](Agents.Database.md), [Agents.NativeDatabase.md](Agents.NativeDatabase.md)). The old root `ConnectionStrings` / `DatabaseType` keys are no longer read.
- **`BoltOptions`** — when Bolt is enabled.
- **`RabbitMQOptions`**, **`RedisOptions`** (`RedisOptions:Default` for the primary `IRedisClient`; additional child keys require explicit `AddBiUMRedisClients` per key from the microservice host), **`HttpClientsOptions`**, **`BiGrpcOptions`**.

Secrets must not be committed; local overrides use `appsettings.Local.json` or environment variables per team practice.

## 9. Exceptions and special hosts

- **BiApp.Gateway** is an API gateway (e.g. Ocelot): same .NET/BiUM logging and hosting patterns may apply, but **layering is not the four-project Clean Architecture** described above. See that repo’s `AGENTS.md`.
- **BiApp.Net.Root** is not a runnable microservice; it holds solution-level tooling.

## 10. Agent workflow

1. Read **this file** for **where code belongs** and **how the host is wired**.
2. If you change **entities, migrations, DTOs, or localisation tables**, read **[Agents.DomainModelConventions.md](Agents.DomainModelConventions.md)** first.
3. Read **BiUM** `AGENTS.md` and the relevant **`Agents.*.md`** deep dives for the feature you touch.
4. Read the **target service’s** `AGENTS.md` for **business context** and domain vocabulary.

**Stable URLs (clone layout–agnostic):** [Agents.MsStructure.md](https://github.com/FOA-FunctiOnAir/BiUM/blob/master/Agents.MsStructure.md), [Agents.DomainModelConventions.md](https://github.com/FOA-FunctiOnAir/BiUM/blob/master/Agents.DomainModelConventions.md), [AGENTS.md](https://github.com/FOA-FunctiOnAir/BiUM/blob/master/AGENTS.md). Microservice repos should link here with these GitHub paths, not `../BiUM/...`, so links work for every developer machine.

When you change cross-cutting startup or persistence behavior in BiUM, update this file if the **documented contract** for microservices changes.