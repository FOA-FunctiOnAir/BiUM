# BiUM.Bolt

## 📖 Overview
**BiUM.Bolt** moves System definitions between environments through a shared Bolt database (dev writes, other environments read and equalize). It builds upon `BiUM.Specialized` and supports PostgreSQL and MSSQL. Details: `Agents.Bolt.md`.

## 🔑 Key Features
- **Bolt context**: separate `DbContext` with its own migrations (`.Bolt` suffix), retry policy and connection settings (`DatabaseConnectionStrings`).
- **Configuration**: `BoltOptions` section (`Enable`, `Branch`, `Server`, `ConnectionString`, `DatabaseName`, `ForceRead`).
- **Initialization**: Provides `BoltDbContextInitialiser` for automated migrations and seeding.
- **Interceptors**: Automatically registers auditing interceptors.

## 📦 Usage

Add the `AddBolt` extension in your startup:

```csharp
// Registers DbContext with PostgreSQL and related services
services.AddBolt<MyDbContext, MyDbContextInitialiser>(configuration);
```

### Configuration (`appsettings.json`)

```json
"BoltOptions": {
  "Enable": true,
  "Branch": "Development",
  "Server": "localhost",
  "ConnectionString": "Host=localhost;Username=postgres;Password=<password>",
  "DatabaseName": "bolt"
}
```
