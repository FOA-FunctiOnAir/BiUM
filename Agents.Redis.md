# Agents.Redis.md — Redis önbellek istemcisi (BiUM)

Bu belge, **`IRedisClient`** kaydı ve **`RedisOptions`** yapılandırmasını **`RedisServiceCollectionExtensions`** ve **`RedisClient`** ile hizalı özetler.

## 1. Arayüz ve uygulama

- **`IRedisClient`**: `BiUM.Core/Caching/Redis/IRedisClient.cs` — anahtar tabanlı `Get`/`Add`/`Replace`/`Remove`, koşullu silme/değiştirme (Lua), süre bilgisi.
  - **`AddIfNotExistsAsync<T>(key, value, expiresIn)`**: `SET NX PX` — dağıtık kilit için (dönüş `true` = alındı).
  - **`IncrementAsync(key, expiry, cancellationToken)`**: atomik sayaç (`INCR`); `expiry` verilmişse yalnızca ilk artırmada (değer 1) `PEXPIRE` uygulanır, tek Lua script (`RedisScripts.IncrementWithExpiryScript`) ile çalışır. Dönüş: artırılmış değer. Sabit pencereli rate limit / deneme sayacı için (ör. Gateway `biapp:gateway:ratelimit:*`, `biapp:gateway:captcha:attempts:*`). Değer JSON değil ham tamsayıdır; `GetAsync<T>` yerine `GetRawAsync` ile okunur.
  - **`IncrementAsync(key, amount, expiry, cancellationToken)`**: `INCRBY` ile `amount` kadar artırır; `expiry` yalnız anahtar yeni oluştuğunda (dönen değer = `amount`) uygulanır (`RedisScripts.IncrementByWithExpiryScript`). Lisans kotası sayaçları (`biapp:subscription:quota:*`, [Agents.Licensing.md](Agents.Licensing.md) §4) bunu kullanır.
  - **`AddAllAsync<T>(items, expiresIn)`**: çok sayıda anahtarı tek batch ile yazar (ör. canlı değerler).
  - **`RemoveIfEqualsAsync` / `ReplaceIfEqualsAsync`**: `RedisScripts` içindeki `KEYS`/`ARGV` script’leri ham `ScriptEvaluateAsync(script, keys, values)` ile çalıştırılır (eski `LuaScript.Prepare` çağrısı parametreleri script’e geçirmiyordu ve koşullu silme hiç çalışmıyordu). `RemoveIfEqualsAsync` beklenen değeri `AddAsync`/`AddIfNotExistsAsync` ile aynı biçimde (`JsonSerializer.Serialize`) karşılaştırır; string token'lar da (`"abc"` olarak saklanır) eşleşir. `ReplaceIfEqualsAsync` hâlâ `ToRedisValue` kullanır. Kilit token'ı için `Guid` önerilir.
- Uygulama: **`RedisClient`** — `BiUM.Infrastructure/Services/Caching/Redis/RedisClient.cs` (StackExchange.Redis `IConnectionMultiplexer` / `IDatabase`).
- DTO tipleri: `BiUM.Contract` altında `CacheItem<T>` vb.

## 2. Konfigürasyon (`RedisOptions`)

Sınıf: `BiUM.Core/Common/Configs/RedisOptions.cs`

| Üye | Açıklama |
|-----|-----------|
| **`Name`** | Sabit yapı kök anahtarı: **`"RedisOptions"`** (konfigürasyon bölüm adı ile aynı). |
| **`DefaultClientKey`** | Varsayılan profil anahtarı: **`"Default"`** → **`RedisOptions:Default`**. |
| **`Enable`** | **false** ise ilgili profilde **`RedisClient` oluşturulmaz**; DI’da **`IRedisClient` kaydı da yapılmaz** (çoğaltılmış çağrılarda bile). |
| **`ConnectionString`** | StackExchange.Redis bağlantı dizesi. |
| **`DefaultCacheTimeout`** | Opsiyonel varsayılan TTL; `AddAsync` / `ReplaceAsync` süre verilmeden çağrılırsa kullanılır, o da yoksa TTL 1 dakikadır. |

## 3. DI kaydı (`AddBiUMRedisClients`)

Kaynak: `BiUM.Infrastructure/Extensions/RedisServiceCollectionExtensions.cs` (namespace **`Microsoft.Extensions.DependencyInjection`** ile `IServiceCollection` uzantıları).

