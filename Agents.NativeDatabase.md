# Agents.NativeDatabase.md — Native SQL ve ek veritabanları (BiUM)

EF Core’un uygun olmadığı işler (yüksek hacimli zaman serisi, binary COPY, partition yönetimi, partitioned tablo DDL’i) için BiUM **native database** katmanı sağlar. Mikroservisler ham `NpgsqlConnection` / `ExecuteSqlRaw` / `GetDbConnection` kullanmaz; SQL her zaman bu katmandaki **tipli statement** sınıflarıyla çalıştırılır.

**PostgreSQL** (`NpgsqlNativeDatabase`) ve **MSSQL** (`SqlServerNativeDatabase`) desteklenir; `Databases:<Name>:Type` hangisiyse o uygulama kaydedilir (başka `Type` → `NotSupportedException`). Statement SQL'i sağlayıcıya özgüdür: PostgreSQL için yazılmış statement'lar MSSQL'de çalışmaz, servis hangi sağlayıcıdaysa onun SQL'ini yazar.

## 1. Kayıt

```json
"Databases": {
  "Default":  { "Type": "PostgreSQL", "ConnectionString": "...Database=my_service;..." },
  "Readings": { "Type": "PostgreSQL", "ConnectionString": "...Database=my_service_readings;..." }
}
```

```csharp
services.AddBiUMNativeDatabase(configuration, "Readings", typeof(SomeInfrastructureType).Assembly);

await scope.ServiceProvider.InitialiseNativeDatabases();
```

