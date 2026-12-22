# Agents.DynamicExporter.md — Dynamic Export (BiUM)

BiUM içinde kullanıcıya ait **asenkron Excel dışa aktarma** işleri. Kaynak veri, katalog servis URL'lerinden sayfalı HTTP GET ile çekilir.

## 1. Varlıklar

- **`DomainDynamicExportRequest`** (`__DYNAMIC_EXPORT_REQUEST`, `TenantBaseEntity`): `ApplicationId`, `Name`, `Status`, …, `ClaimedAt` (`CLAIMED_AT`), `ClaimedBy` (`CLAIMED_BY`), `AttemptCount` (`ATTEMPT_COUNT`) — `TenantId`, `CorrelationId`, `CreatedBy` insert'te interceptor ile doldurulur; serviste yalnızca domain alanları set edilir.
- **`DomainDynamicExportFile`**: `ExportRequestId` FK, `Content` (byte[]) veya `StoragePath`

Durum parametreleri: `Ids.Parameter.DynamicExportRequestStatus` (Pending, Processing, Ready, Failed, Expired). Parametre ve değer GUID'leri platform kataloğunda tanımlanır; repo seed kullanılmaz — tanım sonrası `Ids.Parameter` ile hizalanır.

## 2. HTTP yüzeyi

`DynamicExporterController` (`[BiUMBaseRoute]`):

| Action | Açıklama |
|--------|----------|
| `SaveExportRequest` | `[FromBody] SaveExportRequestCommand` — yeni iş (Pending); **`CorrelationContext.User` zorunlu** |
| `GetExportRequest` | `[FromQuery] GetExportRequestQuery` (`BaseQueryDto`, `Id`) |
| `GetExportRequests` | `[FromQuery] GetExportRequestsQuery` (`BasePaginatedQueryDto`, opsiyonel `StatusId`) |
| `DeleteExportRequest` | `[FromBody] DeleteExportRequestCommand` (`BaseCommandDto`, `Id`) |
| `Download` | `[FromQuery] DownloadExportRequestQuery` — `ApiResponse<ExportDto>` (`Name`, `MimeType`, base64 `Content`); BiDynamic **Export** actionType ile uyumlu |

Görünürlük: `CreatedBy == CorrelationContext.User.Id` **ve** `TenantId == CorrelationContext.TenantId` **ve** `ApplicationId == CorrelationContext.ApplicationId` (`GetExportRequest`, `GetExportRequests`, `Download`, `DeleteExportRequest`).

**BiDynamic Export actionType:** `operationType = Export` (31) ile tanımlanan aksiyonlar GET çağrısı yapar ve yanıtta `ApiResponse<ExportDto>` bekler (`success`, `value.name`, `value.mimeType`, `value.content` base64). İstemci `downloadFile(value)` ile dosyayı indirir. Örnek servis URL: `api/base/DynamicExporter/Download`; `requestMapping` ile satır `id` → query `id` eşlenir (Coach `DownloadResourceUploadTemplate` ile aynı sözleşme).

## 3. Arka plan işleme

