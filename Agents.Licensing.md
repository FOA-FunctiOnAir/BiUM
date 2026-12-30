# Agents.Licensing.md — Platform licensing in BiUM

BiUM gives every microservice the licence checks of the platform licensing system (licence holder = customer id; corporate tenant id = the firm's customer id, individual tenant id = the person's customer id). The licence catalogue, orders and payments live in **BiApp.Subscription**; BiUM only reads entitlements and enforces capacity / quota limits.

## 1. Core types (`BiUM.Core.Licensing`)

| Type | Purpose |
|------|---------|
| `LicenseStatus` (`None`, `Active`, `ReadOnly`, `Suspended`, `Passive`) | Holder status. `None` = no subscription row → treated like Free with no packages (no limits). |
| `LicenseScope` (`Holder`, `HolderApplication`, `User`, `UserApplication`) | Quota counter scope. |
| `LicenseQuotaPeriod` (`Monthly = 0`, `Daily = 1`) | Quota counter period. |
| `CapacityExceededBehavior` (`Reject`, `MarkPending`) | What a capacity registration does when the limit is exceeded. |
| `LicenseHolderType` (`Corporate`, `Individual`) | |
| `HolderEntitlements` | `HolderId`, `HolderType`, `Status`, `StatusValidUntil` (UTC), `NextStatus`, `PackageIds`, `FlagFeatures`, `Limits` (`EntitlementLimit { FeatureCode, ApplicationId?, Quantity, Scope?, Period? }`, `Period` null = `Monthly`, already summed per feature/application; an application entry is the full limit for that application), `ApplicationPackages` (`EntitlementPackage { PackageId, ApplicationId }` — packages of application-scoped products, bought per application; default empty, old JSON without it still deserializes), `UserQuotas` (`LicenseUserQuota`, firm-defined per-user caps, §4a; only for corporate holders), `Enforced` (default `true`; `false` = observe mode, §2a). `HolderEntitlements.Empty(holderId)`. |
| `HolderEntitlementsExtensions` | `GetEffectiveStatus(utcNow)` (after `StatusValidUntil` the `NextStatus` — or the next step of Active → ReadOnly → Suspended → Passive — is effective), `FindLimitEntry` / `FindLimit(featureCode, applicationId)` (application entry, else general entry, else `null`), `GetLimit` (`FindLimit ?? 0`), `GetEffectiveQuotaScope(featureCode, applicationId, requestedScope)` (matched entry's `Scope` ?? requested), `HasPackage(packageId, applicationId)` (`PackageIds` contains it, or `ApplicationPackages` has the pair for that application — Gateway / Configuration / any package check must use this with the request application id instead of `PackageIds.Contains`), `HasFlagFeature`, `FindUserQuota(featureCode, applicationId, userId, roleType)` (§4a), `GetStatusDeniedMessageCode(status, writeOperation)`, `IsUnlimited(limit)` (`Quantity < 0` = unlimited). |
| `LicenseLimitEvaluator` | `Evaluate(featureCode, limit?, used, requested)` (`null` limit → `license_feature_required`, over limit → `license_limit_exceeded`), `EvaluateAmount(featureCode, limit?, decimal used, decimal requested)` (sum capacity, §3a: denied only when `requested > 0` and `used + requested > limit`), `ToReportedAmount(decimal)` (ceiling to `long`, used for `Used` / `Requested` of sum features), `EvaluateStatus(featureCode, status, writeOperation)`. |
| `LicensePackageContent` / `LicensePackageResource` | Package → screens (`ResourceId`) and optional actions (`ActionId` null = whole screen). |
| `LicenseCheckResult` | `Allowed`, `FeatureCode`, `Limit`, `Used`, `MessageCode`, `Observed`; `Allow(...)` / `Deny(...)` / `Observe(denied)` (allowed copy of a denial with `Observed = true`, §2a). |
| `ILicenseService` | `GetEntitlementsAsync`, `GetPackageContentsAsync`, `CheckCapacityAsync(featureCode, requested, holderId?)` (count), `CheckCapacityAsync(holderId, featureCode, decimal additional)` (sum, §3a), `CheckQuotaAsync`, `ConsumeQuotaAsync`, `ReportExceededAsync(holderId, applicationId, result, requested, enforced)`, `HasFeatureAsync`, `InvalidateAsync`. |
| `LicenseException(LicenseCheckResult)` | Thrown by the capacity check; mapped to HTTP 402 (§5). |
| `[LicenseQuota(featureCode, scope)] { Amount = 1 }` | Endpoint quota (§4). |
| `ILicensePendingEntity { bool LicensePending }` | Required for `MarkPending`. |
| `LicenseUsageDto { FeatureCode, Used, UsedAmount? }` | `GET /api/base/License/GetUsage`. `UsedAmount` = exact decimal total, only for sum features (§3a); `Used` = its ceiling. |
| `LicenseMessageCodes` | `license_limit_exceeded`, `license_feature_required`, `license_read_only`, `license_suspended`, `license_passive`, `license_usage_access_denied`, `license_user_quota_exceeded` (§4a). Translations are seeded by BiUM in every ms (`LicenseTranslationSeedData`, an `IBiUMTranslationSeedSource`). |
| `LicenseCacheKeys` | Redis keys, TTLs and quota key/expiry (§2, §4). |
| `LicenseCheckSuppressionScope` | `using (LicenseCheckSuppressionScope.Begin())` skips capacity checks (admin tools, backfills). Capacity checks are also skipped while `EntityEventSuppressionScope` is active (seed, Bolt equalize). |

Feature codes are not BiUM constants; each ms keeps its own `LicenseCodes` class. Exception: `LicenseFeatureCodes.ApplicationUser` (`APPDEV_APP_USER`, monthly active users per application, counted by Authentication and read by Subscription).

Holder resolution: `CorrelationContext.TenantId`. `Guid.Empty` and the System tenant (`Ids.Customer.System.Id`) are exempt from capacity and quota checks (`LicenseService.IsExemptHolder`).

## 2. Entitlement source and caches

- Redis `biapp:subscription:holder-entitlements:{holderId}` (JSON `HolderEntitlements`, TTL 12 h) → miss: Subscription `GET GetFwHolderEntitlements?holderId=` through `IHttpClientsService.CallService` with `Ids.Service.SubscriptionGetFwHolderEntitlements` → written to Redis.
- Redis `biapp:subscription:package-contents` (JSON list, TTL 12 h) → miss: `Ids.Service.SubscriptionGetFwPackageContents`.
- `LicenseEntitlementStore` (singleton): pod memory copy 60 s (`IMemoryCache`), single-flight per key (concurrent callers share one load), Redis and HTTP failures are logged and return `null`. A `null` result (no data or failure) is remembered for 60 s (`MissingTtl`, memory key `bium:license-missing:*`) so a missing holder does not cause an HTTP call per request; `InvalidateHolderAsync` / `InvalidateCatalogAsync` clear it too. The HTTP call runs in its own DI scope through `ILicenseEntitlementSource` (`HttpLicenseEntitlementSource`; tests replace it).
- Status is evaluated at read time with `GetEffectiveStatus(IDateTimeService.Now)`, so time-based transitions do not depend on TTLs.
- **Last known licence:** every successful Subscription read is also written to Redis `bium:license-last:{key}` (TTL 30 days, `LicenseCacheKeys.LastKnown` / `LastKnownTtl`) and to a pod memory copy (same TTL). The `bium:` prefix keeps it out of Subscription's own invalidation and the Bolt `biapp:subscription:*` cleanup; `InvalidateHolderAsync` does not remove it (the next successful read overwrites it). When the Subscription read fails (`null` or exception) the last known copy is returned with `HolderEntitlements.Stale = true` (memory 60 s, then the source is tried again) and every check (capacity, sum capacity, quota, status, flags) uses it normally. A licence cancelled just before an outage can therefore stay usable until Subscription answers again.
- When entitlements cannot be read and no last known copy exists, capacity and quota checks **fail open** (allowed + warning log). `ILicenseService.GetEntitlementsAsync` then returns `HolderEntitlements.CreateUnavailable(holderId)`: `Unavailable = true`, `Enforced = false`, `Status = None`, not cached. Consumers that read entitlements directly must treat `Unavailable` as "unknown", not "no licence" (allow, like BiUM), e.g. Energy "no meter for an unlicensed customer"; Configuration menu filtering already returns unrestricted because `Enforced` is false.
- Without Redis (`RedisOptions:Default:Enable` false) entitlements come from HTTP + memory only, and quotas cannot be counted (allowed + warning).

## 2a. Observe mode and exceedance reports

- Subscription fills `HolderEntitlements.Enforced` from its environment-local `LICENSE_SETTING.ENFORCE_LIMITS` (`[BoltLocal]`; prod `false` until enforcement starts, dev `true`).
- `Enforced == false`: nothing is blocked. `LicenseService` returns `LicenseCheckResult.Observe(denied)` for capacity, quota (check and consume) and status denials, `HasFeatureAsync` returns `true` for a missing feature (when the holder has a subscription), and `LicenseCapacityEnforcer` neither throws nor marks rows pending. Gateway (`GatewayAuthorizationDecision.Observed`) and the Configuration menu licence filter follow the same flag.
- Every denial (enforced or observed) is reported by `LicenseExceededReporter` (scoped): warning log + `LicenseLimitExceededEvent` (exchange `subscription`, not broadcast) published fire-and-forget, throttled to one event per holder / feature / application / hour with Redis `AddIfNotExistsAsync(LicenseCacheKeys.ExceededReport(...))` (`bium:license-exceeded:{holder}:{feature}:{app|-}:{yyyyMMddHH}`, 2 h). Without Redis every denial is published. `ILicenseService.ReportExceededAsync` exposes the same path for ms-specific checks (Authentication app users).
- Subscription consumes the event into `LICENSE_EXCEEDED` (one row per holder / feature / application / month, `MaxUsed`, `ReportCount`) for the holders list "Exceeded" column and the holder detail.

## 3. Capacity (`AddLicenseCapacity<TEntity>`)

```csharp
services.AddLicenseCapacity<TenantCustomer>(LicenseCodes.UserCount, c => c.Active && c.Type == Personnel);
services.AddLicenseCapacity<Meter>(LicenseCodes.EnergyMeter, m => m.Active, m => m.CustomerId, CapacityExceededBehavior.MarkPending);
```

- Namespace `Microsoft.Extensions.DependencyInjection` (`LicenseServiceCollectionExtensions`). `holder` defaults to `TenantId` (entity must be a `TenantBaseEntity`, else `ArgumentException`); for an added row with an empty `TenantId` the request tenant is used. `MarkPending` requires `TEntity : ILicensePendingEntity` (else `ArgumentException`).
- Several registrations may share a feature code; their counts are summed.
- Enforcement: `EntitySaveChangesInterceptor.SavingChanges(Async)` calls `LicenseCapacityEnforcer` **before** audit stamping and entity events, only for `BaseDbContext` contexts that map the entity. A row is *counted* when it is not deleted, the filter is true and it is not `LicensePending`. Rows that become counted in this save (added, filter turned true, pending cleared, holder changed) are *arriving*; rows that stop being counted (deleted, deactivated, moved) are *leaving*.
- Per holder and feature: entitlements → status gate (ReadOnly / Suspended / Passive → `LicenseException` with that code) → no arriving rows or unlimited limit (`Quantity < 0`) → done without lock or count → `IDistributedLock` `license-capacity:{holderId}:{featureCode}` (30 s acquire timeout, jittered backoff from 25 ms up to 1 s, see [Agents.DistributedLock.md](Agents.DistributedLock.md)) → `used = DB count (filter, holder, not pending) − leaving` → `LicenseLimitEvaluator.Evaluate(limit, used, arriving)`.
- Over the limit: `Reject` → `LicenseException` (`license_limit_exceeded`, or `license_feature_required` when the holder has no limit entry); `MarkPending` → the first `limit − used` arriving rows are saved normally, the rest with `LicensePending = true` (not counted). A pending row becomes active when the ms clears `LicensePending` and the limit allows it (otherwise it stays pending).
- The lock handles are kept by the scoped `LicenseCapacityLockScope` until the DI scope ends (after `RequestTransactionMiddleware` / `TransactionalUnitOfWorkRunner` commit), so concurrent requests count committed rows. Long-lived scopes keep the lock longer.
- Limit lookup uses the request `ApplicationId` (application entry first, then general).
- `ILicenseService.CheckCapacityAsync(featureCode, requested, holderId)` runs the same evaluation without saving (DB count through `IDbContext`).
- A feature code is either a count (`AddLicenseCapacity`) or a sum (`AddLicenseCapacitySum`, §3a); registering both kinds for one code throws `ArgumentException`.

## 3a. Sum capacity (`AddLicenseCapacitySum<TEntity>`)

The limit is a total of a decimal value (e.g. kW) instead of a row count.

```csharp
services.AddLicenseCapacitySum<Meter>(
    LicenseCodes.EnergyPower,
    m => m.Active,
    m => m.MeterType == MeterTypes.Grid ? m.ContractPower ?? 0 : m.MeterType == MeterTypes.Solar ? m.InstalledPower ?? 0 : 0,
    m => m.Site!.CustomerId,
    CapacityExceededBehavior.MarkPending);
services.AddLicenseCapacitySum<MeterStorage>(
    LicenseCodes.EnergyPower,
    s => s.Active,
    s => Math.Max(s.MaxChargePower, s.MaxDischargePower),
    s => s.Meter!.Site!.CustomerId,
    CapacityExceededBehavior.MarkPending);
```

- Signature: `AddLicenseCapacitySum<TEntity>(string featureCode, Expression<Func<TEntity, bool>> filter, Expression<Func<TEntity, decimal>> value, Expression<Func<TEntity, Guid>>? holder = null, CapacityExceededBehavior onExceeded = Reject)`; registration class `LicenseCapacitySumRegistration<TEntity>`. `holder` / `MarkPending` rules are the same as §3 (default `TenantId`, `ILicensePendingEntity` required). Several registrations with the same feature code (different entities) are summed per holder.
- `holder` must be a property path from the entity (`e => e.CustomerId`, `e => e.Site.CustomerId`, `e => e.Meter.Site.CustomerId`; `Convert` and `Nullable.Value` are allowed), otherwise `ArgumentException`. `filter` and `value` must use the entity's own columns only (they are compiled and also run on `OriginalValues.ToObject()`, which has no navigations); all three are translated by EF for the DB total.
- A row contributes `max(0, value)` when it is not deleted, the filter is true and it is not `LicensePending`. Per tracked change: current contribution (holder, value) vs original contribution (holder of the original state, original value). A holder is checked only when some change *increases* its total (added row, value increase, filter turned true, pending cleared, moved to it); then status gate (any increase) and, when the net change for the holder is positive and the limit is not unlimited, lock `license-capacity:{holderId}:{featureCode}` → `used = DB total (all registrations of the feature) − original contributions of the changed rows + current contributions of the non-increasing changes` → `EvaluateAmount(limit, used, sum of the increasing rows' values)`; exceeded = `used + increase > limit`. Decreases are never blocked, even when the holder is already over the limit.
- Over the limit (enforced): `Reject` → `LicenseException`; `MarkPending` → increasing rows are taken in change-tracker order and kept while they fit (first fit), the others get `LicensePending = true` (a pending row is not counted at all, also when its change was a value increase). Observe mode (`Enforced = false`) only reports; System / empty holders are exempt; entitlement unavailable → fail open; suppression scopes as §1.
- Holder resolution with navigations: the first member must be a reference navigation on the dependent side (FK on `TEntity`). Current holder: the loaded navigation chain is used (EF fix-up also links tracked principals, so a new site + new meter in one save works); when a navigation is not loaded the holder is read from the DB through the FK (`Set<Principal>().Where(key == fk).Select(rest of the path)`, single-column keys only, cached per save). Original holder: same, but when the FK changed it is read from the DB by the original FK value. An unresolved holder (FK points to nothing, composite key, principal-side navigation not loaded) is logged as a warning and that row is not enforced.
- Limitation: only rows of the registered entities are tracked. When the holder changes through a principal (e.g. a site moves to another customer, the meters themselves do not change) nothing is checked on save, and a modified row whose FK did not change keeps the holder of its loaded / DB principal for both states. Such flows must call `ILicenseService.CheckCapacityAsync(newHolderId, featureCode, movedTotal)` before saving.
- `ILicenseService.CheckCapacityAsync(Guid holderId, string featureCode, decimal additional, CancellationToken)`: exempt holder / missing entitlements → allowed; status gate; `additional <= 0` or unlimited → allowed (no DB read); else `EvaluateAmount(limit, DB total of the feature for the holder, additional)` (a count feature uses its row count). The limit is looked up with the request `ApplicationId`. A denial is reported and, in observe mode, returned as `LicenseCheckResult.Observe(denied)` (`Allowed = true`, `Observed = true`), like the other checks. `Used` / `Limit` in the result are `long` (`Used` = ceiling of the decimal total).
- `LicenseService.SumUsageAsync(featureCode, holderId)` returns the decimal DB total (count for count features).

## 4. Quota (`[LicenseQuota]`, `ConsumeQuotaAsync`)

- Key `biapp:subscription:quota:{featureCode}:{holderId}:{applicationId|-}:{userId|-}:{period}` (`LicenseCacheKeys.Quota(featureCode, scope, holder, app, user, utcNow, period)`; the application part is filled for `HolderApplication` / `UserApplication`, the user part for `User` / `UserApplication`). Period part = `yyyyMM` (`Monthly`) or `yyyyMMdd` (`Daily`, rolls over at UTC midnight), taken from the matched limit entry's `Period` (null = `Monthly`); the overloads without `period` are monthly. Counter via `IRedisClient.IncrementAsync(key, amount, expiry)` (new `INCRBY` overload), expiry (`LicenseCacheKeys.QuotaExpiry(utcNow, period)`) = end of period + 35 days (monthly) / + 2 days (daily). Check and consume use the same key.
- Limit = `FindLimitEntry(featureCode, request ApplicationId)` (application entry when present, else general).
- Effective scope = the matched entry's `Scope` (written by Subscription from `LicenseAddon.QuotaScope`) ?? the `[LicenseQuota]` / call scope; the counter key is built from the effective scope. E.g. entry `Scope = Holder` → one firm-wide counter even if the endpoint says `UserApplication`; entry `Scope = User` → per-user counters.
- `CheckQuotaAsync`: status gate (ReadOnly also rejects, Suspended / Passive reject) + `counter + amount <= limit`. `ConsumeQuotaAsync`: status gate, then increments and returns `Used` = new counter value (`Allowed` false when the new value exceeds the limit).
- `LicenseQuotaActionFilter` (global MVC filter): for actions / controllers with `[LicenseQuota]` it checks every attribute before the action (not allowed → HTTP 402 result, action does not run) and consumes after the action only when the result is an `ObjectResult` carrying a successful `ApiResponse` with status < 400. Variable amounts (tokens) call `ConsumeQuotaAsync` directly.
- Counters are state, not cache: Subscription must add `services.AddBoltCacheKeep("biapp:subscription:quota:*")` and `services.AddBoltCacheKeep(LicenseCacheKeys.UserQuotaPrefix + "*")` for the §4a user counters if Bolt cache cleanup runs there.

## 4a. Firm-defined user quotas (`LicenseUserQuota`)

A corporate holder can cap how much of its own quota pool a user may use in one application (Subscription table `LICENSE_USER_QUOTA`, screens "Kullanıcı Kotaları"). The pool stays the holder's (`context.TenantId`); the rules only add a second limit inside it.

- `LicenseUserQuota { FeatureCode, ApplicationId, TargetType (User | RoleType), TargetId, Limit, Shared }` in `HolderEntitlements.UserQuotas`. `TargetId` = user id or the ROLE.TYPE parameter value (`UserContext.RoleType`). `Shared` only for `RoleType`: `true` = one pool for everyone with that role type, `false` = the limit applies to each of them.
- Match (`FindUserQuota`): rules of the request application and feature; the user's own rule wins, else the rule of the user's role type, else none (the user uses the firm pool without a personal cap). Monthly, no carry-over; raising a rule's limit takes effect immediately because counters are not reset.
- Counters (monthly, same expiry as quotas): `biapp:subscription:quota-user:{featureCode}:{holderId}:{applicationId}:u:{userId}:{yyyyMM}` and `…:r:{roleType}:{yyyyMM}` (`LicenseCacheKeys.UserQuotaUser` / `UserQuotaRoleType`, report scan pattern `UserQuotaHolderPattern`). `ConsumeQuotaAsync` increments both for every corporate holder with a user and application (whether or not a rule exists, so the usage report also lists users without a rule); individual holders are not counted.
- `CheckQuotaAsync`: pool check first (pool denial wins); then the rule's counter (`Shared` role rule → role-type counter, otherwise the user counter). Denial = `license_user_quota_exceeded`. When both allow, the result with less remaining room is returned (so `Limit - Used` budgets such as BiBilen `GetRunBudgetAsync` respect the user cap). `ConsumeQuotaAsync` returns the user-quota denial when the new user / role-type total exceeds the rule.
- Rules are the firm's own policy: they are applied even when `Enforced` is `false` (observe mode) and are not reported as exceedances.

## 5. HTTP 402 mapping

- `LicenseException.ToStatusCode()` = 402. The body is `ApiResponse<LicenseCheckResult>` (`LicenseApiResponse.Create`): one error message with `Code` = `MessageCode` (text translated when `ITranslationService` is available, otherwise the code) and `Value = { allowed: false, featureCode, limit, used, messageCode }` for the upgrade dialog.
- `LicenseExceptionFilter` (global MVC exception filter) handles exceptions from actions / MediatR handlers / `SaveChanges`, translates the message and sets `ApiResponseTransactionRollbackFilter.RollbackRequestedKey` so the request transaction rolls back. The `UseInfrastructure` exception handler maps a `LicenseException` that escapes MVC the same way (untranslated message).

## 6. Usage endpoint

`GET /api/base/License/GetUsage?holderId=` (`LicenseController`, `[ServiceCatalog(false)]`) → `ApiResponse<List<LicenseUsageDto>>`, one entry per registered feature code (count = not pending, filter true, holder; sum features (§3a): `UsedAmount` = decimal total, `Used` = its ceiling). `holderId` defaults to the request tenant. Allowed when the request tenant is System, the request has an application client (`CorrelationContext.ClientId`) or the tenant is the holder itself; otherwise `license_usage_access_denied`. Subscription calls it per ms through the target-microservice overloads of `IHttpClientsService` (`Get<List<LicenseUsageDto>>("/api/base/License/GetUsage", targetMicroserviceId, …)`).

## 7. Events and cache invalidation

Events live in `BiUM.Core.MessageBroker.Events` (MemoryPack, `BaseEvent`) and use `[Event(Exchange = "<publisher>", Broadcast = true)]` (see [Agents.MessageBroker.md](Agents.MessageBroker.md) §3.4): published to fanout `{exchange}.{event_snake}`, every consuming ms gets its own queue `{subscriberDomain}.{exchange}.{event_snake}` — including the publisher itself.

| Event | Exchange | Fields |
|-------|----------|--------|
| `LicenseChangedEvent` | subscription | `HolderId` |
| `LicenseStatusChangedEvent` | subscription | `HolderId`, `Status`, `StatusValidUntil`, `NextStatus` |
| `LicenseCatalogChangedEvent` | subscription | — |
| `LicenseLimitExceededEvent` (not broadcast, consumed by Subscription) | subscription | `HolderId`, `FeatureCode`, `ApplicationId?`, `Limit`, `Used`, `Requested`, `MessageCode?`, `Enforced`, `OccurredAt` |
| `InvoiceRequestedEvent` (+ `InvoiceRequestedLine`) | subscription | `OrderId`, `HolderId`, `HolderType`, `ExchangeRate`, `SubtotalTry`, `VatTotalTry`, `TotalTry`, `PaidAt`, `Lines { Description, Quantity, UnitPriceTry, VatRate, TotalTry }` |
| `UserSessionStartedEvent` | authentication | `UserId`, `TenantId`, `ApplicationId` |
| `ResourceServiceMapChangedEvent` | configuration | `ResourceId` |
| `AuthorizationCacheChangedEvent` | configuration | `AccessPointId?`, `UserId?`, `ApplicationClientId?` |

`LicenseCacheEventHandler` (BiUM.Specialized, registered automatically in every ms with RabbitMQ) removes the Redis key and the pod memory copy on `LicenseChangedEvent` / `LicenseStatusChangedEvent` (holder) and `LicenseCatalogChangedEvent` (package contents). One pod per ms receives each message; other pods' memory copies expire within 60 s. A ms may add its own `IEventHandler<>` for the same events: all handlers registered for an event run for each message.

## 8. Registration

- `ConfigureSpecializedServices` calls `services.AddBiUMLicensing()` (store, `ILicenseService`, usage service, capacity enforcer + lock scope, translation seed) and adds `LicenseQuotaActionFilter` + `LicenseExceptionFilter` to MVC. No ms code is needed; only `AddLicenseCapacity<TEntity>(…)` and `[LicenseQuota]` are opt-in.
- `Ids.Service.Subscription*` / `Ids.Service.Configuration*` hold the fixed SERVICE ids of the licensing endpoints.

## 9. Files

- Core: `src/BiUM.Core/Licensing/*`, `src/BiUM.Core/MessageBroker/Events/{License*,LicenseLimitExceeded,UserSessionStarted,ResourceServiceMapChanged,AuthorizationCacheChanged,InvoiceRequested*}Event.cs`, `EventAttribute.Broadcast`, `IRedisClient.IncrementAsync(key, amount, …)`.
- Infrastructure: `Common/Licensing/LicenseApiResponse.cs`, `Extensions/ExceptionExtensions.cs` (402), `ApplicationExtensions.App.cs` (handler branch), `RedisClient` / `RedisScripts.IncrementByWithExpiryScript`, `RabbitMQClient` (broadcast publish / consume, all-handler dispatch).
- Specialized: `Services/Licensing/*`, `Common/API/License{Controller,QuotaActionFilter,ExceptionFilter,ApiResults}.cs`, `Interceptors/EntitySaveChangesInterceptor.cs` (capacity hook).
- Tests: `tests/BiUM.Tests/Licensing/*`.
