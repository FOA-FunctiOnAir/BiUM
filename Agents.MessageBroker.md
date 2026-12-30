# Agents.MessageBroker.md — RabbitMQ istemcisi (BiUM)

Bu belge, **`IRabbitMQClient`** uygulamasının yayın–tüketim davranışını, **`RabbitMQClient`** (`BiUM.Infrastructure`) içindeki dallarla hizalı olarak özetler.

## 1. Arayüz ve konfigürasyon

- **`IRabbitMQClient`**: `BiUM.Core/MessageBroker/RabbitMQ/IRabbitMQClient.cs`
- Uygulama: **`RabbitMQClient`** — `BiUM.Infrastructure/Services/MessageBroker/RabbitMQ/RabbitMQClient.cs` (`internal sealed`)
- **Konfigürasyon**: Kök anahtar **`RabbitMQOptions`** (sınıf adı **`RabbitMqOptions`**). Zorunlu **`RabbitMQOptions:Default`** bölümü: `Enable` true ve `Hostname` dolu olmalı; BiUM başlangıçta doğrular. İkinci bir broker için `RabbitMQOptions:<ChildKey>` + `services.AddBiUMRabbitMqClients(configuration, "<ChildKey>")`; `Enable` false ise bu isim için DI kaydı yapılmaz. Tüketimde ana uygulama **`IRabbitMQClient`** (varsayılan), ek profil için **`[FromKeyedServices("<ChildKey>")] IRabbitMQClient`**.

Etkinlik: ilgili profilde **`RabbitMqOptions.Enable`** false ise `PublishAsync` no-op döner.

## 2. Serileştirme ve içerik türü

- Olay gövdesi: **`IRabbitMQSerializer`** (MemoryPack tabanlı kullanım; içerik tipi varsayılan **`application/x-memorypack`**, kodlama **`brotli`**).
- **`IBaseEvent`** türevleri; `EventAttribute` ile exchange / dallanma bilgisi.
- **Zorunlu**: her somut `[Event]` sınıfı ayrıca **`[MemoryPackable]`** ve **`partial`** olmalı. `BaseEvent` kendisi `[MemoryPackable] partial` ama ara sınıflar **`BaseEntityEvent`/`TenantBaseEntityEvent` DEĞİL** — bu yüzden inherit etmek yetmez, her somut tip kendi formatter'ını üretmeli. Eksikse `PublishAsync`/`SavedChangesAsync` sırasında `System.InvalidOperationException: Type implements IMemoryPackFormatterRegister but can not found RegisterFormatter` hatası alınır (bkz. Bölüm 3 örnekleri).

## 3. Üç seçenek: `PublishAsync` + `StartConsumingAsync`

Üç seçenek, kodda sırayla **boş `Exchange`**, **dol `Exchange ≠ BiApp.Domain`**, **dol `Exchange = BiApp.Domain`** koşullarına karşılık gelir. **`BiAppOptions.Domain`** route kimliği ile aynı kabul edilir; **karşılaştırmalar** `ToLowerInvariant` / `OrdinalIgnoreCase` kullanır.

| Seçenek | Tip üzerinde `Event` | Yayın (`PublishAsync`, genel) | Tüketim (`StartConsumingAsync`) |
|--------|----------------------|-------------------------------|----------------------------------|
| **1** | **`[Event]`**, `Exchange` boş veya whitespace | **`fanout`** exchange **`{publisherDomain}.{event_snake}`** (`publisherDomain` = o anki `BiApp.Domain` küçültülmüş); prefix varsaysa uygulanır. | **Aynı fanout’a** bağlanır; kalıcı kuyruk **`{subscriberDomain}.{publisherIdentity}.{event_snake}`**. **Kendi yayınını dinleyen** serviste **`publisherIdentity` = `subscriberDomain`** (`test.test.event` gibi). Başka MS bu yayına girerken seçenek **2** kullanır. |
| **2** | **`[Event(Exchange = "x")]`, `x` ≠ çalışan `BiApp.Domain`** | Seçenek **1** veya yayın kodunun açtığı bir **fanout** ile uyum beklenir: dinleyicide **`x` küçük harfe normalize** (`x_normalized`). | **`fanout`** **`{x_normalized}.{event_snake}`**; kuyruk **`{subscriberDomain}.{x_normalized}.{event_snake}`**. Çok mikroservis aynı fanout’a ayrı kuyruklarla bağlanır → mesajdan **servis başına bir kuyruk kopyası**. |
| **3** | **`[Event(Exchange = "x")]`, `x` = çalışan `BiApp.Domain`** | **`direct`** exchange adı **`x`** (çoğunlukla küçültülmüş hub adı kullanılmalı); **`routingKey = {x}.{event_snake}`** (yayındaki ilk segment olarak `Exchange` dizgesi olduğu gibi kullanılabilir — tutarlılık için `x` sürekli küçük harf). | **`direct`** `subscriberDomain` exchange; **`routingKey = {subscriberDomain}.{event_snake}`**; kuyruk **`{subscriberDomain}.{event_snake}`**. Birçok yayımcı **aynı hub’a** yayınlar; tek (veya aynı kuyruğu paylaşan pod’lar arasında **yarışan**) tüketim bandı. |

