# Agents.RequestPipeline.md — `UseInfrastructure` ve `UseSpecialized` (BiUM)

Bu belge, ASP.NET Core pipeline’da BiUM’un eklediği middleware ve filtreleri sıra ve amaçlarıyla özetler. Tam **`Program.cs`** sırası host uygulamasına aittir; burada yalnızca extension davranışı anlatılır.

## 0. Açılış hataları ve beklenmeyen kapanma (`UnhandledExceptionReporter`)

`BiUM.Infrastructure/Services/Diagnostics/UnhandledExceptionReporter.cs` — `ConfigureInfrastructureServices`'in ilk adımında bağlanır; servis `Program.cs` dosyalarında ek kod gerekmez.

- Yakalanmayan istisnada (servis kaydı, `Build`, `SyncAll` / migration, hosted service başlangıcı, çalışma anı) asıl log hattından bağımsız küçük bir OTLP logger açılır ve **Critical** kayıt senkron gönderilir: açılış bitmeden `Application failed to start: {Reason}`, sonrasında `Application terminated by an unhandled exception: {Reason}`. `Reason` = istisna mesajı, varsa `-> kök neden mesajı`. `service.name` / `deployment.environment` / `k8s.pod.name` normal loglarla aynıdır.
- Ardından asıl log hattı `ForceFlush` edilir (en çok 5 sn); çökmeden hemen önce yazılmış, sırada bekleyen loglar da gider. Reporter bunun için log hattına processor olarak eklenir.
- OTLP alıcısı kapalıysa hata yutulur, süreç yine kapanır; istisna .NET tarafından stderr'e de yazılır (pod özeti: chart `terminationMessagePolicy: FallbackToLogsOnError`).
- `HostAbortedException` (EF araçları) loglanmaz. `ConfigureInfrastructureServices` çağrısından önceki hatalar yalnız stderr'de görünür.
- Eksik ayarda `ApplicationStartupException` mesajı bölümü / anahtarı açıkça söylemelidir; yalnız tip adı yazılmaz (örnek: `AddBolt`).

## 1. `UseInfrastructure` (`BiUM.Infrastructure/ApplicationExtensions.App.cs`)

- **Swagger / SwaggerUI**: `BiAppOptions.Environment` üretim benzeri (`Production`, `Sandbox`, `Staging`, `QA`) ise kapalı; `Development` / `PreDevelopment` ise açık (host `ASPNETCORE_ENVIRONMENT` yalnızca `BiAppOptions` belirtilmemişse devreye girer). Ortak mantık: `IHostEnvironment.IsSwaggerEnabled` / `IsSwaggerUiEnabled` (`BiUM.Core/Extensions/HostEnvironmentExtensions.cs`). Gateway `SwaggerForOcelot` aynı kuralları kullanır.
- **Exception handling**
  - **gRPC** (`application/grpc`): `GrpcGlobalExceptionHandlerMiddleware` — yakalanan istisnalar **`LogError`** ile yazılır.
  - **REST**: `UseExceptionHandler` — `ApiResponse` JSON (`application/problem+json`); işlenmemiş istisna **`LogError`**.
  - **Lisans**: `LicenseException` → HTTP **402**, gövde `ApiResponse<LicenseCheckResult>` (mesaj kodu = `MessageCode`, değer `featureCode` / `limit` / `used`), **`LogWarning`**. MVC içinde global `LicenseExceptionFilter` aynı yanıtı çevrili mesajla üretir ve rollback bayrağını set eder; `LicenseQuotaActionFilter` `[LicenseQuota]` uçlarında önce kontrol, başarılı `ApiResponse` sonrası tüketim yapar. Bkz. [Agents.Licensing.md](Agents.Licensing.md).
  - **İptal**: `OperationCanceledException` (istemci bağlantıyı kesti, deadline doldu) REST handler'ında, `GrpcGlobalExceptionHandlerMiddleware`'de ve MagicOnion `GlobalApiResponseFilter`'da **`LogWarning`** ile yazılır; dönen yanıt değişmez. REST handler seviyeyi `BiUM.Infrastructure.Middlewares.UnhandledExceptionLogging.LevelFor` ile seçer.
