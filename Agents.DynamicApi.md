# Agents.DynamicApi.md — Domain Dynamic API (BiUM)

Bu belge **DomainDynamicApi** (tanım/metadata) ile **runtime DynamicApi** (Roslyn ile derlenen handler) ayrımını tanımlar. CRUD örüntüsü [Agents.Crud.md](Agents.Crud.md) ile paraleldir.

## 1. İki düzlem

| Düzlem | Amaç | Ana API yüzeyi |
|--------|------|----------------|
| **Tanım** | `DomainDynamicApi` oluşturma, parametreler, çeviri, yayın, yayından kaldırma, sürüm geri alma, doğrulama, anlık test, editör metadata | `DomainDynamicApiController` → `SaveDomainDynamicApi` (`ApiResponse<Guid>`: kaydın id'si), `DeleteDomainDynamicApi`, `GetDomainDynamicApi*`, `PublishDomainDynamicApi`, `UnpublishDomainDynamicApi`, `RepublishDomainDynamicApiVersion`, `GetDomainDynamicApiVersions`, `GetDomainDynamicApiVersion`, `ValidateDomainDynamicApi`, `TestDomainDynamicApi`, `GetDynamicApiEditorMetadata` (bkz. §3.1) |
| **Çalışma zamanı** | Yayınlanmış `code` ile HTTP handler çalıştırma | `DynamicApiController` → `Get`, `Post`, `Put`, `Patch`, `Delete` (`IDynamicApiService.ExecuteAsync`) |

Route: `[BiUMBaseRoute]` → `/api/base/[controller]/[action]`. Runtime action adları **Async soneksiz** (`/api/base/DynamicApi/Get/{code}`).

## 2. Varlıklar (`BiUM.Infrastructure/Common/Models`)

- **`DomainDynamicApi`** (`__DYNAMIC_API`): `ApplicationId`, `MicroserviceId`, `Code`, `Description` (`DESCRIPTION`, tek dilli düz metin), `HttpType`, `ExecutionType`, `RuntimePlatformType`, `SourceCode`, `Compensatible`, `CompileStatusType`, `CompileError`, `PublishedVersion` (`PUBLISHED_VERSION`, nullable: yayındaki sürüm numarası; null = yayında değil), `DynamicApiVersions` navigasyonu
- **`DomainDynamicApiParameter`**: yön, property, `FieldId`
- **`DomainDynamicApiVersion`**: yayın anı snapshot; `CompiledAssembly`, `AssemblyHash`, `EntryPointTypeName`, `Compensatible` (`COMPENSATIBLE`, o sürüm derlenirken hesaplanan bayrak; geri almada tanıma kopyalanır)
- **`DomainDynamicApiVersionParameter`**: versiyon parametreleri
- **`DomainDynamicApiTable`** (`__DYNAMIC_API_TABLE`): handler kaynak kodundaki `ctx.Entity(schema, table)` referanslarının kaydı; CRUD FK yok, `(DynamicApiId, Schema, TableName)` benzersiz; `(Schema, TableName)` indeksli

`BaseDbContext` / `IDbContext`: tüm `DomainDynamicApi*` DbSet'leri etkin. `Code` **tek başına** benzersizdir (silinmemiş satırlar için filtreli unique index: PostgreSQL `NOT "DELETED"`, SQL Server `[DELETED] = 0`, SQLite `"DELETED" = 0`); runtime yalnız `Code` ile çözdüğü için iki firmanın aynı kodu kullanması engellenir. Save aynı kodu başka tanım kullanıyorsa `dynamic_api_code_already_exists` döner (BiUM çeviri seed'inde). `__DYNAMIC_API_VERSION`: `(CODE, VERSION DESC)` ve `(DYNAMIC_API_ID, VERSION)` indeksleri (tablo bölünmez; runtime hafif projeksiyon okur).

**Insert audit alanları:** `CorrelationId`, `TenantId` (boş ise), `CreatedBy`, `Created` / `CreatedTime` — `EntitySaveChangesInterceptor` tarafından `SaveChanges` öncesinde doldurulur; servis kodunda set etmeyin (domain alanları: `ApplicationId`, `Code`, … hariç).

**Migration:** Her mikroservis kendi migration'ını üretmelidir (`__DYNAMIC_API_TABLE` tablosu; `__DYNAMIC_API` eski `(TENANT_ID, CODE)` unique → filtreli `CODE` unique; `__DYNAMIC_API_VERSION` iki indeks; `__DYNAMIC_API.DESCRIPTION`, `__DYNAMIC_API.PUBLISHED_VERSION`, `__DYNAMIC_API_VERSION.COMPENSATIBLE` kolonları — mevcut yayınlanmış API'ler için `PUBLISHED_VERSION` en büyük sürüm numarasıyla doldurulmalıdır, aksi halde runtime `dynamic_api_not_published` döner).

## 3. Tanım düzlemi — kiracı kuralları

