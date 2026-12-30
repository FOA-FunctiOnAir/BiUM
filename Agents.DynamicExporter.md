# Agents.DynamicExporter.md — Dynamic Export (BiUM)

BiUM içinde kullanıcıya ait **asenkron dışa aktarma** işleri (xlsx, csv, pdf, docx). Kaynak veri iki yoldan gelir: katalog servis URL'lerinden sayfalı HTTP GET (ekran listeleri) ya da ms içinde kayıtlı bir **dışa aktarma kaynağı** (`IDynamicExportSource`, §3a — örn. AiAssistant BiBilen sohbet listeleri ve analiz raporları). Tablo şeması değişmedi; kaynak işleri mevcut `SOURCE_URL` / `SOURCE_PARAMETERS` alanlarını kullanır, diğer ms'lerin çalışması etkilenmez.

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
- `DynamicExportExcelWriter`: OpenXML streaming xlsx; `ExtractRowsFromApiResponse` `value` dizisini okur. HTTP yolunda `xlsx` çıktısı eskisiyle bayt bayt aynıdır (`WriteRows`); `csv` / `pdf` / `docx` istenirse satırlar `DynamicExportDocument.FromRows` ile tek tabloluk belgeye çevrilip §3b yazıcılarıyla yazılır (`pdf` / `docx` için en fazla `MaxDocumentRows` satır, kalanı kesilir).
- **Tarih hücreleri**: `WriteRows(rows, timeZone)` ISO tarih-saat metinlerini (`yyyy-MM-ddTHH:mm[:ss[.f]]` + isteğe bağlı `Z` / ofset; ofsetsiz değer UTC sayılır) ve `DateTime` / `DateTimeOffset` değerlerini kullanıcı saat diliminde gerçek Excel tarih hücresi (OADate, yerleşik biçim 22) olarak, `yyyy-MM-dd` metinlerini ve `DateOnly` değerlerini tarih hücresi (yerleşik biçim 14) olarak yazar; biçim Excel'in yerel ayarına göre gösterilir. Diğer değerler metin kalır. Worker saat dilimini `UserTimeZone.Current`'tan, yoksa `UserTimeZone.DefaultTimeZoneId` (`Europe/Istanbul`) ile alır; istek kaydında kullanıcı dilimi saklanmaz (kullanıcı bazlı dilim gelince istek kaydına eklenmeli).

## 3a. Dışa aktarma kaynakları (`IDynamicExportSource`)