**Kavram eşlemesi (eski 1→N / M→1 sözlüğü):** **Seçenek 1** yayını ≈ tek kimlikten yayın (**1→N** dinleyicide); **Seçenek 3** ≈ **çok yayımcı · tek mantıklı hub tüketicisi** (**M→1**); iki hub arası “yalnızca bir başka MS hedeflenir” sözleşmeleri yine hub üzerinden **Seçenek 3** ile yazılır. **Fanout’a geniş yayınlar** (**M→N** ama çekirdekte doğrudan hub değil) → yayın kodu fanout seçer (**Seçenek 2** ile eşlenen adres); örnek olarak **`CompensationSessionFinalizedEvent`**: `PublishAsync` bu tip için **`PublishCompensationSessionFinalizedFanoutAsync`** ile **Seçenek 3 doğrudan dalına hiç düşmez** (`Event` içinde `Exchange = "compensation"` yazsa bile).

> **Broker gerçekliği:** Çok mikroservisin “aynı olayı dinlemesi” AMQP dilinde çoğunlukla **aynı exchange’e bağlı ayrı kuyruklardan birer kopya** alınmasıdır; kodda bağ adları yukarıdaki kalıplara uygun tanımlanır.

### 3.1. Seçenek 1 — örnek

```csharp
[Event]
[MemoryPackable]
public partial class InvoiceGeneratedEvent : BaseEvent
{
    public required Guid InvoiceId { get; set; }
}
```

### 3.2. Seçenek 2 — örnek (başka domain fanout yayınına abone mikroservis)

```csharp
[Event(Exchange = "configuration")]
[MemoryPackable]
public partial class UserPermissionsChangedEvent : BaseEvent
{
    public Guid ApplicationId { get; set; }
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
}
```

> **Uyum:** Hub **Seçenek 3 (direct)** ile yayınlanan bir ileti, fanout bekleyen Seçenek **2** tüketicisiyle **aynı fizik adresi paylaşmaz**. Yayın atan taraf multicast istiyorsa **Seçenek 1** (`[Event]` boş Configuration domain’inden) ile fanout’a basılmalıdır; sonra diğer servislerde Seçenek **2** tutarlı çalışır.

### 3.3. Seçenek 3 — örnekler (hub doğrudan; çok yayımcı → tek iş bandı veya iki uçlu sözleşme)

Çok mikroservis yayınlar, tek merkezi tüketiciler:

```csharp
[Event(Exchange = "audit")]
[MemoryPackable]
public partial class AuditLogEvent : BaseEvent
{
    public string ServiceName { get; set; } = string.Empty;
    public Guid UserId { get; set; }
}

[Event(Exchange = "observability")]
[MemoryPackable]
public partial class ServiceCalledEvent : BaseEvent
{
    public string? ServiceName { get; set; }
    public string? Endpoint { get; set; }
    public long ExecutionTimeMs { get; set; }
}
```

Hub’lı hedefe yönlendirmiş teslim:

```csharp
namespace BiApp.Orders.Application.Contract.Events;

[Event(Exchange = "fulfillment")]
[MemoryPackable]
public partial class ShipOrderRequestedEvent : BaseEvent
{
    public required Guid OrderId { get; set; }
}
```

Fulfillment mikroservisinde aynı tip (duplicate veya paylaşılan paket); **`BiApp.Domain` küçültülmüş olarak `fulfillment`** ile Seçenek **3** tüketicisi:

```csharp
namespace BiApp.Fulfillment.Application.External.Orders.Events;

[Event(Exchange = "fulfillment")]
[MemoryPackable]
public partial class ShipOrderRequestedEvent : BaseEvent
{
    public required Guid OrderId { get; set; }
}
```

Çok yayınlı geniş bildirim (örtük attribute; gerçek yol kodda fanout dallanması — `PublishAsync` özel işler):

```csharp
[Event(Exchange = "compensation")]
[MemoryPackable]
public partial class CompensationSessionFinalizedEvent : BaseEvent
{
    public required Guid CompensationSessionId { get; set; }
    public required bool Success { get; set; }
}
```

İş sırası ve yeniden teslim gereksinimleri DLX / retry parametreleriyle yönetilmelidir.

### 3.4. Paylaşılan yayın olayları (`Broadcast = true`)

Olay tipi BiUM.Core'da paylaşılıyor ve yayımcı ms'in kendisi de dahil **her** dinleyen ms'in bir kopya alması gerekiyorsa `[Event(Exchange = "<yayımcı domain>", Broadcast = true)]` kullanılır (ör. `LicenseChangedEvent`, `ResourceServiceMapChangedEvent`; bkz. [Agents.Licensing.md](Agents.Licensing.md) §7).

- **Yayın**: `PublishAsync` her zaman **fanout** `{exchange}.{event_snake}`'e basar (yayımcının `BiAppOptions.Domain`'i `Exchange` ile aynı olsa bile Seçenek 3 doğrudan yoluna düşmez).
- **Tüketim**: her ms (yayımcı dahil) Seçenek 2 gibi bağlanır: kuyruk `{subscriberDomain}.{exchange}.{event_snake}`. Bir ms'in pod'ları aynı kuyruğu paylaşır (mesaj ms başına bir pod'a gider).
- `PublishToDomainAsync` bu tiplerde kullanılmaz (`Exchange` dolu → `InvalidOperationException`).

```csharp
[Event(Exchange = "subscription", Broadcast = true)]
[MemoryPackable]
public partial class LicenseChangedEvent : BaseEvent
{
    public Guid HolderId { get; set; }
}
```

### 3.5. Aynı olay için birden çok handler

Bir ms'te aynı olay için birden fazla `IEventHandler<T>` varsa (ör. BiUM'un `LicenseCacheEventHandler`'ı + ms'in kendi handler'ı) tek kuyruk açılır ve her mesajda **hepsi** sırayla çalışır (`RabbitMQClient.DispatchToHandlersAsync`, aynı DI scope ve aynı unit of work). Biri hata verirse mesaj normal retry / DLX yoluna gider ve tekrarında hepsi yeniden çalışır; handler'lar idempotent olmalıdır. Eskiden yalnız son kaydedilen handler çalışıyordu. Toplu (`IBatchEventHandler<T>`) tüketimde değişiklik yoktur.

## 4. Yayın özeti (`PublishAsync`)

> Bölüm 3 seçenek tablosu bu sınıfla senkron tutulmalıdır; **özel tür dalları** güncellenirse burası ve birim testler güncellenir.

- **`CompensationSessionFinalizedEvent`**: genel doğrudan dala düşmez; **`PublishCompensationSessionFinalizedFanoutAsync`** (**fanout**).
- **`Exchange` boş (Seçenek 1 yayını):** **`fanout`** **`{publisherDomain}.{event_snake}`**.
- **`Broadcast = true` ve `Exchange` dolu:** **`fanout`** **`{exchange}.{event_snake}`** (§3.4).
- **`Exchange` dolu (Seçenek 3 doğrudan yol):** **`direct`** **`{exchange}`**, **`routingKey = {exchange}.{event_snake}`**.
- **`BasicProperties`**: kalıcı mesaj, `MessageId`, AMQP `CorrelationId` = `CorrelationContext.CorrelationId`, timestamp.
- **Header’lar:**
  - **`x-correlation-context`**: serileştirilmiş `CorrelationContext`.
  - **`x-bium-version`**, **`x-biapp-domain`** (`BiAppOptions.Domain`)

### 4.1. Hedef domain fanout yayını (`PublishToDomainAsync`)

Bazen çalışan süreç **`BiAppOptions.Domain`** dışında bir mikroservisin **kendi yayın kimliğiyle** yayın yapmalıdır (ör. Scheduler, hedef servisin `[Event]`’i boş olan olayına **aynı fanout adresini** yazmak için). **`PublishToDomainAsync(domain, message, …)`** şunu yapar:

- **`domain`**: **`Trim` + `ToLowerInvariant`**; `BiAppOptions.Domain` ile aynı sözleşme (çoğu serviste küçültülmış tek segment veya dotted çoklu segment).
- **Topoloji:** Seçenek **1** ile aynı: **`fanout`** exchange **`{domain}.{runtime_event_snake}`** (`message.GetType()`; türev sınıf adı).
- **`[Event]` `Exchange` dolu** olan türler için **`InvalidOperationException`** — bu yol **hub doğrudan (Seçenek 3)** veya **yabancı fanout (Seçenek 2)** mesajlarına uygulanmaz; **`PublishAsync`** kullanılmalıdır.
- **`CompensationSessionFinalizedEvent`**: **`PublishAsync`** ile aynı özel dallanma (**`PublishCompensationSessionFinalizedFanoutAsync`**); `domain` yok sayılır.
- **`BasicProperties`** ve header’lar (`x-biapp-domain` = gerçek yayıcı süreç) **`PublishAsync`** boş-exchange dalı ile uyumludur; yalnızca **exchange adı** hedef **`domain`** segmenti kullanılarak seçilir.

Hedef mikroserviste tüketim: ilgili event tipinde **`[Event]` boş**, **`StartConsumingAsync`** ile Seçenek **1** dinleyicisi (`{subscriberDomain}.{hedef_domain}.{event_snake}` kuyruk).

## 4.1.1. Commit sonrası yayın (`PublishAfterCommitAsync`, `AfterCommitEventScope`)

- **Compensation oturumu varsa** (`CorrelationContext.CompensationSessionId`): olay `__PENDING_EVENT` tablosuna yazılır, commit sonrası `ICompensationService.DispatchPendingEventsAsync` yayınlar (değişmedi).
- **Oturum yoksa ve ambient `AfterCommitEventScope.Current` varsa**: olay bellekteki kapsama eklenir; kapsamın sahibi commit sonrası yayınlar, rollback/hata olursa atar.
- **Kapsam yoksa**: anında yayın.
- Kapsamın sahipleri: `RequestTransactionMiddleware` (HTTP mutasyonları) ve `TransactionalUnitOfWorkRunner` (RabbitMQ handler, MagicOnion, seed). Kapsam `AsyncLocal` ile alt çağrılara akar; iç içe çağrıda (`BeginOwned()` → `null`) dış kapsam kullanılır. Yayın `AfterCommitEventDispatcher.FlushAsync` ile yapılır (hata loglanır, istek etkilenmez).
- `EntitySaveChangesInterceptor` standart entity olaylarını (`EntityEvent`, §4.3), `AuditLogEvent`'i ve `EntityChangesCommittedEvent`'i kapsam varsa kapsama bırakır; kapsam yoksa eskisi gibi `SavedChanges` anında yayınlar. Rollback edilen isteklerin olayları ve audit kayıtları artık yayınlanmaz.
- **Commit sonrası aksiyon**: `AfterCommitEventScope.RunAfterCommitAsync(Func<Task>)` kapsam varsa aksiyonu kuyruğa alır (`EnqueueAction` / `DrainActions`), yoksa hemen çalıştırır. `AfterCommitEventDispatcher.FlushAsync` olaylardan sonra aksiyonları çalıştırır (hata loglanır); rollback'te `Discard` aksiyonları da atar. Örnek: Bolt'a silme yazımı ([Agents.Bolt.md](Agents.Bolt.md) §2).
- Bellek kuyruğu kalıcı değildir: commit ile yayın arasında süreç düşerse olay kaybolur (knowledge senkronunda gece tam senkron bu boşluğu kapatır).
- **Kuyruğa girdiği andaki bağlam saklanır**: `AfterCommitEventScope.Enqueue(message, correlationContext)` olayı o anki `CorrelationContext` ile birlikte tutar (`AfterCommitEvent` kaydı, `DrainWithContext()`). `RabbitMQClient.PublishAfterCommitAsync` ambient bağlamı, `EntitySaveChangesInterceptor` `ICorrelationContextProvider.Get()` değerini verir. `AfterCommitEventDispatcher.FlushAsync(..., ICorrelationContextAccessor?)` her olayı kendi bağlamı içinde (`BeginScope`) yayınlar, sonra eski bağlamı geri yükler; bağlamı olmayan olay commit anındaki ambient bağlamla gider. Böylece `BeginTenantScope` ile firma değiştirilen döngülerde (ör. zamanlanmış iş tüm firmaları gezer) olaylar commit sonrası yayınlansa da doğru firmayla gider. `TransactionalUnitOfWorkRunner` ve `RequestTransactionMiddleware` accessor'ı geçirir.

## 4.1.2. `EntityChangesCommittedEvent`

- `[Event(Exchange = "aiassistant")]` (Seçenek 3, tüketici AiAssistant). Commit edilen transaction başına **tek** mesaj: `Domain` (`BiAppOptions.Domain`), `TenantId`, `Changes[{ Table, Operation (Created/Updated/Deleted), Ids[] }]`. Tablo adı EF metadata'sından (`GetTableName()`); soft delete `Deleted` olarak gelir. Çeviri tabloları (`ITranslationBaseEntity`, ör. `FIELD_TRANSLATION`) her zaman `Updated` ve **`Ids` = ana kaydın `RECORD_ID`'si** ile gelir (çevirinin kendi Id'si değil).
- Yapılandırma: `EntityChangeEvents:Enable` (varsayılan `true`), `EntityChangeEvents:ExcludedTables` (yüksek frekanslı tablolar). `__PENDING_EVENT` her zaman hariç.
- EF dışı yazımlar (`INativeDatabase`, SQL script) olay üretmez.
- `EntityChangesSuppressionScope` (`BiUM.Core.MessageBroker`, AsyncLocal): açıkken `EntitySaveChangesInterceptor` değişiklik toplamaz, mesaj yayınlanmaz. Yalnız Bolt `EqualizeAsync` sırasında açılır.

## 4.3. Standart entity olayları (`EntityEvent`)

Her `BaseEntity` / `TenantBaseEntity` için Created / Updated / Deleted olayları **BiUM tarafından otomatik** üretilir; ms'lerde event sınıfı veya entity override'ı yazılmaz.

**Üretim (`EntitySaveChangesInterceptor` → `EntityEventFactory`):**
- Tek tip `EntityEvent` (`BiUM.Core.MessageBroker.EntityEvents`, MemoryPack): ortak alanlar (`Id`, `Active`, `Deleted`, `CorrelationId`, `Created…`, `Updated…`, `Test`, `TenantId`), `Domain` (`BiAppOptions.Domain`), `Entity` (CLR tip adı), `Kind` (`Created` / `Updated` / `Deleted`; soft delete = `Deleted`), `ChangedFields` (yalnız Updated; `CorrelationId`/`Updated*` hariç), `Fields` (JSON, alan adı → değer).
- `Fields`: EF'in eşlediği skaler alanlar + `[EventField]` ile işaretli hesaplanan property'ler. Hariç: navigation/koleksiyon, `byte[]`, `[EncryptedData]`, `[BoltLocal]`, shadow property.
- `[EntityEvents(EntityEventKinds…)]` (entity sınıfında): `None`, `Created`, `Updated`, `Deleted` birleşimi; attribute yoksa üçü de. BiUM'un kendi tabloları (BiUM.Core/Infrastructure/Specialized/Bolt) hiç event atmaz.
- `EntityEventSuppressionScope`: Bolt `EqualizeAsync` ve `SyncDatabase` seed sırasında açıktır; bu sürede event üretilmez.
- Yayın: commit sonrası (§4.1.1), **fanout** `{publisherDomain}.entity.{entity_snake}.{created|updated|deleted}` (`EntityEventNames.GetMessageKey`). Eski elle yazılmış `{domain}.{x}_event` exchange'leriyle çakışmaz.

**Tüketim:**

```csharp
[EntityEventSource("customers", "Customer")]
public class CustomerEventModel
{
    public string Name { get; set; } = string.Empty;
}

public class CustomerEventHandler : IEntityEventHandler<CustomerEventModel>
{
    public Task CreatedAsync(EntityEventContext<CustomerEventModel> context, CancellationToken cancellationToken) { … }
    public Task UpdatedAsync(EntityEventContext<CustomerEventModel> context, CancellationToken cancellationToken) { … }
    public Task DeletedAsync(EntityEventContext<CustomerEventModel> context, CancellationToken cancellationToken) { … }
}
```

- Tek tür için `IEntityCreatedHandler<T>` / `IEntityUpdatedHandler<T>` / `IEntityDeletedHandler<T>`; yalnız uygulanan türlerin kuyrukları açılır.
- Model, dinleyen ms'in kendi sınıfıdır ve yalnız gereken alanları içerir; `Fields` alan adıyla (büyük/küçük harf duyarsız) bağlanır, fazla alan atlanır, eksik alan varsayılan kalır. Mesajda hiç gelmeyen model alanı için bir kez uyarı loglanır.
- `EntityEventContext<T>`: `Data`, ortak alanlar, `Kind`, `ChangedFields`, `IsChanged(name)`, ham `Fields` (`JsonElement`).
- Kuyruk: `{subscriberDomain}.{sourceDomain}.entity.{entity_snake}.{kind}`; `[EntityEventSource(ConsumerConcurrency = N)]`. Handler `ITransactionalUnitOfWorkRunner` içinde çalışır; retry/DLX diğer olaylarla aynı.
- Tarama/kayıt: `RabbitMQUtils.GetAllEntityEventSubscriptions`, `AddRabbitMQEventHandlers` (handler scoped), `RabbitMQListenerService` → `IRabbitMQClient.StartConsumingEntityEventsAsync`.

Özel durumlar (farklı içerik, farklı alıcı) için elle yazılmış `[Event]` sınıfı + `IEventHandler<T>` yolu değişmeden kullanılır (ör. Configuration `AccessPointDeletedEvent` → Bpmn).

## 4.2. Tüketici eşzamanlılığı (`ConsumerConcurrency`)

- `[Event(Exchange = "x", ConsumerConcurrency = 16)]`: `StartConsumingAsync` bu event için kanalı `CreateChannelOptions(consumerDispatchConcurrency: N)` ile açar; pod başına aynı anda N mesaj işlenir. Varsayılan `1` (kanal başına seri işleme).
- **Prefetch her tüketici kanalında uygulanır** (`BasicQos`): sırayla `[Event(PrefetchCount = n)]` → `RabbitMQOptions:<profil>:PrefetchCount` → varsayılan **100**. Sonuç hiçbir zaman `ConsumerConcurrency`'den, toplu tüketimde `BatchSize * 2`'den küçük olmaz. Eskiden concurrency 1 iken prefetch sınırsızdı; kuyruk birikince tüm mesajlar pod belleğine akıp OOM'a yol açıyordu (Observability 2026-12).
- Uzun süren ve paralel işlenebilen iş bandları için kullanılır (ör. EnergyTracking `CollectBucketEvent`). Handler’lar thread-safe olmalı; her mesaj kendi DI scope’unda çalışır.

## 4.4. Toplu tüketim (`IBatchEventHandler<T>`)

- İsteğe bağlı: bir event için `IEventHandler<T>` yerine `IBatchEventHandler<T>` (`BiUM.Core.MessageBroker`) yazılırsa o event'in kuyruğu toplu tüketilir; aynı event için hem tekli hem toplu handler varsa yalnız toplu olan tüketilir (`RabbitMQUtils.GetConsumableHandlers`). Kayıt tekli handler'lar gibi otomatik (`AddRabbitMQEventHandlers`).
- İmza: `Task HandleAsync(IReadOnlyList<EventEnvelope<T>> events, CancellationToken)`; `EventEnvelope<T>(Event, CorrelationContext)` her mesajın kendi bağlamını taşır. Handler çalışırken ambient `CorrelationContext` **`Empty`**'dir; tenant / correlation / kullanıcı bilgisini event'ten veya zarftan alıp entity'ye kendiniz yazın (`EntityAuditStamper` bağlam boşken entity'deki `CorrelationId` / `CreatedBy` / `TenantId` değerini korur).
- Ayarlar: `[Event(BatchSize = 500, BatchWindowMs = 1000)]` (varsayılanlar; `BatchSize` en fazla 5000). Tampon `BatchSize`'a ulaşınca ya da ilk mesajdan itibaren `BatchWindowMs` dolunca boşaltılır (`RabbitMQBatchBuffer`).
- İşleme: tek DI scope + `ITransactionalUnitOfWorkRunner` ile bir çağrı; başarıda son delivery tag için `BasicAck(multiple: true)`. Toplu çağrı hata verirse mesajlar **tek tek** yeniden denenir (her biri tek elemanlı listeyle); yine başarısız olan mesaj normal retry / DLX yoluna gider (`HandleMessageErrorAsync`). Handler bu yüzden tek elemanlı listeyle de doğru çalışmalı.
- Kullananlar: Observability `ServiceCalledEvent`, Audit `AuditLogEvent`.

## 4.5. Tüketici kurtarma ve sağlık kontrolü

- RabbitMQ.Client'ın otomatik bağlantı / topoloji kurtarması **kapalıdır** (`AutomaticRecoveryEnabled = false`, `TopologyRecoveryEnabled = false`); kurtarma BiUM'dadır.
- Her tüketici (`StartConsumingAsync`, entity event abonelikleri) `RabbitMQConsumerRegistration` olarak saklanır; ilk başlatma başarısız olsa da kayıt kalır. `RabbitMQListenerService` her `NetworkRecoveryIntervalSeconds` (varsayılan 5 sn) `IRabbitMQConsumerSupervisor.EnsureConsumersAsync` çağırır: kanalı kapalı, tüketicisi durmuş (`IsRunning` false) ya da bağlantısı kopmuş oturumlar kapatılıp yeniden kurulur (gerekirse bağlantı yeniden açılır). Başarısız denemeler üstel geri çekilmeyle tekrar edilir: 1, 2, 4… sn, en fazla `ConsumerRecoveryMaxDelaySeconds` (varsayılan 30).
- `RabbitMQHealthCheck` (yalnız `ready` etiketi; liveness'ta yok) **bağlantı açmaz**; tüketici durumunu ve yayıncı bağlantısını okur: hepsi aktif → Healthy; yayıncı bağlantısı broker tarafından bloklu (`connection.blocked`, bellek/disk alarmı) → Degraded; pasif tüketici var → Degraded; en eski pasif tüketici `ConsumerUnhealthyAfterSeconds` (varsayılan 300) süredir kurtarılamadıysa → Unhealthy (pod ready'den düşer, yeniden başlatılmaz). Veri: `consumers`, `inactiveConsumers`, `consumerConnectionOpen`, `publisherConnectionOpen`, `publisherBlockedReason`, `inactiveSeconds`. Eskiden sağlık kontrolü kopan bağlantıyı tüketicisiz yeniden açıyor, tüketiciler hiç geri gelmiyordu.

## 4.6. Yayın (publish) dayanıklılığı

- `RabbitMQPublisherChannelPool`: kullanımdaki kanal sayacı, bağlantı/kanal açılamazsa geri azaltılır (eskiden her başarısız denemede bir yer kalıcı kayboluyor, `ChannelPoolCapacity` dolunca tüm yayınlar "capacity exceeded" ile düşüyordu).
- Her yayın (`ExchangeDeclareAsync` + `BasicPublishAsync`) çağıranın token'ına bağlı ve `PublishTimeoutSeconds` (varsayılan 15) ile sınırlı bir token kullanır; broker bağlantıyı blokladığında yayın sonsuza kadar asılı kalmaz, `OperationCanceledException` ile düşer.
- Exchange tanımı önbelleği: yayın tarafında (`PublishAsync` direct, fanout broadcast, compensation fanout) bir exchange bir kez `ExchangeDeclareAsync` ile tanımlandıktan sonra `RabbitMQConnectionProvider` içindeki kümeye eklenir ve sonraki yayınlarda declare atlanır (her yayında broker'a fazladan bir gidiş-dönüş yok). Küme yayıncı bağlantısı kapanınca / yeniden açılınca ve bir yayıncı kanalı `404 NOT_FOUND` ile kapanınca (exchange dışarıdan silindi) temizlenir. Tüketici tarafındaki declare'ler önbelleğe alınmaz.
- Yayıncı bağlantısında `ConnectionBlockedAsync` / `ConnectionUnblockedAsync` dinlenir: bloklanınca uyarı logu + sağlık kontrolünde `publisherBlockedReason`; kalkınca bilgi logu.

## 5. Bağlam

- **`ICorrelationContextAccessor`**: Yoksa `CorrelationContext.Empty` kullanılır.
- Ayrıntı: [Agents.CorrelationContext.md](Agents.CorrelationContext.md).

## 6. Dayanıklılık ve hata yönetimi

- Sabitler (sınıf içi): dead letter exchange **`common.dlx`**, retry header’ları (`x-retry-count`, `x-original-queue`, `x-failure-reason`, `x-failure-timestamp`).
- Tüketici kanalı, yeniden deneme ve DLX mantığı **`RabbitMQClient`** ile aynı dosyada; değişiklikte tam sınıfı okuyun.
- **Gecikmeli yeniden deneme** (`RabbitMQRetryPolicy`): handler hata verirse mesaj `x-retry-count` bir artırılıp hemen aynı kuyruğa değil, gecikme seviyesinin fanout exchange'ine yayınlanır (routing key = orijinal kuyruk adı) ve ack'lenir. Seviye kuyruğu `common.retry.{gecikme}s` (`x-message-ttl` = gecikme, `x-dead-letter-exchange` = `""`); TTL bitince mesaj default exchange üzerinden orijinal routing key ile yani orijinal kuyruğa döner. Ad gecikmeyi taşıdığı için farklı ms'ler farklı gecikme kullansa da `PRECONDITION_FAILED` olmaz; exchange/kuyruk/bind her tüketici başlangıcında idempotent tanımlanır (`DeclareRetryTopologyAsync`, prefix uygulanmaz, `common.dlx` gibi).
- Ayarlar: `RabbitMQOptions:<profil>:RetryDelaysSeconds` (varsayılan `[5, 30, 120]`), `MaxRetryCount` (varsayılan 3) toplam deneme sayısıdır. n. deneme `RetryDelaysSeconds[n-1]` gecikmesini kullanır; dizi kısaysa son değer tekrar edilir; `0` gecikme eski davranıştır (default exchange ile hemen aynı kuyruğa). `MaxRetryCount` aşılınca mevcut yol: `DeadLetterQueueEnabled` ise `common.dlx` → `{queue}.dlq`, değilse `BasicNack(requeue: false)`.
- Tüm tüketici kuyrukları (olay, broadcast, hub, entity event, batch) durable / exclusive olmayan kuyruklardır; gecikmeli dönüş hepsinde güvenlidir. Toplu tüketimde tek tek denemede de başarısız olan her mesaj aynı yoldan geçer. Broadcast kuyruğundan dönen mesaj yalnız kendi kuyruğuna döner, diğer abonelere tekrar gitmez.

## 6b. Olayda firma / uygulama (`TenantId`, `ApplicationId`)

- Header'daki `CorrelationContext` olayı **yayınlayanın** bağlamını taşır. Zamanlanmış işler (Scheduler) ve birden çok firmayı gezen arka plan işleri System ya da tanımdaki firma bağlamında çalışır; tüketicinin bilmesi gereken firma bundan farklı olabilir.
- Kural: tüketicinin belirli bir firma / uygulama adına çalışması gereken **yeni olaylarda** nullable `Guid? TenantId` ve `Guid? ApplicationId` alanları bulunur. Yayıncı biliyorsa doldurur; handler doluysa bunları kullanır (`correlationContextAccessor.BeginTenantScope(tenantId, applicationId)` içinde işler), boşsa header'daki bağlamla devam eder. Yeni alanlar MemoryPack sırası bozulmasın diye sınıfın **sonuna** eklenir.
- Örnek: `SendInformationEvent` (`ApplicationId`, `TenantId`); Information `SendInformationEventHandler` doluysa bu firma / uygulama ile gönderir (push verisindeki `tenantId` buradan gelir). Coach hatırlatmaları ikisini de doldurur.
- Firma döngüsü olan yayıncılar ayrıca her firmayı `BeginTenantScope` içinde işler ([Agents.CorrelationContext.md](Agents.CorrelationContext.md) §4c); böylece alanı olmayan olaylar ve entity olayları da doğru bağlamla gider.

## 7. Çekirdek olay türleri

- `BiUM.Core/MessageBroker/`: `IBaseEvent`, `BaseEvent`, `EventAttribute`, `TenantBaseEntityEvent`, örnek olaylar (`Events/` altı).
- `BiUM.Core/MessageBroker/EntityEvents/`: `EntityEvent`, `EntityEventKinds`, `EntityEventsAttribute`, `EventFieldAttribute`, `EntityEventSourceAttribute`, `IEntityEventHandler<T>` (+ tek tür arayüzleri), `EntityEventContext<T>`, `EntityEventSuppressionScope`, `EntityEventNames`, `EntityEventSubscription` (§4.3).

## 8. AI ajanları için

Exchange ve kuyruk ad kalıpları, `HeaderKeys`, serializer veya DLX politikası değişirse bu dosya, `AGENTS.md` ve kullanan mikroservisler güncellenmelidir.