CRUD ile aynı System / tenant filtresi (`Ids.Customer.System.Id`). Hata kodları: `dynamic_api_definition_access_denied`, `dynamic_api_definition_not_found`, `dynamic_api_compile_failed`, `dynamic_api_code_already_exists`.

**TenantId:** Gövdedeki `TenantId` yalnız System tenant (veya header tenant'ı olmayan iç çağrı) bağlamında dikkate alınır; diğer firmalarda tanımın tenant'ı her zaman header (`CorrelationContext.TenantId`) olur.

**Derleme hatası kalıcılığı:** Publish'te tablo doğrulaması ya da derleme başarısız olursa `CompileStatusType = Failed` + `CompileError` **ayrı scope / unit of work** (`ITransactionalUnitOfWorkRunner`, yoksa doğrudan) ile yazılır; istek rollback olsa da hata kaydı kalır.

**Publish:** `DynamicApiCompiler` (Roslyn) kullanıcı `SourceCode` gövdesini `IDynamicApiHandler.ExecuteAsync` içine sarar. Publish öncesi **`DynamicApiHandlerSourceNormalizer`**: `new ApiResponse { … }` → `new ApiResponse<object> { … }`; `new PaginatedApiResponse(` → `new PaginatedApiResponse<object>(`; `ctx.Entity(...)` yoksa servisin gerçek `DbContext` tipine cast (`var __db = (FullTypeName)ctx.Db`) ve kaynakta `ctx.Db` → `__db` (kullanıcı cast yazmaz). Kaynakta `ctx.Entity("schema","TABLE")` varsa: referanslar parse edilir → … fiziksel tablo kolonları introspect edilir → EF entity + izole `DynamicTableDbContext` kodu üretilir → `ctx.Entity(...)` çağrıları `__dynamicTables.Set<T>()` ile değiştirilir → derlenir → `DomainDynamicApiVersion` binary assembly → `SaveDynamicApiServicesAsync` (`Ids.Service.SaveDynamicApiServices`) → BiApp.Configuration katalog.

**Yapı ön doğrulaması:** Derlemeden önce `DynamicApiSourcePreValidator` kullanıcı gövdesini tek başına bir blok (`{ … }`, tam metin tüketimi) olarak parse eder; gövdeden taşan üye/sınıf enjeksiyonu, kapanmamış yorum/string, önişlemci direktifleri, attribute, `extern` yerel fonksiyon, tip/delegate/using/extern alias bildirimleri, `__arglist`/`__makeref`/`__reftype`/`__refvalue` ve `__` önekli tanımlayıcılar (`__db` / `__dynamicTables` normalizer'ın ürettiği yerler hariç) `dynamic_api_source_structure` ile reddedilir. Derleyici ayrıca sarmalayıcı sınıfın yalnız tek `ExecuteAsync` üyesi taşıdığını doğrular.

**Diagnostic'ler:** Derleme, guard ve yapı hataları `DynamicApiDiagnostic` (`Severity`, `Code`, `Message`, `StartLine`/`StartColumn`/`EndLine`/`EndColumn`, kullanıcı kaynağına göre 1 tabanlı) listesi olarak döner (`DynamicApiCompileResult.Diagnostics`); `CompileError` metni bunların `(satır,kolon): seviye kod: mesaj` biçimidir. Editör işaretleri Validate / Test yanıtındaki bu listeden gelir.

**Yığın taşması koruması:** `DynamicApiCancellationRewriter` her yerel fonksiyon ve lambda girişine `RuntimeHelpers.EnsureSufficientExecutionStack()` ekler (sonsuz özyineleme süreç çökmesi yerine `InsufficientExecutionStackException` olur); ifade gövdeli delegate lambdalar SemanticModel ile bloğa çevrilir, `Expression<>` lambdaları (ve içlerindeki lambdalar) dokunulmadan kalır.

**Güvenlik (publish):** `DynamicApiSourceGuard` Roslyn semantic model ile kullanıcı gövdesini tarar; ihlalde derleme `dynamic_api_forbidden_api: <neden> (line N)` ile reddedilir (satır kullanıcı kaynağına göredir). Ek kurallar: `Regex` statik metotları / yapıcıları `TimeSpan` zaman aşımı parametreli overload ile çağrılmalı (`Escape` / `Unescape` hariç); sabit boyutlu dizi, sabit kapasite argümanlı nesne oluşturma ve `Enumerable.Range` / `Repeat` 10.000.000 üstü değerle reddedilir. Yasak gruplar:

1. Dosya/işlem/ortam: `System.IO` (yalnız `MemoryStream`, `StringReader/Writer`, `Stream`, `TextReader/Writer`, `SeekOrigin` serbest), `System.Diagnostics` (`Stopwatch` serbest), `Environment` (`NewLine` serbest), `AppDomain`, `AppContext`, `GC`, `Console`, `Microsoft.Win32`
2. Yansıma / dinamik kod: `System.Reflection`, `System.Runtime` (await için gereken `CompilerServices` tipleri hariç), `System.Linq.Expressions`, `Activator`, `Type` üyeleri (yalnız `Name`, `FullName`, `Namespace`, `IsEnum` vb. bilgi üyeleri), `Delegate.DynamicInvoke/Method`, `Exception.TargetSite`, `dynamic` üye erişimi/çağrısı (`Dictionary<string, dynamic>` gibi tip argümanı serbest)
3. Ağ: `System.Net` (`HttpStatusCode`, `WebUtility` serbest) — dış çağrı yalnız `ctx.Http`
4. İş parçacığı: `Thread`, `ThreadPool`, `Timer`, `Parallel`, `Task.Run/Factory/Start`, `TaskFactory`, `TaskScheduler`, `ExecutionContext`, `SynchronizationContext`, `System.Timers`
5. DI / yapılandırma / host: `IServiceProvider`, `Microsoft.Extensions.DependencyInjection/Configuration/Hosting`, `Microsoft.AspNetCore`
6. Ham veritabanı: `ctx.Db.Database`, `FromSql*`, `SqlQuery*`, `ExecuteSql*`, `ExecuteUpdate/Delete*`, `IgnoreQueryFilters`, `GetDbConnection`, `BeginTransaction`/`UseTransaction`, `GetService/GetInfrastructure`, `Microsoft.EntityFrameworkCore.Infrastructure/Storage/Diagnostics`, `System.Data`, `Microsoft.Data`, `Npgsql`, `DbContextOptions(Builder)`, `DbContext`'e cast/`is`/`as`
7. Platform tabloları: `BiUM.Infrastructure.Common.Models.Domain*` (`DomainDynamicApi*`, `DomainCrud*`, … — generic argüman olarak da)
8. Platform servisleri: `BiUM.Specialized.Services`, `BiUM.Specialized.Interceptors`, `BiUM.Infrastructure.Services`, `BiUM.Core.Locking`, `BiUM.Core.Database` (`ctx.*` arayüzleri hariç)
9. Güvensiz kod: `unsafe`, pointer, `stackalloc`, `fixed` (`AllowUnsafe = false`)

Referanslar TPA'nın tamamı yerine izin listesinden gelir (CoreLib, `System.Runtime`, `System.Collections*`, `System.Linq*`, `System.Text.*`, `System.Threading*`, `System.Security.Cryptography`, … + BiUM ve ms DbContext derleme grafiği; `System.Console`, `System.Diagnostics.Process`, `System.Net.*`, `System.IO.FileSystem.Watcher/Pipes`, `System.Reflection.Emit*`, `System.Runtime.Loader`, `Microsoft.Win32.Registry` çıkarılır).

**Telafi bayrağı:** `Compensatible` artık komutta yok; publish'te hesaplanır: `HttpType != Get` ve (kaynak `ICompensatableEntity` uygulayan bir tip kullanıyor **veya** `ctx.Entity` ile `Compensatible` işaretli bir CRUD tablosuna (`t_*`) dokunuyor).

**Save:** `SaveDomainDynamicApiAsync` kaynak kodu parse eder, tablo referanslarını doğrular ve `DomainDynamicApiTable` satırlarını senkronlar (publish zorunluluğu yok). Yeni kayıt her zaman `Active = true` oluşur (ekranda alan gösterilmez); düzenlemede komuttaki `Active` (null ise mevcut değer) yazılır. `CompileStatusType` / `CompileError` yalnız kaynak kod değiştiyse sıfırlanır. Yanıt `ApiResponse<Guid>` (kaydın id'si).

**Yayın yaşam döngüsü:** Publish yeni sürümü oluşturur ve `PublishedVersion`'ı ona çeker. `UnpublishDomainDynamicApi` (`{ Id, MicroserviceId }`) `PublishedVersion`'ı null yapar ve Configuration'daki `Dynamic_Api-{MsCode}-{Code}` servis kaydını `Ids.Service.DeactivateDynamicApiServices` ile pasifler (`DeactivateDynamicApiServicesAsync`, `protected virtual`). `RepublishDomainDynamicApiVersion` (`{ Id, Version, MicroserviceId }`) eski bir sürümü yeniden derlemeden yayına alır (assembly null'sa bir kez derler), tanımın `Compensatible`'ını sürümden kopyalar ve servis kaydını o sürümün `HttpType` / parametreleriyle yeniden yazar. Liste ve detay DTO'larında `PublishedVersion` ve `HasUnpublishedChanges` (yayında değil ya da kaynak / `HttpType` yayındaki sürümden farklı) bulunur; liste sorgusu `MicroserviceId`, `HttpType`, `Active` ile süzülebilir. `GetDomainDynamicApiVersions` / `GetDomainDynamicApiVersion` sürüm listesi ve sürüm kaynağını döner (`dynamic_api_version_not_found`).

**Silme:** `DeleteDomainDynamicApiAsync` yalnız yayında olmayan (`PublishedVersion == null`) tanımı siler (`dynamic_api_definition_can_not_delete_that_published`); ilişkili `DomainDynamicApiTable` satırlarını kaldırır. Pasif (`Active = false`) API runtime'da `dynamic_api_inactive` döner.

### 3.1 Doğrulama, anlık test ve editör metadata

- `ValidateDomainDynamicApi` (POST, `{ Id?, ApplicationId, MicroserviceId, Code?, HttpType, SourceCode }`): yetki kontrolü → yapı ön doğrulaması → tablo doğrulaması (senkronsuz) → derleme; `DynamicApiValidationResultDto { Success, Diagnostics }`. Hiçbir şey kaydedilmez.
- `TestDomainDynamicApi` (POST, Validate alanları + `Parameters`, `PageStart`, `PageSize`, `HttpMocks: [{ ServiceId?, Url?, Response }]`): derlenen handler collectible ALC'de (`DynamicApiRuntimeCache.LoadIsolated`) gerçek DB üzerinde çalışır, sonunda değişiklikler **her zaman geri alınır** (`ChangeTracker.Clear`, açık transaction rollback, `ApiResponseTransactionRollbackFilter.RollbackRequestedKey`). `ctx.Events` kaydedilir gönderilmez (`DynamicApiTestEvents`), `ctx.Cache` / `ctx.MemoryCache` test başına bellek içi (`DynamicApiTestCache`), `ctx.Http` dışarı çıkmaz: `HttpMocks` ile ServiceId ya da URL (query hariç, büyük/küçük harf duyarsız) eşleşirse sahte yanıt döner, eşleşmezse `dynamic_api_test_http_not_mocked`. Zaman aşımı 60 sn; pod başına aynı anda en çok 2 test (10 sn bekleme, sonra `dynamic_api_test_busy`). Yanıt `DynamicApiTestResultDto { Success, ElapsedMs, Result (JSON, 1 MB üstü kısaltılmış metin + Truncated), Error, Diagnostics, HttpCalls, Events }`. GET testinde yazma yine engellidir.
- `GetDynamicApiEditorMetadata` (GET, `ApplicationId`, `MicroserviceId`): IntelliSense için statik `ctx` üyeleri (`DynamicApiEditorMetadataCatalog`), ms DbContext'inin DbSet'leri ve entity özellikleri (platform `Domain*` tipleri hariç) ve seçilebilir `ctx.Entity` tabloları (en çok 100) ile kolonları (`DynamicApiEntityCodegen.ToPropertyName`).

Tanım yardımcı uçları (`DomainDynamicApiController`):

- `GetDynamicApiSelectableTables` — query: `ApplicationId`, `MicroserviceId` (yayınlanmış CRUD tabloları + katalog şemasındaki tablolar)
- `GetDomainDynamicApisByTable` — query: `Schema`, `TableName` (ters arama)

Bu uçlar BiUM `DomainDynamicApiController` üzerindedir; **BiApp.Configuration servis kataloğu kayıtları repoda otomatik eklenmez** — Gateway üzerinden expose edilecekse katalog GUID'leri operasyon tarafından tanımlanmalıdır.

## 4. Runtime

- `DynamicApiOptions` (`BiUM.Core.Common.Configs`, bölüm `DynamicApiOptions`): `TimeoutSeconds` (varsayılan 300), `MaxLoadedAssemblies` (varsayılan 1000), `AssemblySlidingExpirationMinutes` (varsayılan 60).
- `DynamicApiRuntimeCache` (singleton, kendi `MemoryCache`'i): anahtar `dynamic-api:{DynamicApiId:N}:{Version}:{AssemblyHash}`; `SizeLimit = MaxLoadedAssemblies`, kayıt başına boyut 1, kayan süre; çıkarılan kayıtta collectible `AssemblyLoadContext.Unload()`. Publish / yeniden derleme `InvalidateByPrefix(dynamic-api:{id:N}:)` ile eski anahtarları düşürür. Runtime önce `AsNoTracking` hafif projeksiyon (`DynamicApiRuntimeVersion`: Id, DynamicApiId, Version, HttpType, EntryPointTypeName, AssemblyHash, HasAssembly) okur; `CompiledAssembly` baytları yalnız cache kaçağında yüklenir.
- **Zaman aşımı:** `ExecuteAsync` istek token'ına bağlı CTS + `CancelAfter(TimeoutSeconds)`, ilişkisel DB'de `SetCommandTimeout(TimeoutSeconds)` (sonra eski değer). Derleyici (`DynamicApiCancellationRewriter`) handler'ın token'ını `__dynamicApiCancellationToken` olarak alır ve her döngü gövdesine, etikete, yerel fonksiyon / lambda / anonim metot girişine `ThrowIfCancellationRequested()` ekler (statik yerel fonksiyonlar statik olmaktan çıkarılır), böylece `while (true) {}` veya sonsuz özyineleme de kesilir. Süre dolunca `TimeoutException("dynamic_api_timeout")`.
- **Yeniden derleme (imza değişikliği):** Çalıştırma `MissingMemberException` / `TypeLoadException` / `BadImageFormatException` ile düşerse versiyonun `SourceCode`'u `dynamic-api-recompile:{versionId:N}` kilidi altında (`IDistributedLock`, yoksa yerel semafor) ayrı unit of work'te yeniden derlenir, `CompiledAssembly` / `AssemblyHash` / `EntryPointTypeName` güncellenir (başka pod önce derlediyse onun sonucu kullanılır). İstek yalnız `ctx.Http` çağrılmadıysa ve açık transaction yoksa **bir kez** tekrar çalışır; aksi halde `dynamic_api_recompiled_retry_request`. Derleme başarısızsa assembly null'lanır, tanım `Failed` + `dynamic_api_republish_required: …` olur ve istek `dynamic_api_republish_required` ile düşer (sonraki çağrılar derlemeye girmeden aynı hatayı alır).
- **Yayındaki sürüm:** runtime tanımı `Code` ile çözer (yoksa `dynamic_api_not_found`, pasifse `dynamic_api_inactive`, `PublishedVersion` null ise `dynamic_api_not_published`), sonra `DynamicApiId` + `PublishedVersion` sürümünü yükler (en son sürüm değil).
- **Firma kapsamı (`InvokeHandlerAsync`):** handler `BaseDbContext.BeginDynamicApiScope(tenantId, writeBlocked)` içinde çalışır (scope dönüşte eski değerleri geri yükler). Tenant System / boş / null değilse `ctx.Db` sorgularına otomatik firma süzgeci eklenir: `TenantId` taşıyan her entity'de yalnız o firmanın, System firmasının ve `TenantId` boş satırlar görünür. Süzgeç `BaseDbContext`'in tüm global query filter'larına (telafi filtreleri dahil) iç özellikler üzerinden eklenir: yalnız "süzgeç açık mı" bayrağı (`DynamicApiTenantFilterActive`) `EF.Constant` ile sarılıdır — kapalıyken koşul `TRUE`'ya katlanıp SQL'den tamamen düşer, normal isteklerin SQL'i değişmez; firma Id'si (`DynamicApiTenantFilterId`) normal SQL parametresidir. Böylece her sorgu için en fazla iki SQL komutu / plan oluşur, firma sayısı EF komut önbelleğini ve veritabanı plan önbelleğini büyütmez (`DynamicApiTenantScopeTests`: parametre ve 20 firmada tek SQL metni). System dışı firmada (ve tüm GET'lerde) `ctx.Db` ile yazma kapalıdır: `EntitySaveChangesInterceptor` değişiklik varsa `dynamic_api_db_write_not_allowed` fırlatır; handler kaydetmeden değişiklik bırakırsa da tracker temizlenip aynı hata döner. Yazmalar `ctx.Entity` ile yapılır. Firmalar arası çağrı (başka firmanın API'sini çalıştırma) şimdilik serbesttir.
- Runtime hata kodları: `dynamic_api_not_found`, `dynamic_api_inactive`, `dynamic_api_not_published`, `dynamic_api_db_write_not_allowed`, `dynamic_api_http_method_mismatch`, `dynamic_api_republish_required`, `dynamic_api_recompiled_retry_request`, `dynamic_api_timeout`, `dynamic_api_write_not_allowed_on_get`, `dynamic_api_relational_database_required`, `dynamic_api_invalid_response_type`.
- `IDynamicApiExecutionContext` — handler yalnızca **`ctx.*`** ile erişir; `ConnectionString` artık hiçbir yüzeyde yok; `DatabaseType` / `IsReadOnlyRequest` / `CommandTimeoutSeconds` yalnız platform içi `IDynamicApiRuntimeInternals` üzerindedir (`DynamicApiDbContextOptions.ConfigureForHandler`):
  - `Db` (`IDbContext`), `Parameters`, `PageStart`, `PageSize`, `Correlation`
  - `Http` — `IHttpClientsService` sarmalayıcısı (`CallService`, `Get`, `Post`, …)
  - `Cache` — Redis (`IRedisClient`); anahtar `{DynamicApiId}-{TenantId}-{key}` (`DynamicApiCacheKeyHelper.Build`; tenant yoksa `Guid.Empty`, böylece firmalar aynı anahtarı paylaşmaz); varsayılan TTL **1 gün**, üst sınır **1 gün**; Redis kapalıysa `dynamic_api_cache_redis_unavailable`
  - `MemoryCache` — process `IMemoryCache`; aynı anahtar kuralı ve TTL
  - `Events` — `PublishAsync(eventId)` / `PublishAsync(eventCode)` → `DynamicApiEventPublisher` → `IPlatformActionExecutor` ([Agents.PlatformIntegration.md](Agents.PlatformIntegration.md)). Aktif `AfterCommitEventScope` varsa (HTTP mutasyonu, `TransactionalUnitOfWorkRunner`) yayın **commit sonrasına** ertelenir (`RunAfterCommitAsync`), rollback'te gönderilmez; handler'a hemen başarılı `ApiResponse` döner. Scope yoksa anında yayınlanır.
- Handler dönüş tipi: `ApiResponse` veya `PaginatedApiResponse<T>` (ikisi de `ApiResponse` tabanı)
- HTTP method eşleşmesi: tanımdaki `HttpType` ile route method uyuşmalı

### 4.1 `ctx.Entity(schema, table)` DSL (entity olmayan tablolar)

Handler kaynak kodunda **yalnızca string literal** argümanlar desteklenir:

```csharp
var rows = await ctx.Entity("t_a1b2…_b2c3…", "ORDERS").Where(...).ToListAsync(cancellationToken);
```

| Adım | Davranış |
|------|----------|
| Save | Roslyn ile `Entity("…","…")` çıkarılır; `DomainDynamicApiTable` upsert; fiziksel tablo zorunlu değil |
| Publish | Tablo DB'de olmalı; kolon metadata introspection (PostgreSQL / SQL Server); codegen + source transform + derleme |
| Execute | `DynamicTableDbContextFactory` izole `DynamicTableDbContext` oluşturur; ana `IDbContext`'in **aynı `DbConnection`**'ını kullanır (connection string yok), `DynamicTableCommandInterceptor` her komutu ana context'in açık transaction'ına bağlar, `DynamicTableSaveChangesInterceptor` `SaveChanges` öncesi ana transaction'ı (yoksa başlatıp) kullanır; raw SQL gerekmez |

**Yazma davranışı (`DynamicTableSaveChangesInterceptor`, kolon adına göre):** Insert: `ID` boşsa yeni UUID v7, `CORRELATION_ID`, `TENANT_ID` (boşsa header tenant), `ACTIVE = true`, `DELETED = false`, `CREATED_BY`, `CREATED`, `CREATED_TIME`; Update: `UPDATED_BY`, `UPDATED`, `UPDATED_TIME`; Delete: `DELETED` kolonu varsa soft delete. GET isteğinde değişiklik kaydı `dynamic_api_write_not_allowed_on_get` ile reddedilir. `Compensatible` CRUD tablosunda (`t_*` + `DomainCrud` eşleşmesi) oturum varken `C_STATUS` I/U yazılır ve CRUD ile aynı `CrudCompensationSnapshotWriter` üzerinden `DomainCompensationSnapshot` eklenir (eski/yeni JSON anahtarları **DB kolon adları**); oturum yoksa insert'te `C_STATUS = C`. Yazıma kullanıcı `__dynamicTables.SaveChangesAsync(cancellationToken)` ile karar verir.

**Soft delete:** Tabloda `DELETED` kolonu introspect edilirse codegen `HasQueryFilter` ekler (`bool` → `!e.Deleted`, sayısal → `e.Deleted == 0`). Handler'da `.Where(… !Deleted …)` yazılmaz.

**İzinli şemalar:** CRUD tenant şeması `t_{16hex}_{16hex}` (`CrudSchemaHelper.ResolveSchema`), katalog şeması (`public` / PostgreSQL, `dbo` / SQL Server), SQLite test/dev için `main`.

**Engellenen tablolar:** `__CRUD*`, `__DYNAMIC*`, `__COMPENSATION*`, `__EF*`, `__TRANSLATION`, `hangfire` şeması.

**CRUD tablo eşleşmesi:** `t_*` şemasındaki tablo için `DomainCrud` kaydı bulunmalı; `ApplicationId`, `TenantId`, `MicroserviceId` Dynamic API tanımı ile uyumlu olmalı.

**Katalog (`public`/`dbo`) erişimi:** yalnızca System tenant veya `CorrelationContext.TenantId == null` bağlamında.

**Hata kodları (örnek):** `dynamic_api_entity_literal_required`, `dynamic_api_schema_not_allowed`, `dynamic_api_table_blocked`, `dynamic_api_crud_table_not_found`, `dynamic_api_crud_table_tenant_mismatch`, `dynamic_api_dbo_table_access_denied`, `dynamic_api_table_not_exists_in_db`.

### 4.2 `ctx.Db` (mevcut DbSet'ler)

Handler `ctx.Db` yazar; publish sırasında platform `DbContext.GetType().FullName` ile cast + `__db` alias enjekte eder (`DynamicApiHandlerSourceNormalizer`). Domain DbSet'lere (`Currencies` vb.) doğrudan `ctx.Db.Currencies` ile erişilir; manuel cast gerekmez. `BaseEntity` global query filter (`!Deleted`) otomatik uygulanır — handler'da `.Where(c => !c.Deleted)` yazılmaz.

Handler dönüşü: `return new ApiResponse { Value = … }` veya `return new PaginatedApiResponse(items, total, pageNumber, pageSize)` yeterli (publish sırasında `<object>` eklenir). Sayfalama: `ctx.PageStart` / `ctx.PageSize` query parametreleri.

Başka mikroservisin veritabanına doğrudan erişim yok — HTTP/gRPC ile ilgili servise gidilmeli.

## 5. Telafi (compensation)

`DynamicApiController` `Post`/`Put`/`Patch`/`Delete` aksiyonları `[CompensatableApi]` taşır; `CompensatableApiActionFilter` code'un `Compensatible` bayrağına (publish'te hesaplanan, bkz. §3) bakar ve gelen istekte oturum yoksa yerel `CompensationSessionId` ile sarmalar. `ctx.Db` üzerindeki `ICompensatableEntity` yazımları ana context'in interceptor'üyle, `ctx.Entity` CRUD tablosu yazımları `DynamicTableSaveChangesInterceptor` ile snapshot'lanır.

## 6. HTTP istemci URL çözümlemesi

`HttpClientService` iç çağrılarında `ServiceType` **Crud** veya **DynamicApi** ise `MicroserviceRootPath` + servis URL birleştirilir ([Agents.HttpClientService.md](Agents.HttpClientService.md)).

## 7. Kod konumları

- Tanım: `BiUM.Specialized/Services/DynamicApi/DynamicApiService.Definition.cs`, `DynamicApiService.Publish.cs`, `DynamicApiService.Tables.cs`, `DynamicApiService.Management.cs` (unpublish, republish, sürümler, editör metadata), `DynamicApiService.Test.cs` + `DynamicApiTestDoubles.cs` (Validate / Test), `DynamicApiEditorMetadataCatalog.cs`
- Derleme ön kontrolü: `DynamicApiSourcePreValidator.cs`, `DynamicApiDiagnostic.cs`
- Entity DSL: `DynamicApiEntityParser.cs`, `DynamicApiTableReferenceValidator.cs`, `DynamicApiEntityCodegen.cs`, `DynamicApiSourceTransformer.cs`, `DynamicApiTableIntrospectorFactory.cs` (+ PG/MSSQL/SQLite introspector)
- Runtime: `DynamicApiService.Runtime.cs`, `DynamicApiCompiler.cs`, `DynamicApiSourceGuard.cs`, `DynamicApiCancellationRewriter.cs`, `DynamicApiRuntimeCache.cs`, `DynamicApiDbContextOptions.cs`, `DynamicTableCommandInterceptor.cs`, `DynamicTableSaveChangesInterceptor.cs`, `Services/Crud/CrudCompensationSnapshotWriter.cs`
- Ayarlar: `BiUM.Core/Common/Configs/DynamicApiOptions.cs`
- HTTP: `DomainDynamicApiController.cs`, `DynamicApiController.cs`
- Mikroservis kodu: `MicroserviceCodeHelper.FromRootPath` (`/api/education/coach` → `education-coach`)

## 8. Parametre kimlikleri

Platform kataloğunda tanımlanır (repo seed değil); ardından `BiUM.Core.Constants.Ids.Parameter` içindeki `Guid.Parse` değerleri ile hizalanır:

- `DynamicExportRequestStatus`: Pending / Processing / Ready / Failed / Expired
- `DynamicApiCompileStatus`: Draft / Success / Failed
- `DynamicApiExecutionType`: CSharpEf
- `ServiceParameterDirectionType`: In / Out (event parametre yönü; mevcut katalog GUID'leri)
- `EventChannelType`: InternalRabbitMq / ExternalRabbitMq / ExternalHttpWebhook / Mqtt
- `EventDirectionType`: Inbound / Outbound / Bidirectional
- `EventCredentialType`: ExternalRabbitMq / Mqtt / WebhookHmac / WebhookApiKey
- `EventActionType`: Service / PublishEvent / InvokeEvent
- `SchedulerTriggerType`: Service / PublishEvent / InvokeEvent
- `EventIntegrationStatusType`: Success / Failed / Skipped / Timeout
- `Ids.Parameter.ServiceType.Values.DynamicApi` (mevcut sabit)
- `Ids.Service.SaveDynamicApiServices` (Configuration callback servisi)

**Publish — Configuration callback:** `DynamicApiService.SaveDynamicApiServicesAsync` `protected virtual`dır; yerel/sample ortamda BiApp.Configuration erişilemiyorsa türetilmiş servis bu adımı no-op yapabilir (`sample/Test.Infrastructure/DynamicApi/SampleDynamicApiService.cs`). Aynı örüntü CRUD için `CrudService.SaveCrudServicesAsync` (`SampleCrudService`).

## Sample (Test.API) — Currency Dynamic API

İki katman örnek vardır: **basit handler** (`ctx.Db`, `ApiResponse` / manuel `PaginatedApiResponse`) ve **repository-style** (`CurrencyRepository.GetCurrencies` / `GetCurrency` ile aynı mantık: `Include` + `CurrencyTranslations`, `ToPaginatedListAsync`, `PaginationQuery`, `id`/`name`/`code`, correlation `LanguageId`).

| Endpoint | Açıklama |
|----------|----------|
| `POST /api/test/TestDynamicApi/SetupCurrencyDynamicApi` | Basit liste (`currency-list`) kaydet + publish |
| `POST /api/test/TestDynamicApi/SetupCurrencyDynamicApiPaged` | Manuel sayfalama (`currency-list-paged`) kaydet + publish |
| `POST /api/test/TestDynamicApi/SetupCurrencyDynamicApis` | Repository-style iki API kaydet + publish (idempotent) |
| `POST /api/test/TestDynamicApi/SetupMathDynamicApis` | `a`/`b` çarpım-bölüm örneği GET + POST kaydet + publish |
| `POST /api/test/TestDynamicApi/CreateCurrencyExportRequest` | Dynamic Export işi oluşturur (kaynak: `currency-get-currencies`) |
| `POST /api/test/TestCrudDynamicApi/SetupSampleNotesCrud` | CRUD tanımı `sample-notes` kaydet + publish (PostgreSQL DDL) |
| `POST /api/test/TestCrudDynamicApi/SetupSampleNotesDynamicApi` | CRUD tablosunu okuyan Dynamic API `sample-notes-list` kaydet + publish |
| `POST /api/test/TestCrudDynamicApi/SetupSampleNotesCrudAndDynamicApi` | CRUD + Dynamic API + 2 örnek satır seed (tek çağrı) |

Yayınlanan kodlar:

| Code | Tür | Açıklama |
|------|-----|----------|
| `currency-list` | Basit | Tüm kayıtlar, `ApiResponse { Value = items }` |
| `currency-list-paged` | Basit | Manuel `Skip`/`Take`, `PaginatedApiResponse` |
| `currency-get-currencies` | Repository-style | `TestCurrencyController.GetCurrencies` / DataGrid + Excel export kaynağı |
| `currency-get-currency` | Repository-style | `TestCurrencyController.GetCurrency` (query `id`) |
| `math-multiply-divide-get` | Basit | Query `a`, `b` → `{ multiply, divide }` |
| `math-multiply-divide-post` | Basit | Body `a`, `b` → `{ multiply, divide }` |

**Math örneği:**

`GET /api/base/DynamicApi/Get/math-multiply-divide-get?a=6&b=3` → `{ multiply: 18, divide: 2 }`

`POST /api/base/DynamicApi/Post/math-multiply-divide-post` body `{ "a": 6, "b": 3 }`

**Datagrid çağrısı** (Configuration servis kataloğunda bu code'a bağlı action):

`GET /api/base/DynamicApi/Get/currency-get-currencies?id=&name=&code=&pageStart=0&pageSize=10`

**Export akışı:**

1. `POST /api/test/TestDynamicApi/SetupCurrencyDynamicApis`
2. `POST /api/test/TestDynamicApi/CreateCurrencyExportRequest` → `exportRequestId`, `downloadUrl`
3. Arka plan (`BiUMBackgroundJobHost` → `DynamicExportBiUMBackgroundJob`, ~10 sn) sayfalı olarak Dynamic API'den veri çeker
4. `GET /api/base/DynamicExporter/GetExportRequest?id={exportRequestId}` → `status=Ready`
5. `GET /api/base/DynamicExporter/Download?id={exportRequestId}` → xlsx

Handler kaynakları: `sample/Test.Infrastructure/DynamicApi/SampleDynamicApiHandlerSources.cs`, CRUD tablo örneği: `sample/Test.Infrastructure/Crud/SampleCrudHandlerSources.cs`. Publish normalizer + EF global filter uygulanır; handler'da cast/`!Deleted` yok.

**REST Client örnekleri:** `sample/http-examples.http` (VS Code REST Client / benzeri eklenti ile `Test.API` üzerinde doğrudan çalıştırılabilir).

**CRUD tablo örneği akışı:**

1. `POST /api/test/TestCrudDynamicApi/SetupSampleNotesCrudAndDynamicApi` (correlation `ApplicationId` / `TenantId` sabitleriyle uyumlu olmalı; sample varsayılan tenant: `SampleCrudConstants.TenantId`)
2. `GET /api/base/DynamicApi/Get/sample-notes-list` → CRUD `SAMPLE_NOTES` satırları
3. İsteğe bağlı: `POST /api/base/Crud/Save/sample-notes` body `{ "Title": "…" }` ile yeni satır

**Publish normalizer — `PaginatedApiResponse`:** Handler kaynağında `new PaginatedApiResponse(...)` yazılabilir; publish sırasında `PaginatedApiResponse<object>`'e çevrilir. İlk argüman `IList<object>` olmalıdır (ör. anonymous projection sonrası `items.Select(x => (object)x).ToList()`).

**Export akışı — kimlik:** `CreateCurrencyExportRequest` / `SaveExportRequest` `CorrelationContext.User.Id` gerektirir. Swagger/curl ile kullanıcı bağlamı olmadan çağrılırsa `export_user_required` döner; Gateway üzerinden JWT veya geçerli `x-correlation-context` ile deneyin.
