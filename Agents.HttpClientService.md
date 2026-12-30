# Agents.HttpClientService.md — Mikroservis HTTP istemcisi (BiUM)

Bu belge, FOA servislerinin birbirini **HTTP** üzerinden çağırması için BiUM’daki **`IHttpClientsService`** / **`HttpClientService`** katmanını özetler.

## 1. Arayüz ve kayıt

| Öğe | Konum |
|-----|--------|
| Sözleşme | `BiUM.Core/HttpClients/IHttpClientsService.cs` |
| Uygulama | `BiUM.Infrastructure/Services/HttpClients/HttpClientService.cs` |
| DI | `BiUM.Specialized/ApplicationExtensions.Services.cs` — `AddScoped<IHttpClientsService, HttpClientService>()` |
| Fabrika | `BiUM.Infrastructure/ApplicationExtensions.Services.cs` — `AddHttpClient()`, `HttpClientsOptions` yapılandırması |

## 2. Yapılandırma (`HttpClientsOptions`)

- Bölüm adı: `HttpClientsOptions` (`BiUM.Core/Common/Configs/HttpClientsOptions.cs`).
- **`BaseUrl`**, **`Environment`**, isteğe bağlı **`Domains`**: `/api/{servisAnahtarı}/...` biçimindeki iç URL’ler, `Domains` sözlüğüyle gerçek taban adreslere çözülür.
- Başarılı outbound çağrılar her zaman `LogInformation` ile yazılır (ayrı bir aç/kapa ayarı yoktur): operasyon adı, HTTP metodu, URL (512 karaktere kadar, sonra kısaltılır) ve süre (ms) (`Get`, `GetPaginated`, `GetContent`, `Post`, `CallService`, `GetServiceInfoAsync`).
- İç servis tipi **Crud** veya **DynamicApi** için `GetFullUrl(microserviceRootPath, url)` ile mikroservis kök yolu + `base` anahtarı kullanılır; kök yol `HttpClientsOptions.ToDomainKey` ile `Domains` anahtarına çevrilir (boşluk ve `/api/` öneki atılır, `/` ve `.` → `-`, küçük harf; `education/assessment` → `education-assessment`); diğer iç çağrılarda `GetFullUrl(url)` yeterlidir. Bkz. [Agents.DynamicApi.md](Agents.DynamicApi.md).
- Eşleşmeyen servis anahtarı: `InvalidOperationException`.

## 3. API yüzeyi

- **`CallService` / `CallService<TResponse>(Guid serviceId, ...)`**  
  Önce Configuration üzerinden servis tanımı alınır: `GET .../api/configuration/Service/GetService?Id=...` (`GetServiceInfoAsync`).  Ardından **`ServiceDto`**: iç mi dış mı (`Ids.Parameter.ServiceType`), HTTP metodu (`Ids.Parameter.HttpType`), URL, kimlik doğrulama, zaman aşımı ile istek yürütülür. İmza: `serviceId`, `parameters`, **`selectedIds`**, **`excludedIds`**, `q`, `pageStart`, `pageSize`, `cancellationToken`. Çağrı tarafında **`serviceId:`**, **`parameters:`**, **`cancellationToken:`** gibi adlandırılmış argümanlar kullanın; yeni opsiyonel parametreler eklendiğinde positional kullanım kırılmasın.
- **`CallPaginatedService<TResponse>(Guid serviceId, ...)`**  
  `CallService` ile aynı imza ve çağrı akışı; yanıt gövdesi **`PaginatedApiResponse<TResponse>`** olarak deserialize edilir (`totalCount`, `pageNumber`, `totalPages` korunur). Parametre proxy’si gibi downstream sayfalı uçları iletmek için kullanın (ör. **BiApp.Parameters** `GetFwParameterValues` endpoint dalı).
- **`Get` / `GetPaginated<TResponse>` / `GetContent` / `Post` / `Post<TResponse>(string url, ...)`** — çağrı öncesi parametre sözlüğü klonlanır; `PageStart` / `PageSize` / `Q` her istekte indexer ile güncellenir (Dynamic Export sayfalama döngüsünde paylaşılan sözlük bozulmaz).  
  Doğrudan URL; `external` bayrağı yanıtın `ApiResponse` JSON’u mu yoksa ham T mi olduğunu ayırt etmek için kullanılır.
