# Agents.DistributedLock.md - Distributed lock (BiUM)

Pods of the same microservice share one database. Work that must run on exactly one pod at a time (startup migration/seed, Bolt equalize, Bolt bulk push) takes a distributed lock.

## 1. API (`BiUM.Core.Locking`)

- `IDistributedLock`
  - `TryAcquireAsync(name)`: returns a handle, or `null` immediately when another holder has the lock.
  - `AcquireAsync(name, timeout)`: retries with jittered exponential backoff (25 ms doubling up to 1 s, each wait 50–100 % of the step, never past the deadline) until `timeout`; `null` when still held.
- `IDistributedLockHandle` (`IAsyncDisposable`): `Key`, `LockLost` (cancelled when the lock can no longer be guaranteed). Disposing releases the lock.
- `DistributedLockExtensions.RunExclusiveAsync(name, timeout, action)`: runs `action` under the lock, throws `TimeoutException` when it cannot be acquired; with a `null` lock it just runs the action.
- `StartupLocks`: `startup-database`, `startup-seed`, `startup-bolt`, `Timeout` (10 min).
- Key: `bium:lock:{environment}:{domain}:{name}` (lower case). Environment is part of the key because a Redis server can be shared by environments.

## 2. Backend selection (`DistributedLockFactory`, registered by `ConfigureSpecializedServices`)

| Condition | Implementation |
|---|---|
| `IRedisClient` registered (`RedisOptions:Default:Enable = true`) | `RedisDistributedLock` (`BiUM.Infrastructure.Services.Locking`) |
| else `Databases:Default` is PostgreSQL or MSSQL | `DatabaseDistributedLock` (`BiUM.Specialized.Services.Locking`) |
| else (InMemory, tests) | `InProcessDistributedLock` |

- Redis enabled but unreachable: no fallback to the database lock (pods would hold different locks). `TryAcquireAsync` retries 3 times (2 s apart) and then throws; callers log and retry on the next run, startup fails and the pod restarts.

## 3. Redis

- Acquire: `AddIfNotExistsAsync(key, token, 30 s)` (`SET NX PX`), token = new GUID per acquisition.
- Renew every 10 s with `ReplaceIfEqualsAsync(key, token, token, 30 s)` (Lua, only while the token is ours). Renewal returning `false`, or no successful renewal for a full lease, cancels `LockLost`.
- Release: `RemoveIfEqualsAsync(key, token)` (never deletes another holder's lock).

## 4. Database

- A dedicated non-pooled connection to the maintenance database (`postgres` / `master`), so the lock works before the service database exists (first migration).
- PostgreSQL: `pg_try_advisory_lock(id)`, id = first 8 bytes of SHA-256 of `{database}:{key}`; released with `pg_advisory_unlock` and by closing the connection.
- MSSQL: `sp_getapplock` (`Exclusive`, `Session`, timeout 0) on resource `{database}:{key}` (SHA-256 hex when longer than 255); released with `sp_releaseapplock`.
- A `SELECT 1` every 10 s keeps the connection alive; a failure cancels `LockLost`. If the pod dies the server drops the session and the lock.

## 5. Usages

- `InitialiseDatabase()` (`startup-database`), `SyncDatabase()` (`startup-seed`), `SyncBolt()` (`startup-bolt`): `AcquireAsync` with 10 min timeout; the second pod waits, then finds migrations already applied.
- `BoltEqualizeHostedService` (`bolt-equalize`): `TryAcquireAsync`; a pod that does not get the lock logs and skips (another pod is applying the same database). `LockLost` cancels the equalize.
- `BoltBulkPushJobRunner` (`bolt-bulk-push`): see [Agents.Bolt.md](Agents.Bolt.md) §3.
