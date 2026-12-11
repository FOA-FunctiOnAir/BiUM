# Agents.Compensation.md — Telafi (compensation) oturumu (BiUM)

Bu belge, dağıtık senaryolarda **telafi oturumu** (`CompensationSessionId`), anlık görüntüler (`DomainCompensationSnapshot`) ve diğer mikroservislerde **commit/rollback** sonlandırmasını özetler.

## 1. İstek işlemi ve veritabanı işlemi

- **`RequestTransactionMiddleware`** (`BiUM.Specialized/Middlewares/RequestTransactionMiddleware.cs`): Scoped `IDbContext` için `IExecutionStrategy.ExecuteAsync` içinde pipeline çalışır (transaction `LazyTransactionBeginInterceptor` ile ilk `SaveChanges`'te lazy açılır) → başarılıysa commit, hata varsa rollback. EF `EnableRetryOnFailure` ile uyumludur.
- Salt-okuma istekleri bu sarmalayıcıdan hariç tutulur; ayrıntılar: [Agents.RequestPipeline.md](Agents.RequestPipeline.md).
- Başarısız **`ApiResponse`** (HTTP 200 + `Success == false`) durumunda **`ApiResponseTransactionRollbackFilter`**, `HttpContext.Items`'a bir rollback bayrağı bırakır (exception fırlatmadan); `RequestTransactionMiddleware` bunu görüp transaction'ı geri alır, response normal akışında değişmeden yazılır.

## 2. Olay tabanlı sonlandırma (RabbitMQ)

Ana (orkestrasyon) API, yerelde `CommitSessionAsync` / `RollbackSessionAsync` çalıştırdıktan sonra **`CompensationSessionFinalized`** olayını yayınlar. Diğer mikroservisler aynı `CompensationSessionId` ile bu olayı tüketip kendi veritabanlarında aynı işlemi uygular.

| Öğe | Konum |
|-----|--------|
| Olay | `BiUM.Core/MessageBroker/Events/CompensationSessionFinalizedEvent.cs` — `CompensationSessionId`, `Success` (true = commit, false = rollback) |
| Yayınlama | `ICompensationSessionFinalizedPublisher` / `CompensationSessionFinalizedPublisher` (`BiUM.Infrastructure`) — `IRabbitMQClient.PublishAsync` |
| Tüketim | `CompensationSessionFinalizedHandler` (`BiUM.Specialized`) — `IEventHandler<CompensationSessionFinalizedEvent>`; `CommitSessionAsync` veya `RollbackSessionAsync` |

HTTP `POST /Compensation/commit|rollback` **yoktur**. Acil durum veya yeniden deneme için aynı olay mesajını broker üzerinden yeniden yayınlamak gerekir.

## 3. `ICompensationService`

- Arayüz: `BiUM.Specialized/Services/Compensation/ICompensationService.cs` — `CommitSessionAsync`, `RollbackSessionAsync`.
- Uygulama: `CompensationService.cs` — `IDbContext` **`BaseDbContext`** olmalı (aksi halde ctor hata verir).
- **EF varlıkları**: `EntityClrTypeName` dolu anlık görüntüler; `ICompensatableEntity` için `CStatus` güncellenir.
- **Dinamik CRUD**: `ApplicationId`, `SnapshotTableName`, `OperationType`, `OldDataJson` ile PostgreSQL / MSSQL için şema `t_{app16}_{tenant16}` kuralına göre çözülür (`ResolveSchema`).
- **`Databases:Default:Type`** yapılandırması: `CommitCrudRowAsync` / `RollbackCrudSnapshotAsync` için; varsayılan mantık kaynakta PostgreSQL.

Yerel commit/rollback yalnızca **Pending** anlık görüntü satırlarında işlem yapar. Her satır önce atomik olarak **sahiplenilir** (`UPDATE … SET STATE = Committed|RolledBack WHERE ID = … AND STATE = Pending`); etkilenen satır yoksa (aynı oturumu eşzamanlı işleyen başka çağrı, örn. `CompensatableApiActionFilter` yerel commit'i ile kendi yayınladığı olayın tüketimi veya RabbitMQ yeniden teslimi) satır atlanır. Sahiplenme, varlık güncellemesi, kancalar ve `SaveChanges` tek DB transaction'ında çalışır (mevcut transaction varsa ona katılır, yoksa execution strategy içinde kendi transaction'ını açar).

### 3.1 Commit/rollback kancası (`ICompensationCommitHook<TEntity>`)

- Arayüz: `BiUM.Core/Compensation/ICompensationCommitHook.cs` — `OnCommittingAsync` / `OnRollingBackAsync`, parametre `IReadOnlyList<CompensationHookEntry<TEntity>>` (`Entity`, `OperationType`: Insert/Update/Delete; aynı varlığın birden çok snapshot'ı tek girişe indirilir, Insert > Delete > Update önceliği).
- Kayıt: `services.AddCompensationCommitHook<TEntity, THook>()` (`Microsoft.Extensions.DependencyInjection`, `BiUM.Specialized/Extensions/CompensationCommitHookServiceCollectionExtensions.cs`); içeride `ICompensationCommitHookDispatcher` üzerinden `CompensationService`'e bağlanır.
- Çağrı anı: commit'te sahiplenilen satırlar için varlıklar `CStatus = Committed` yapılmadan önce; rollback'te varlıklar eski hâline döndürülmeden önce (Delete snapshot'ları rollback kancasına gelmez). Kanca aynı transaction'da çalışır; kanca hata verirse sahiplenme dahil her şey geri alınır ve olay yeniden denendiğinde tekrar işlenir.
- Kullanım: oturum içinde "beklemede" yazılan kayıtların toplam/aggregate etkisini (ör. hesap bakiyesi, mizan) yalnızca commit anında, fark (`+=`/`-=`) olarak uygulamak. Aggregate satırları (`Account` gibi) telafi kapsamına alınmamalı; aksi halde açık oturum boyunca aynı satıra yazan diğer oturumlar `compensation_session_conflict` alır.

## 4. Ana orkestrasyon API (`CompensatableApi`)

**`CompensatableApiActionFilter`** (`BiUM.Specialized/Common/API/CompensatableApiActionFilter.cs`) `ConfigureSpecializedServices` içinde MVC filtreleri olarak **global** eklenir (`ApplicationExtensions.Services.cs`).

- **`[CompensatableApi]`** (`CompensatableApiAttribute`): Controller veya action üzerinde olmalıdır; **yalnızca** bu işaretli uçlar ana telafi API’si olarak oturum açıp sonlandırıp olayı yayınlar. İşaretsiz uçlar filtreden erken çıkar (downstream çağrılar gelen `CompensationSessionId` ile normal işler).
- İşaretli uçta, **`CrudController`** üzerinde `SaveAsync`, `SavePartialAsync`, `DeleteAsync` ve rota `code` için `ICrudService.IsCrudMutationCompensatibleByCodeAsync` true ise ve gelen istekte **`CompensationSessionId` yoksa**, yeni oturum: `CorrelationContext.WithCompensationSessionId` ve aksiyon sonunda yerel commit/rollback + olay (**`localOrchestration`**).
- Aynı işaret altında, yukarıdaki CRUD mutasyonu koşulu sağlanmazsa ve gelen **`CompensationSessionId` boşsa**, yine yeni oturum atanır ve **`ICorrelationContextAccessor`** güncellenir; bu uçlarda aksiyon sonunda otomatik commit/rollback **yapılmaz** (sadece outbound HTTP ve EF telafi yolu güncel oturumu kullanır).
- Aksiyon sonrası (yalnızca **`localOrchestration`** true iken): başarısız sonuç veya exception → **`RollbackSessionAsync`** + **`PublishAsync(..., success: false)`**; başarı → **`CommitSessionAsync`** + **`PublishAsync(..., success: true)`**.

## 5. Bağlam yayılımı

- **`CorrelationContext.CompensationSessionId`**: zincirde taşınması için HTTP’de `x-correlation-context` (ve RabbitMQ header’ları) kullanılır.
- **Outbound HTTP / gRPC** (`HttpClientService`, `CorrelationContextFilter`): gelen ham header yalnız accessor bağlamı değişmediyse aynen iletilir; bağlam değiştiyse (ör. BPMN instance oturumunu `WithCompensationSessionId` ile ekledi) header accessor’dan üretilir. Böylece BPMN oturumundan yapılan tüm çağrılar o oturumla gider ve hedef ms’te compensatable tablolar `[CompensatableApi]` olmadan da snapshot alır (`[CompensatableApi]` yalnız doğrudan ekran→API çağrıları içindir). Ayrıntı: [Agents.HttpClientService.md](Agents.HttpClientService.md) §4.
- Ayrıntı: [Agents.CorrelationContext.md](Agents.CorrelationContext.md), [Agents.HttpClientService.md](Agents.HttpClientService.md) § Correlation.

## 6. İlgili kod konumları

- Middleware politikaları: `RequestTransactionMiddlewarePolicies.cs`
- Rollback sinyali: `ApiResponseTransactionRollbackFilter.cs` (`HttpContext.Items[RollbackRequestedKey]`; sınıf ve sabit public — ms kodu hata mesajı eklemeden `HttpContext.Items[ApiResponseTransactionRollbackFilter.RollbackRequestedKey] = true` ile rollback isteyebilir)
- Kancalar: `ICompensationCommitHook.cs`, `CompensationCommitHookDispatcher.cs`, `CompensationCommitHookServiceCollectionExtensions.cs`
- Olay yayını: `RabbitMQClient` içinde `CompensationSessionFinalizedEvent` fanout yolu

## 7. AI ajanları için

Telafi anlık görüntü şeması, `C_STATUS` anlamları veya olay sözleşmesi değişirse bu dosya ve [Agents.Crud.md](Agents.Crud.md) güncellenmelidir.
