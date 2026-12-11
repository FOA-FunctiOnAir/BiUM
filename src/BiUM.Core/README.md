# BiUM.Core

## 📖 Overview
**BiUM.Core** is the foundational library for the BiUM solution, containing common utilities, interfaces, and shared services used across the application to ensure consistency and modularity.

## 🔑 Key Components

- **Common**:
  - `Configs`: Options pattern classes (`BiAppOptions`, `BoltOptions`, `DatabaseOptions`, `RabbitMqOptions`, `RedisOptions`, `HttpClientsOptions`, `DynamicExporterOptions`).
  - `Utils`: Helper methods (`DateTime`, `String` extensions).
- **Caching**: `IRedisClient` and cache key conventions.
- **Database**: `ITransactionalUnitOfWorkRunner`; `Database/Native` (`INativeDatabase`, native statements and migrations).
- **MessageBroker**: `IRabbitMQClient`, `IEventHandler<T>`, `IBatchEventHandler<T>`, `EventAttribute`, entity lifecycle events.
- **Locking**: `IDistributedLock`, `StartupLocks`.
- **Mapping**: `IObjectMapper`, `IMapFrom<T>`, neutral `Profile`.
- **HttpClients**: `IHttpClientsService` (inter-service calls by service id).

## 📦 Usage

Add the project reference or install the NuGet package:

```bash
dotnet add package BiUM.Core
```

### Service Registration
Register core services in your startup configuration:

```csharp
builder.ConfigureCoreServices();
```