- `AddBiUMNativeDatabase` (`BiUM.Specialized/Database/Native/NativeDatabaseServiceCollectionExtensions.cs`): `Databases:<Name>` okunur; keyed **`INativeDatabase`** (PostgreSQL'de ayrıca pooling’li keyed `NpgsqlDataSource`; MSSQL'de pooling’li `SqlConnection`), `NativeDatabaseRegistration(name, type, connectionString)`, migration listesi ve `native-database-<name>` health check’i (tag `ready`, `INativeDatabase` üzerinden `SELECT 1`) kaydedilir. Aynı isim ikinci kez eklenmez.
- Tüketim: `[FromKeyedServices("Readings")] INativeDatabase readingsDatabase`.
- **Başka servisin veritabanını salt okumak** için `AddBiUMReadOnlyNativeDatabase(configuration, name, maxPoolSize = 10)`: PostgreSQL'de bağlantıya `-c default_transaction_read_only=on` eklenir; MSSQL'de `ApplicationIntent=ReadOnly` verilir, her `QueryAsync`/`ExecuteAsync` bir transaction içinde çalışıp **geri alınır** ve `BulkMergeAsync` / partition metotları `InvalidOperationException` fırlatır (veritabanı kullanıcısının da salt okunur olması önerilir); `NativeDatabaseRegistration`, migration ve health check **kaydedilmez** (`InitialiseNativeDatabases` bu kaydı atlar, hedef DB'ye yazmaz). Örnek: AiAssistant'ın Configuration/Parameters/Assessment bilgi kaynakları.
- `InitialiseNativeDatabases()`: her kayıt için veritabanı yoksa oluşturur (PostgreSQL: `postgres` bakım DB’sine bağlanıp `CREATE DATABASE`, paralel pod’larda `DuplicateDatabase` yutulur; MSSQL: `master`'a bağlanıp `CREATE DATABASE`, hata 1801 yutulur), ardından migration’ları uygular.
- Npgsql (`AddNpgsql()`) ve SqlClient OpenTelemetry izlemesi native komutları da kapsar. 2 sn’yi aşan komutlar `Warning` loglanır.
- Native komutlar **istek transaction’ına (`RequestTransactionMiddleware`) dahil değildir**; her çağrı kendi bağlantısı/transaction’ı ile çalışır.

## 2. Migration’lar

```csharp
public sealed class M0001InitialSchema : NativeSchemaMigration
{
    public override string Database => "Readings";
    public override string Id => "0001_initial_schema";
    public override string Sql => """ CREATE TABLE ... PARTITION BY RANGE (...); """;
}
```

- `NativeSchemaMigration` (`BiUM.Core/Database/Native`) türevleri verilen assembly’lerden taranır; `Database` adı eşleşenler alınır.
- `Id` sırasıyla (ordinal) uygulanır; her migration kendi transaction’ında çalışır ve geçmiş tablosuna yazılır: PostgreSQL `public."__NATIVE_MIGRATION_HISTORY"` (`pg_advisory_lock`), MSSQL `[dbo].[__NATIVE_MIGRATION_HISTORY]` (`sp_getapplock`, Session). Eşzamanlı başlatmalar bu kilitle sıraya girer.
- MSSQL migration SQL'i tek komut olarak gönderilir: `GO` ayırıcısı kullanılmaz; tek batch olması gereken DDL (ör. `CREATE PARTITION FUNCTION` / `SCHEME`, `CREATE VIEW`) ayrı migration'a konur.
- Uygulanmış bir migration değiştirilmez; değişiklik için yeni `Id` eklenir.

## 3. Statement’lar

| Tip | Kullanım |
|-----|----------|
| `NativeSqlCommand` | `ExecuteAsync` — `Sql` + `GetParameters()` |
| `NativeSqlQuery<T>` | `QueryAsync` — ayrıca `Map(DbDataReader)` |
| `NativeBulkMerge<TRow>` | `BulkMergeAsync` — `Schema`, `Table`, `Columns` (`NativeBulkColumn<TRow>(name, NativeColumnType, getter)`), `ConflictColumns`, `ConflictAction` (`DoNothing` / `DoUpdate`) |

- Parametreler `NativeSqlParameter(name, value, NativeColumnType?)` ile verilir; SQL’de `@name`. SQL metni sabit tutulur, değerler string birleştirme ile eklenmez.
- `BulkMergeAsync`: tek transaction’da çalışır. PostgreSQL: `CREATE TEMP TABLE ... (LIKE target) ON COMMIT DROP` → binary `COPY` → `INSERT ... SELECT ... ON CONFLICT (...) DO NOTHING | DO UPDATE SET`. MSSQL: `SELECT TOP 0 <kolonlar> INTO #bulk_x FROM target` → `SqlBulkCopy` → `MERGE ... WITH (HOLDLOCK) ... WHEN MATCHED THEN UPDATE` (yalnız `DoUpdate`) `WHEN NOT MATCHED BY TARGET THEN INSERT`. Güncellenen kolonlar çakışma kolonları dışındakilerdir. Birleştirme komutu (`INSERT ... ON CONFLICT` / `MERGE`) her iki sağlayıcıda da komut zaman aşımı olmadan çalışır (`CommandTimeout = 0`); büyük batch'ler 30 sn'de kesilmez. Tekrarlanan teslimlerde (RabbitMQ redelivery) tek satırlık çakışma tüm batch’i düşürmez; aynı batch içinde aynı anahtar iki kez gönderilmemelidir (MSSQL `MERGE` bunu reddeder).
- `NativeColumnType`: Boolean, Int16, Int32, Int64, Double, Numeric, Text, Uuid, TimestampTz, Date ve dizi tipleri (Int16/Int32/Int64/Double/Uuid/Text array). `DateTime` değerleri UTC olmalıdır.
- MSSQL eşlemesi: TimestampTz → `datetime2` (UTC, `DateTimeOffset` UTC'ye çevrilir), Text → `nvarchar(max)`, Uuid → `uniqueidentifier`, Double → `float`, Numeric → `decimal`. Dizi tipleri JSON metni (`nvarchar(max)`) olarak gönderilir; SQL'de `OPENJSON(@ids)` ile açılır. Parametre adı `@` olmadan verilirse eklenir.

## 4. Partition yönetimi

```csharp
var set = new NativeRangePartitionSet("dbo", "READING", NativePartitionInterval.Day);
await db.EnsureRangePartitionsAsync(set, from, to, ct);
await db.DropRangePartitionsBeforeAsync(set, before, ct);
```

- PostgreSQL: partition adı `{ParentTable}_{yyyyMMdd|yyyyMM|yyyy}`; `CREATE TABLE IF NOT EXISTS ... PARTITION OF ... FOR VALUES FROM (...) TO (...)`, `pg_advisory_xact_lock` ile korunur. Drop, adı parse edilebilen ve tamamen `before` öncesinde kalan partition’ları siler (retention için `DELETE` yerine kullanılır).
- MSSQL: tablo, servisin native migration'ında **RANGE RIGHT** bir partition function + scheme üzerinde oluşturulur (ör. `CREATE PARTITION FUNCTION PF_READING (datetime2) AS RANGE RIGHT FOR VALUES ()` + `CREATE PARTITION SCHEME PS_READING AS PARTITION PF_READING ALL TO ([PRIMARY])`). Function/scheme adları tablodan okunur (`sys.indexes` → `sys.partition_schemes` → `sys.partition_functions`); RANGE LEFT veya partitionsız tablo `InvalidOperationException`. `EnsureRangePartitionsAsync` eksik sınırlar için `NEXT USED [PRIMARY]` + `SPLIT RANGE` yapar; `DropRangePartitionsBeforeAsync` süresi dolan partition'ları `TRUNCATE TABLE ... WITH (PARTITIONS (...))` ile boşaltıp `MERGE RANGE` ile sınırı kaldırır. İkisi de transaction içinde `sp_getapplock` (`{schema}.{table}`) ile korunur. İlk sınırdan önceki partition (sınırın solundaki veri) silinmez.
- PostgreSQL partitioned tabloda partition anahtarı PK’ya dahil olmalıdır; partition yoksa insert `23514` (check violation) ile düşer — çağıran taraf `EnsureRangePartitionsAsync` + tekrar deneme uygulamalıdır.

## 5. Örnek kullanım

- **sample2 (Test2)**: `Databases:Metrics`, `Test2.Infrastructure/Persistence/Native/SampleMetrics.cs` (migration, `SampleMetricMerge` DoUpdate, `SampleMetricRangeQuery`, `DeleteSampleMetricsCommand`, günlük partition seti) ve `TestNativeDatabaseController` (`EnsurePartitions`, `WriteMetrics`, `GetMetrics`, `DeleteMetrics`); istekler `sample2/http-examples.http`. Aynı dosyada platform event (`TestPlatformEventController`, `SamplePlatformEventHandler`) ve Redis kilit (`TestRedis/AcquireLock`, `ReleaseLock`) örnekleri de var.
- **Unit testler**: `tests/BiUM.Tests/Database/DatabaseConfigurationExtensionsTests`, `Database/Native/NativeDatabaseRegistrationTests` (kayıt, migration filtreleme, idempotency, tip/bağlantı doğrulaması), `Database/Native/NpgsqlNativeDatabaseSqlTests` (merge/COPY/partition SQL üretimi, partition adı parse, tip eşlemesi), `Database/Native/SqlServerNativeDatabaseSqlTests` (MERGE/staging/SPLIT/MERGE RANGE/TRUNCATE SQL üretimi, süresi dolan sınırlar, parametre ve tip eşlemesi). Gerçek MSSQL davranışı henüz bir sunucuda doğrulanmadı. PostgreSQL gerektiren davranış (COPY, migration çalıştırma) sample2 üzerinden doğrulanır.
- BiApp.Energy.Tracking: `Databases:Readings` (`energy_tracking_readings`), `ReadingRowMerge`, `LatestReadingsQuery`, günlük/aylık/yıllık partition setleri — ayrıntı: [BiApp.Energy.Tracking Agents.Readings.md](../BiApp.Energy.Tracking/Agents.Readings.md).

## 6. AI ajanları için

Native katmanın API’si, migration geçmiş tablosu veya desteklenen tipler değişirse bu dosya ve [AGENTS.md](AGENTS.md) güncellenmelidir.