- **Hedef mikroservis overload'ları** — sekiz public metodun hepsinde ikinci parametre `Guid targetMicroserviceId` olan bir overload vardır (`CallService(serviceId, targetMicroserviceId, …)`, `Get<T>(url, targetMicroserviceId, …)`, `Post(url, targetMicroserviceId, …)` …). Katalogda bir kez (ör. "UI Framework" altında) kayıtlı `/api/base/...` servislerini (DomainCrud, DynamicApi, DomainTranslation, ServiceCatalog) belirli bir mikroservise göndermek içindir:
  - Hedefin kök yolu Configuration `GET /api/configuration/Microservice/GetMicroservice?Id=…` ile alınır; L1 (2 dk) + Redis (1 gün) önbellek: `CacheKeys.HttpClientService.Configuration.Microservice(id)`.
  - Adres `HttpClientsOptions.GetFullUrl(rootPath, url)` → `Domains[ToDomainKey(rootPath)] + url`.
  - Yalnız `/api/base/...` url'leri kabul edilir (`HttpClientsOptions.IsBaseUrl`); başka url veya dış (External) servis → `InvalidOperationException` (hata `ApiResponse` mesajı olarak döner). URL overload'larında `external` parametresi yoktur.

**Ortak davranış**

- Varsayılan HTTP zaman aşımı: 5 dakika; servis kaydındaki `TimeoutMs` varsa named client için o kullanılır.
- **`IHttpClientFactory`**: named client anahtarı iç (`CallService`) çağrılarda `ms:{MicroserviceId}` (hedef ms başına bir handler havuzu), URL tabanlı ve dış çağrılarda yalnız `host:port`. `ConfigureHttpClientDefaults` handler'ı hiç yenilemez (`SetHandlerLifetime(Infinite)`); DNS/pod değişimleri için bağlantılar `SocketsHttpHandler.PooledConnectionLifetime` 5 dk sonra yeniden açılır (boşta kalan bağlantı 2 dk).
- Bütün gönderimler `HttpCompletionOption.ResponseHeadersRead` ile yapılır ve yanıt gövdesi akıştan okunur; `HttpRequestMessage` / `HttpResponseMessage` okuma bitince `using` ile bırakılır. Zaman aşımı (`HttpClient.Timeout`) başlıklar gelene kadar geçerlidir, gövde okuması çağıranın `CancellationToken`'ını kullanır.
- Başarılı çağrı süresi (`HttpClient {Operation} … completed in …ms`) yalnız **Debug** seviyesinde yazılır.
- İstek gövdesi JSON (`application/json`); **`CallService` iç GET/DELETE** ve **`Get` / `GetPaginated` / `GetContent`** URL tabanlı çağrılarda parametreler sorgu string’ine eklenir (GET gövdesi yok); `SelectedIds`, **`ExcludedIds`**, `Q`, `PageStart`, `PageSize` desteği.
- Dış servis kimlik doğrulama türleri: NoAuth, Basic, BearerStatic, ApiKeyHeader, ApiKeyQuery, CustomHeader (JSON header sözlüğü), OAuth2 client credentials, OAuth2 password (token uçları ayrı HTTP çağrıları).
- **Dış servis yanıt sözleşmesi** (`CallService` ile External servis ya da URL overload'unda `external: true`):
  - 2xx dışı durum kodu (401, 404, 500 …) **hata**dır: `Success=false`, tek mesaj `external_service_error` (Severity Error, `HttpClientService.ExternalServiceErrorCode`), `Message` = `The external service returned HTTP {status}.` (kod 11 dilde `BiUMTranslationSeedData`'da; çağıran ms mesajı göstermek için `ITranslationService.AddMessage(response, "external_service_error", message.Exception, …)` ile çevirir). `Exception` alanı Development / PreDevelopment'ta `HTTP {status} {reason}: {gövdenin ilk 1536 karakteri}`, production-like ortamlarda (Production, Sandbox, Staging, QA — `IsProductionLike`) `null`. `GetContent`'te `Value` hata durumunda da ham gövdeyi taşır; `CallService<T>` / `Get<T>` / `Post<T>`'de hata gövdesi `T`'ye okunabiliyorsa `Value`'ya yazılır (ör. `external: true` ile iç bir ucun `ApiResponse` hata mesajlarını okuyan istemciler), okunamıyorsa `default` kalır.
  - Hata logu (`HttpClient {Operation} … HTTP={status} … ApiSuccess=False`) her ortamda `ResponseBody=` alanında gövdenin ilk 1536 karakterini yazar (iç çağrılarda ve gövdesiz yanıtta `-`).
  - 2xx: `CallService<T>` / `Get<T>` / `Post<T>` gövdeyi ham `T` olarak okur; boş gövde (204 vb.) başarıdır ve `Value` `default` kalır. Gövdesiz `CallService` / `Post` gövdeyi okumaz. `GetPaginated` boş gövdede boş sayfa döner, `null` gövdede `deserialization_failed`.
  - Bilinen kısıt: URL overload'larında mutlak bir dış URL `/api/` ile başlayan bir yol içeriyorsa (`https://x/api/v2/...`) `HttpClientsOptions.GetFullUrl` onu iç servis gibi çözmeye çalışır ve `… not found in Domains` hatası döner; böyle dış uçlar `CallService` (SERVICE kaydı) ile çağrılmalıdır.

## 4. Correlation (bağlam) yayılımı

`TryAddCorrelationContext`:

1. **Passthrough** (`CorrelationContextPassthrough.TryGetHeader`): extractor middleware gelen ham header’ı `CorrelationContextHttpItems.PassthroughHeader`, çözülen nesneyi `CorrelationContextHttpItems.PassthroughContext` içine yazar. Ham header yalnız accessor hâlâ **aynı nesneyi** (`ReferenceEquals`) tutuyorsa (bağlam yerelde değişmediyse) ya da accessor boşsa outbound’a **aynı Base64 blob** olarak kopyalanır (yeniden MemoryPack/Brotli yok).
2. Accessor bağlamı değiştirildiyse (`With…` yeni nesne üretir: telafi oturumu eklendi — BPMN instance oturumu, `CompensatableApiActionFilter` —, Gateway zenginleştirdi vb.) accessor serileştirilir. Passthrough item’ını silmeye gerek yoktur (`CompensatableApiActionFilter` yine siler).

gRPC **`CorrelationContextFilter`** aynı kuralı kullanır; **`ForwardHeadersFilter`** ham `x-correlation-context` başlığını iletmez (yalnız `accept-language`).

Böylece zincirlenen çağrılarda tenant, kullanıcı ve telafi oturumu gibi alanlar korunur; orkestrasyon servisleri Gateway’e dönmeden doğrudan MS çağırsa bile güncel bağlam taşınır.

## 5. Telafi (compensation)

HTTP istemcisi outbound çağrı listesi tutmaz. Telafi oturumu sonlandırması RabbitMQ **`CompensationSessionFinalized`** olayı ile yapılır; ayrıntı: [Agents.Compensation.md](Agents.Compensation.md).

## 6. Hata ve yanıt modeli

- Başarılı HTTP + beklenen JSON → `ApiResponse` / `ApiResponse<T>` deserialize.
- Ağ/serileştirme hataları → `ApiResponse` içinde mesaj; üretim benzeri ortamda exception metni kısaltılır (`BiAppOptions` + host ortamı).
- Bilinen kodlar (kaynak): `deserialization_failed`, `unexpected_success_response`.

## 7. Loglama (ILogger)

- **`HttpClientService`** `ILogger<HttpClientService>` kullanır.
- Outbound çağrıda **yakalanan exception** → **`LogError`** (istisna + operasyon, URL kısaltılmış, isteğe bağlı `ServiceId`, **`Request=`** ile istek özeti — aşağıda).
- HTTP yanıtı başarısız (`!IsSuccessStatusCode`) ve/veya dönen **`ApiResponse.Success == false`** (ör. downstream `MessageSeverity.Error` mesajları) → tek bir **`LogError`** satırı; ayrıntı metni `ApiResponseLogSummary.Format` ile üretilir; URL logda kısaltılır; **`Request=`** ile istek özeti eklenir.
- **Başarısızlık loglarındaki `Request=`**: HTTP metodu, kısaltılmış URL ve varsa parametre sözlüğünün JSON serileştirmesi (`body=...`); toplam metin ve parçalar sabit üst sınırlarla kısaltılır (ör. gövde ~1536, URL ~1024, toplam özet ~2048 karakter — kod içi sabitler). Hassas veri içerebileceği için log erişimini ve retention’ı buna göre yönetin.
- **`GetServiceInfoAsync`** (`CallService` öncesi Configuration `GetService`) için de aynı **`LogError`** kuralı geçerlidir (HTTP veya `ApiResponse` başarısızlığında); istisna yine **`LogError`** ile; `Request=` içinde katalog `serviceId` bağlamı da yer alabilir.
- Başarılı tamamlanan istekler için **`LogInformation`** (süre + kısaltılmış URL; istek gövdesi burada loglanmaz).
- **Servis bilgisi (`GetServiceInfoAsync`)**: L1 (InMemory) → L2 (Redis) → Configuration `GetService`. Aynı servis için tek istek gider (anahtar başına semaphore); semaphore en fazla **10 sn** beklenir, `GetService` çağrısı **10 sn** zaman aşımıyla yapılır. Bekleme dolarsa ya da çağrı başarısız olursa süreç içinde tutulan **son bilinen `ServiceDto`** döner (uyarı logu); hiç yoksa `service_info_timeout` / çağrı hatası döner.
- Operasyon adları: `Get`, `Post`, `CallService`, `GetServiceInfoAsync`.

## 8. Gözlemlenebilirlik

- Önceki `ServiceCalledEvent` / `PublishServiceCalledEventAsync` yolu kaldırıldı; servisler arası çağrı izi için **`ILogger`** ve OpenTelemetry exporter’ları kullanılır.
- **Servis kimliği başlıkları**: `CallService` (SERVICE kaydı üzerinden yapılan iç çağrılar, `ExecuteInternalCallAsync`) isteğe `x-service-id` = SERVICE Id ve `x-microservice-id` = hedef mikroservis Id'si (`targetMicroserviceId` overload'u verildiyse o, yoksa `service.MicroserviceId`) ekler (`HeaderKeys.ServiceId` / `HeaderKeys.MicroserviceId`, `AddServiceIdentityHeaders`: önce siler sonra ekler). Hedef ms'teki `ServiceCallMetricsMiddleware` bunları Observability `SERVICE_CALL_METRIC.SERVICE_ID` / `MICROSERVICE_ID`'ye yazar. Dış (External) çağrılara bu başlıklar eklenmez. Gateway'den gelen isteklerde aynı başlıkları Gateway katalog eşleşmesiyle koyar (BiApp.Gateway `AGENTS.md`).
- **gRPC (MagicOnion)**: istemci `ForwardHeadersFilter` yalnız `accept-language` iletir; gRPC çağrıları servis kimliği taşımaz, metrik satırlarında `SERVICE_ID` boş kalır (path = `/<Servis>/<Metot>`). Sunucu tarafında `GlobalApiResponseFilter`, dönen `ApiResponse` başarısızsa (veya exception `ApiResponse`'a çevrildiyse) `HttpContextItemKeys.ApiResponseFailed` işaretini koyar; böylece gRPC status OK olsa da metrik `SUCCESS = false` olur.

## 9. AI ajanları için

`HttpClientService` veya `HttpClientsOptions` davranışı değiştiğinde bu dosya ve gerekirse `AGENTS.md` güncellenmelidir. Yeni servis anahtarı / domain eşlemesi eklerken `appsettings` içindeki `HttpClientsOptions:Domains` ile Configuration’daki servis URL’lerinin tutarlı olduğundan emin olun.