- Bir ms, verisini HTTP yerine kendi kodundan üretmek için `IDynamicExportSource` yazar: `Key`, `BuildAsync(context, ct)` → `DynamicExportDocument`, isteğe bağlı `CompletedAsync(context, succeeded, error, ct)` (son durum kaydedildikten sonra, yalnız Ready / Failed için; hata loglanır, işi bozmaz). Kayıt: `services.AddDynamicExportSource<TSource>()` (scoped, `TryAddEnumerable`).
- Kuyruğa alma: `IDynamicExporterService.QueueSourceExportAsync(QueueSourceExportCommand)` (`SourceKey`, `Name`, `Format`, `Payload`, opsiyonel `ApplicationId` / `TenantId`); `CorrelationContext.User` zorunlu (`export_user_required`), kayıt unit-of-work runner ile yazılır. Kayıtta `SOURCE_URL = "source:<key>"` (`DynamicExportSources.Prefix` / `Url`), `SOURCE_PARAMETERS` = payload `BiAppOptions.EncryptionKey` ile şifreli (`EncryptionHelper.Encrypt`; anahtar yoksa payload'lı talep kaydedilmez, `export_encryption_key_required`), `FORMAT` normalize edilir. Worker payload'ı çözerek context'e verir; çözülemezse `Payload = null` (kaynak geçersiz talep hatası verir). `GetExportRequest` / `GetExportRequests` `source:` kayıtlarında `SourceParameters`'ı boş döner. Görünürlük ve indirme HTTP işleriyle aynıdır (CreatedBy + TenantId + ApplicationId); kullanıcı dosyayı **Dışa Aktarma İşlemleri** ekranından (`manage-dynamic-exports`) ilgili ms seçiliyken indirir.
- `SaveExportRequest` `source:` ile başlayan URL'leri reddeder (`export_source_not_allowed`): istemci kaynak işi açamaz.
- Worker `source:` işlerini `ProcessSourceExportAsync` ile işler: kaynak bulunamazsa `export_source_not_found`; `DynamicExportSourceContext` (`RequestId`, `Name`, `Format`, `Payload`, `TenantId`, `ApplicationId`, `UserId` = `CreatedBy`, `MaxRows` — belge biçimlerinde `min(MaxExportRows, MaxDocumentRows)`, `KeepAliveAsync` = claim heartbeat; uzun işlerde sayfa aralarında çağrılmalı). Claim başka poda geçtiyse `DynamicExportClaimLostException` ile iş bırakılır. Kaynak `DynamicExportSourceException(messageCode)` fırlatırsa kod `ERROR_MESSAGE`'a yazılır ve iş `Failed` olur (tekrar denenmez).
- Kullanıcı erişim belirteci arka planda yoktur: kaynak yetki / kapsam bilgisini kuyruğa alırken payload'a koymalı ve `BuildAsync`'te payload'daki tenant / app / kullanıcıyı context ile karşılaştırmalıdır.

## 3a-1. Hata mesajları

- `ERROR_MESSAGE` mesaj kodu ise (`[a-z0-9_]`, en çok 100 karakter) `GetExportRequest` / `GetExportRequests` onu kullanıcının dilindeki çeviriyle döner (`ITranslationService.GetValueAsync`, istek başına kod önbelleği); çeviri yoksa kod, kod değilse (HTTP kaynak hatası) metin olduğu gibi kalır.
- BiUM kodları `BiUMTranslationSeedData`'da 11 dilde (her ms `SyncDatabase` ile yazar): `export_timeout`, `export_user_required`, `export_source_not_allowed`, `export_source_not_found`, `export_format_not_supported`, `export_encryption_key_required`. Kaynakların kendi kodları (ör. AiAssistant `export_no_permission`) o ms'in çeviri kayıtlarına eklenir.

## 3b. Belge modeli ve yazıcılar

- `DynamicExportDocument`: `Title`, `Culture` (varsayılan `tr-TR`), `TimeZoneId`, `Blocks` (`Heading`, `Paragraph`, `Note`, `Metrics`, `Table`, `Chart` — bar / line), `RowCount`, `SourceTotalCount`, `Truncated`; `IsSingleTable`, `FromRows`. Sütun türleri `DynamicExportValueKind` (metin, tam sayı, ondalık, tarih, tarih-saat, mantıksal); UTC `DateTime` değerleri belge saat dilimine çevrilir (`DynamicExportValues.ToLocal`, belirtilmezse worker dilimi).
- `IDynamicExportWriter` / `DynamicExportWriters.Find(format, sp)`; biçimler `DynamicExportFormats` (`xlsx`, `csv`, `pdf`, `docx`; `IsDocument` = pdf / docx). Desteklenmeyen biçim `export_format_not_supported`.
  - `DynamicExportXlsxWriter`: OpenXML SAX; tek tabloda dondurulmuş başlık + sütun genişliği, diğer belgeler tek sayfada başlık / metin / metrik / tablo olarak sıralanır, grafik tablo olarak yazılır.
  - `DynamicExportCsvWriter`: `;` ayraç, UTF-8 BOM, yalnız tablolar.
  - `DynamicExportPdfWriter`: `DynamicExportHtmlRenderer` (HTML + satır içi SVG grafik, `DynamicExportSvgChart`) → `IFileService.HtmlToPdf` (wkhtmltopdf). Yalnız `IFileService` kayıtlıysa (`AddFileServices`) bulunur; imajda wkhtmltopdf kurulu olmalıdır.
  - `DynamicExportDocxWriter`: OpenXML Word; grafik █ çubuklu tablo olarak yazılır.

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
| `MaxDocumentRows` | 5_000 (pdf / docx en fazla satır; kaynak işlerinde `MaxRows` sınırı) |
| `ExportStoragePath` | null (bellek içi `Content`) |

## 5. DI

`ConfigureSpecializedServices`: `IDynamicExporterService`, `DynamicExportBiUMBackgroundJob`, `BiUMBackgroundJobHost`, `DynamicExporterOptions`.

## 6. Kod konumları

- API: `DynamicExporterService.Api.cs`
- Worker: `DynamicExporterService.Worker.cs`, `DynamicExportBiUMBackgroundJob`, `BiUMBackgroundJobHost`
- Excel: `DynamicExportExcelWriter.cs` (HTTP xlsx), `DynamicExportXlsxWriter.cs` (belge xlsx)
- Belge / yazıcılar: `DynamicExportDocument.cs`, `DynamicExportWriters.cs`, `DynamicExportCsvWriter.cs`, `DynamicExportHtmlRenderer.cs` (+ `DynamicExportPdfWriter`), `DynamicExportSvgChart.cs`, `DynamicExportDocxWriter.cs`
- Kaynaklar: `IDynamicExportSource.cs` (`DynamicExportSources`, `QueueSourceExportCommand`, istisnalar)
- Controller: `DynamicExporterController.cs`