- **Domain**: `TaskScheduler.UnobservedTaskException` loglama; `AppDomain.UnhandledException` için bkz. §0.
- **Middleware zinciri**: `CorrelationContextExtractorMiddleware` → `CorrelationContextActivityMiddleware` → `ServiceCallMetricsMiddleware`
  - `ServiceCallMetricsMiddleware` her HTTP isteği için `ServiceCalledEvent` yayınlar (Observability → `SERVICE_CALL_METRIC`). `/health*`, `/swagger*`, `/version`, `/index.html`, `/favicon.ico` atlanır. Controller veya action **`[ServiceCallMetric(false)]`** (`BiUM.Core.Observability`) ile işaretlenirse o endpoint için event yayınlanmaz (Audit’teki `[Auditable(false)]` gibi; action seviyesindeki attribute controller’ınkini geçersiz kılar). Kontrol istek tamamlandıktan sonra seçilen endpoint’in metadata’sından yapılır. Örnek: Observability `EventIntegrationMetricController` — Scheduler/platform action metrik çağrılarının `SERVICE_CALL_METRIC`’e gürültü olarak düşmesini engeller.
  - SignalR hub istekleri (endpoint metadata'sında `HubMetadata` ya da path'te `/hubs/`) yayınlanmaz.
  - Event alanları: `Endpoint` = yalnız path, `QueryString` = sorgu (başında `?`, yoksa null), `StatusCode` = yanıt durumu (exception'da 500), `TenantId` / `UserId` / `ApplicationClientId` = correlation context, `ServiceId` / `MicroserviceId` = gelen `x-service-id` / `x-microservice-id` başlıkları (Gateway katalog eşleşmesi veya BiUM `CallService`; geçersiz / boş Guid → null).
  - `Success` = exception yok **ve** status < 400 **ve** `HttpContextItemKeys.TransactionRollbackRequested` (`ApiResponseTransactionRollbackFilter`, başarısız `ApiResponse`) ya da `HttpContextItemKeys.ApiResponseFailed` (MagicOnion `GlobalApiResponseFilter`) işaretlenmemiş **ve** gRPC isteğinde `grpc-status` (trailer, yoksa header) `0` ya da yok.
- **`UseRouting`**
- **Health**: `/health`, `/health/live`, `/health/ready` (HealthChecks UI writer). `/health*` istekleri trace üretmez (probe gürültüsü).
- **`/version`**: `APP_VERSION` ortam değişkeni
- **MagicOnion**: `MapMagicOnionService()`

## 2. `UseSpecialized` (`BiUM.Specialized/ApplicationExtensions.App.cs`)

- **`RequestTransactionMiddleware`**: Mutasyon istekleri için scoped `IDbContext` üzerinde execution strategy + transaction (detay: middleware kaynak dosyası). Her denemede bir `AfterCommitEventScope` açar: commit sonrası kapsamdaki olayları yayınlar (`AfterCommitEventDispatcher`), rollback/hata durumunda atar. `TransactionalUnitOfWorkRunner` aynı davranışı HTTP dışı yollarda uygular. Bkz. [Agents.MessageBroker.md](Agents.MessageBroker.md) §4.1.1.
- **Geliştirme**: `UseMigrationsEndPoint()`
- **`UseStaticFiles`**

## 3. Transaction’dan muaf yollar (`RequestTransactionMiddlewarePolicies`)

- HTTP: **GET, HEAD, OPTIONS**
- **gRPC** (`Content-Type` `application/grpc`)
- Önek/yol: **`/health...`**, **`/swagger...`**, **`/version`**

`IDbContext` yoksa veya InMemory sağlayıcı ise transaction açılmaz.

## 4. MVC filtreleri (`ConfigureSpecializedServices`)

`BiUM.Specialized/ApplicationExtensions.Services.cs` içinde:

- **`RequestBindingFilter`** (`RequestBindingFilter.Register`, sıra `FilterOrder = -2000`: MVC'nin 415 filtresinden sonra, `CompensatableApiActionFilter` / `LicenseQuotaActionFilter` ve ms filtrelerinden önce). `SuppressModelStateInvalidFilter = true` olduğu için MVC okunamayan isteği action'a null komutla iletirdi (500 + NRE / `ArgumentNullException`); bu filtre isteği action'a gelmeden keser:
  - `[FromBody]` parametresi bağlanamadıysa ve gövde doluysa (bozuk JSON, `Guid` gibi katı tiplerde tip uyuşmazlığı, bozuk UTF-8, `null` gövde) → 400.
  - Gövde boşsa yalnız null olamayan referans tipi parametrede 400; nullable (`Command?`), varsayılan değerli, `EmptyBodyBehavior.Allow` ve struct (`JsonElement`) parametreler gövdesiz geçer.
  - Query / route / form / header tip dönüşüm hatası (`id=abc`, `count=x`, `active=1`) → 400. Boş değer, `null` ve `undefined` (büyük/küçük harf duyarsız) hata sayılmaz; parametre null / varsayılan kalır.
  - Dönüşüm hataları `RequestBindingMessages` ile ayırt edilir (`MvcOptions.ModelBindingMessageProvider` mesajları işaretli ve değer içermez); örtük `[Required]` (null olamayan `string`) ve diğer doğrulama hataları engellenmez.
  - BiUM JSON ayarları toleranslıdır (`Guid?` geçersizse null, sayısal tipler `JsonIntConverter` vb. ile 0); bu alanlar hata üretmez.
  - Yanıt: HTTP 400, `ApiResponse` + tek mesaj `request_invalid` (BiUM çevirisi, bulunamazsa İngilizce varsayılan). Ayrıntı (`Exception`) yalnız `Development` / `PreDevelopment` (ve yerel `IsDevelopment`) ortamında döner; sandbox ve prod'da boştur.
  - Log: `RequestBindingFilter` kategorisinde tek **Error** satırı — method, path, Content-Type, Content-Length ve parametre + alan yolu + hata metni (`$.items[2].quantity: … LineNumber … BytePositionInLine …`). Gövde ve alan değerleri loglanmaz. `HttpContext.Items[RequestBindingFilter.HandledKey]` ile `ApiResponseLoggingFilter` aynı mesajı ikinci kez yazmaz.
  - ms handler'larında komut / sorgu nesnesinin null kontrolü gerekmez (`command is null`, `query?.Id` içindeki `?.`); alan kontrolleri (`query.Id` null mu) kalır.
- **`ApiResponseTransactionRollbackFilter`**: `ApiResponse.Success == false` → `HttpContext.Items[ApiResponseTransactionRollbackFilter.RollbackRequestedKey] = true` → `RequestTransactionMiddleware`, `next()` sonrası bu bayrağı görürse exception atmadan (normal response akışını bozmadan) DB transaction'ı rollback eder.
- **`ApiResponseLoggingFilter`**: `ObjectResult` içindeki `ApiResponse` / `ApiResponse<T>` için her `ResponseMessage` şiddetine göre log (`Error` → **`LogError`**, `Warning` → **`LogWarning`**, `Information` → **`LogDebug`**); istek yolu log alanına eklenir.
- **`CompensatableApiActionFilter`**: Telafi oturumu; bkz. [Agents.Compensation.md](Agents.Compensation.md). Yalnız `ICorrelationContextAccessor` enjekte edilir; `ICrudService` / `IDynamicApiService` / `ICompensationService` yalnız `[CompensatableApi]` olan uçta `HttpContext.RequestServices`'ten çözülür (diğer isteklerde hiç oluşturulmaz).
- MediatR `LoggingBehaviour` (`EA Request: …`) yalnız **Debug** seviyesinde yazar.

## 4a. SaveChanges maliyeti

- `EntitySaveChangesInterceptor` her `SaveChanges`'te `ChangeTracker.DetectChanges()`'i bir kez çağırır, kendi işi boyunca `AutoDetectChangesEnabled`'ı kapatıp sonra eski değerine döndürür (translation, `IBaseEntity`, compensation, lisans kapasitesi taramaları ayrıca DetectChanges yapmaz). Damgalanan (`Updated…`) entry'ler `EntityEntry.DetectChanges()` ile tek tek işaretlenir; EF kendi `DetectChanges`'ini interceptor'dan sonra yine çalıştırır.
- `LazyTransactionBeginInterceptor` transaction açıldığı yerin stack trace'ini yalnız `BaseDbContext` logger'ı **Debug** açıkken tutar; açık transaction'la dispose uyarısında aksi halde `(enable Debug logging to capture)` yazılır.
- `AddDatabase`: bağlantı dizesi ve migration assembly adı DbContext her oluşturulduğunda değil, bir kez (`Lazy`) hesaplanır.

## 5. Diğer ilgili bileşenler

- **`EntitySaveChangesInterceptor`**: HTTP GET sırasında izlenen değişiklik varsa `SaveChanges` reddi (`BiUM.Specialized` — AGENTS.md).

## 6. AI ajanları için

Yeni middleware, global filtre veya exception türü eklendiğinde bu dosya ve `AGENTS.md` § Specialized güncellenmelidir.