- **`services.AddBiUMRedisClients(configuration)`**
  - `Configure<RedisOptions>("Default", configuration.GetSection("RedisOptions:Default"))` benzeri: **`RedisOptions:Default`** bölümünü bağlar.
  - Sadece **`RedisOptions:Default:Enable`** **true** ise **tek**, **isimlendirilmemiş** **`IRedisClient`** singleton kaydedilir (`Default` anahtarı ile `RedisClient`).
  - Aynı uzantı tekrar çağrılırsa ve zaten kayıtlı **`IRedisClient`** varsa **ikinci kayıt eklenmez** (çoğaltma korunur).

- **`services.AddBiUMRedisClients(configuration, "<ChildKey>")`**
  - Önce varsayılanı yukarıdaki gibi dener (`Default` için `Enable` false ise varsayılan yine oluşmaz).
  - **`ChildKey`** **`RedisOptions`** altında ikinci bir bölüm: **`RedisOptions:<ChildKey>`**.
  - **`ChildKey`** `DefaultClientKey` (`"Default"`) ile **aynı olamaz**; aksi halde **`ArgumentException`** (varsayılan için tek argümanlı overload kullanılmalı).
  - **`RedisOptions:<ChildKey>:Enable`** **true** ise **`AddKeyedSingleton<IRedisClient>(<ChildKey>)`** ile **`RedisClient`** eklenir; aynı anahtar zaten kayıtlıysa **atlanır**.
  - Tüketim: **`[FromKeyedServices("<ChildKey>")] IRedisClient`**.

Her profil için `RedisClient` oluşturucusu `IOptionsMonitor<RedisOptions>` üzerinden **o profilin adını** (`optionsName`) kullanarak ilgili bölümü okur.

## 4. Etkisiz yapılandırma

Profilde **`Enable: false`** ise:

- `IRedisClient` **o profil için DI’ya konmaz**.
- Varsayılan `AddBiUMRedisClients` çağrısında `Enable` false ise uygulama **`IRedisClient`** olmadan da ayağa kalkabilir; Redis kullanan kodların bu durumu göz önünde bulundurması gerekir (veya özellik açılana kadar Redis çağrısı yapmaması).

## 5. Dağıtık kilit ve Bolt iş durumu

- `IRedisClient` kayıtlıysa `IDistributedLock` Redis kilidini kullanır (`AddIfNotExistsAsync` / `ReplaceIfEqualsAsync` / `RemoveIfEqualsAsync`, anahtar `bium:lock:{environment}:{domain}:{name}`): [Agents.DistributedLock.md](Agents.DistributedLock.md).
- `AddAsync` / `AddIfNotExistsAsync` / `ReplaceIfEqualsAsync` / `RemoveIfEqualsAsync` değerleri JSON (`JsonSerializer.Serialize`) olarak yazar ve karşılaştırır; koşullu işlemlerde değer ile beklenen değer aynı biçimde serileşir (string `"token"` olarak saklanır).
- `GetAsync<T>` / `GetAllAsync<T>` aynı JSON biçimini çözer: `string` ve `bool` dahil her tip yazıldığı gibi geri gelir. Tırnaksız (JSON olmayan) ham string değer değiştirilmeden döner (`RedisValueExtensions.ToValueOfType`).
- Bolt toplu gönderim ilerlemesi `bium:bolt-push:{environment}:{domain}:{jobId}` anahtarında tutulur ([Agents.Bolt.md](Agents.Bolt.md) §3).
- Bolt durum özeti (son gönderim, son karşılaştırma + sonuçları, son Bolt'tan güncelleme) `bium:bolt-status:{serviceKey}:{push|compare|compare-items|equalize}` anahtarlarındadır (anahtarda ortam yok; her ortamın Redis'i ayrı). Ortamdaki tüm ms aynı Redis'i kullandığı için Configuration bunları doğrudan okur ([Agents.Bolt.md](Agents.Bolt.md) §8).

## 6. Bolt sonrası önbellek temizliği

Bolt okuyan ms, açılışta en az bir Bolt grubu uyguladıysa kendi `biapp:{domain}:*` anahtarlarını siler (`BoltCacheCleaner`, [Agents.Bolt.md](Agents.Bolt.md) §4). Önek `RedisKeyPattern.DomainPrefix(BiAppOptions.Domain)`: noktalar atılır, küçük harf (`EnergyTracking` → `biapp:energytracking:`). Önbellek olmayan durum anahtarları (revoke listeleri, sayaçlar vb.) ms tarafından `services.AddBoltCacheKeep("<glob>")` ile bildirilir ve silinmez; `RedisAdminOptions.ProtectedPatterns` (§7) her zaman korunur. Silme 500'lük `UNLINK` parçalarıyla yapılır. Yeni bir ms `biapp:{domain}:` altında kalıcı durum tutuyorsa bu kaydı eklemek zorunludur.