- `BiUMBackgroundJobHost` (`IHostedService`): kayıtlı `IBiUMBackgroundJob` örneklerini periyodik çalıştırır
- `DynamicExportBiUMBackgroundJob` (varsayılan aralık ~10 sn): `ProcessPendingExportsAsync`, `ExpireOldExportsAsync`
- `DynamicExportBackgroundService` sınıfı kodda duruyor ama kayıtlı değil (çalışmaz); işler `BiUMBackgroundJobHost` üzerinden çalışır
- **Claim (birden fazla pod)**: bekleyen kayıtlar Id listesi olarak okunur, her biri atomik `UPDATE … SET STATUS=Processing, CLAIMED_AT, CLAIMED_BY (pod adı), ATTEMPT_COUNT+1 WHERE ID=@id AND STATUS=Pending` ile alınır (`ExecuteUpdateAsync`; InMemory sağlayıcıda izlenen entity ile); 1 satır güncelleyen pod işler. İşlerken en fazla dakikada bir `CLAIMED_AT` yenilenir (heartbeat); claim başka poda geçtiyse iş sessizce bırakılır.
- **Takılan işler**: `CLAIMED_AT` `StaleClaimMinutes` (15) dakikadan eski `Processing` kayıtlar her turda `Pending`'e döner; `ATTEMPT_COUNT >= MaxAttempts` (3) ise `Failed` + `export_timeout`. Pod kapanırken iptal edilen iş `Pending`'e döner (deneme sayılmaz). Son durum `CancellationToken.None` ile kaydedilir.
- `DynamicExporterService.Worker`: kaynak URL'den `pageStart`/`pageSize` ile sayfalar (`IHttpClientsService.GetContent` — ham JSON; typed `PaginatedApiResponse` deserialize yok); döngü `totalCount` dolana kadar devam eder (`pageStart` her sayfada alınan satır sayısı kadar artar); `MaxExportRows`, `MaxFetchPages`, `TotalJobTimeoutMinutes`
- **`SaveExportRequest.sourceParameters`**: yalnızca kaynak list API'sinin query parametreleri (BiDynamic `requestMapping` + opsiyonel `q`). `microserviceId`, `dataTableInstance`, `pageStart`, `pageSize` kayda yazılmaz; routing için `sourceMicroserviceId` kullanılır. Worker filtreleri GET query string'e taşır (`componentType`, `q`, …); select alanı `{ id }` object ise scalar `id` olarak normalize edilir.
- `DynamicExportExcelWriter`: OpenXML streaming xlsx; `ExtractRowsFromApiResponse` `value` dizisini okur
- **Tarih hücreleri**: `WriteRows(rows, timeZone)` ISO tarih-saat metinlerini (`yyyy-MM-ddTHH:mm[:ss[.f]]` + isteğe bağlı `Z` / ofset; ofsetsiz değer UTC sayılır) ve `DateTime` / `DateTimeOffset` değerlerini kullanıcı saat diliminde gerçek Excel tarih hücresi (OADate, yerleşik biçim 22) olarak, `yyyy-MM-dd` metinlerini ve `DateOnly` değerlerini tarih hücresi (yerleşik biçim 14) olarak yazar; biçim Excel'in yerel ayarına göre gösterilir. Diğer değerler metin kalır. Worker saat dilimini `UserTimeZone.Current`'tan, yoksa `UserTimeZone.DefaultTimeZoneId` (`Europe/Istanbul`) ile alır; istek kaydında kullanıcı dilimi saklanmaz (kullanıcı bazlı dilim gelince istek kaydına eklenmeli).

## 4. Yapılandırma (`DynamicExporterOptions`)

`appsettings` bölümü: `DynamicExporterOptions`

| Alan | Varsayılan |
|------|------------|
| `FetchPageSize` | 2000 |
| `MaxExportRows` | 1_000_000 |
| `MaxFetchPages` | 500 |
| `TotalJobTimeoutMinutes` | 60 (tüm export job; sayfa başına ayrı timeout yok — HTTP istemcisi varsayılan ~5 dk) |
| `StaleClaimMinutes` | 15 (heartbeat yenilenmeyen `Processing` kaydı bu süreden sonra yeniden kuyruğa) |
| `MaxAttempts` | 3 (aşılınca `Failed` + `export_timeout`) |
| `TtlDays` | 3 |
| `SmallExportRowThreshold` | 50_000 |
| `ExportStoragePath` | null (bellek içi `Content`) |

## 5. DI

`ConfigureSpecializedServices`: `IDynamicExporterService`, `DynamicExportBiUMBackgroundJob`, `BiUMBackgroundJobHost`, `DynamicExporterOptions`.

## 6. Kod konumları

- API: `DynamicExporterService.Api.cs`
- Worker: `DynamicExporterService.Worker.cs`, `DynamicExportBiUMBackgroundJob`, `BiUMBackgroundJobHost`
- Excel: `DynamicExportExcelWriter.cs`
- Controller: `DynamicExporterController.cs`