## 7. Redis yönetimi (`/api/base/Redis/*`)

- `RedisClient` ayrıca `IRedisKeyAdmin` uygular: tür/TTL/boyut özeti, türe göre içerik (string; hash/list/set/zset ilk 500 öğe), TTL verme/süresiz yapma, string değeri (TTL korunur) ve hash alanı yazma, toplu silme (500'lük `UNLINK` parçaları; Redis belleği arka planda boşaltır, sunucu bloklanmaz).
- `RedisController` (BiUM.Specialized, `[ServiceCatalog(false)]`) her ms'te vardır ve 1.6.10'dan beri varsayılan olarak açıktır (`RedisAdminOptions.Enabled = true`; Redis kapalı ms'te `redis_admin_disabled`). Bir ms kapatmak isterse `services.AddBiUMRedisAdmin(o => o.Enabled = false)`; aynı çağrı korunan desen eklemek için de kullanılır. Bir ortamdaki ms'ler aynı Redis'i kullandığı için hangi ms'ten çağrıldığı görülen anahtarları değiştirmez; Configuration'daki Redis ekranları hedef ms'i Microservice alanından seçer (`microserviceId`, web `BASE_ENDPOINTS_REQUIRING_MS_ID`).
- Uçlar: `GET GetKeys` (`Pattern` ya da `Q` → `*q*`, en çok 10.000 anahtar taranır, anahtara göre sıralı sayfa), `GET GetKey?key=`, `POST SetKeyTtl {key, ttlSeconds}` (boş = süresiz, ≤0 → `redis_ttl_invalid`), `POST SetKeyValue {key, field?, value}` (yalnız string ve hash alanı, diğerleri `redis_value_not_editable`), `POST DeleteKey {key}`, `GET GetDeletePreview?pattern=` (sayı, korunan sayısı, 20 örnek), `POST DeleteKeysByPattern {pattern}` (yalnız `*`/`?` içeren desen → `redis_delete_pattern_invalid`).
- Yetki: istek tenant'ı System değilse `redis_admin_system_tenant_required`. Rol yetkisi ekrandan verilir.
- Korunan anahtarlar (`RedisAdminOptions.ProtectedPatterns`, varsayılan `biapp:authentication:revoked-login:*`, `bium:lock:*`, `bium:bolt-push:*`, `bium:bolt-status:*`, `bium:license-exceeded:*`, `biapp:subscription:quota:*`, `biapp:subscription:quota-user:*`, `biapp:authentication:app-mau:*`, `biapp:aiassistant:run:*`, `biapp:aiassistant:waiting-run:*`, `biapp:aiassistant:user-token:*`, `biapp:aiassistant:conversation:*`, `biapp:aiassistant:knowledge-indexer-lock`, `biapp:aiassistant:query-learning-lock`, `biapp:messaging:ai-response:*`, `biapp:gateway:captcha:used:*`; önbellek değil durum tutan anahtarlar, Bolt sonrası temizlik de bunları atlar): görüntülenir, değiştirilemez/silinemez (`redis_key_protected`); desenle silmede atlanır. Her değişiklik kullanıcı ve tenant ile `Warning` seviyesinde loglanır.

## 8. AI ajanları için

`RedisOptions` alanları, `RedisServiceCollectionExtensions` dal koşulları veya `RedisClient` API’si değişirse bu dosya ile kök **`AGENTS.md`** senkron tutulmalıdır.

## 8. Toplu silme

- `IRedisClient.RemoveAllAsync<T>(keys)` yalnız verilen anahtarları siler (boş/tekrarlı anahtarlar atlanır, 500'lük `UNLINK` parçaları). Anahtarsız "her şeyi sil" çağrısı yoktur: ortamdaki tüm ms aynı Redis'i paylaştığı için kilitleri, kota/MAU sayaçlarını, iptal edilmiş oturumları ve AI çalışma durumunu da silerdi. Toplu temizlik için `/api/base/Redis/*` desenle silme ucu (korunan anahtarları atlar) kullanılır.