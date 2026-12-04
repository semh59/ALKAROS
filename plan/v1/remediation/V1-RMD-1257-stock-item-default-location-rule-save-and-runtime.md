# V1-RMD-1257 - Ürün yalnız varsayılan lokasyonu olan stok kalemine bağlanır; eksik kayıtlar satışı durdurmaz

- Task ID: V1-RMD-1257
- Status: Blocked
- Assignee: Unassigned
- Work type: implementation
- Surface state: Existing

## Goal

Ürün kararı (PO, 2026-12-03): bir ürün, varsayılan lokasyonu (`stock_items.default_location_id`) olmayan bir stok kalemine
bağlanamaz; Türkçe mesajla reddedilir. Bu kural yalnız kayıt yollarında uygulanır. Kuralın kurulmasından önce oluşmuş
eksik kayıtlar satışı durdurmaz: stok düşümü yapılmaz ve yönetici eksik kalemlerin listesini görür.

Kod kanıtı (bu görev açılmadan okundu, `Explore` taraması 2026-12-03):

- Bugün ürün bağlama kuralı YOK: `StockMasterEndpoints.cs:130-139` (POST `/products/{id}/stock-mappings`) →
  `StockMasterService.cs:136-149` `AssignProductToStockItemAsync` yalnız stok kaleminin varlığını denetler.
  Silme (`StockMasterEndpoints.cs:244-256`) kuralsız.
- Bugün varsayılan lokasyonu temizleme yalnız bakiye satırı varsa engellenir:
  `StockMasterEndpoints.cs:271-292` (PUT `/stock-items/{id}/default-location`, `EXISTS stock_balances`, `StockItemLocationLockedException`,
  409 `STOCK_LOCATION_LOCKED`). Bağlı ürün kontrolü yok. `StockMasterService.cs:111-134` `SetDefaultLocationAsync` null kabul eder.
- Bugün eksik lokasyon çalışma zamanında 409 üretir (satışı durdurur):
  `OrderStockConsumptionService.cs:174-175` (ürün satırı) ve `:437-438` (modifier), `StockItemHasNoDefaultLocationException`
  (`:506-516`). Çağıranlar: `OrderManagementEndpoints.cs:1442-1443` (409 `STOCK_ITEM_MISCONFIGURED`),
  `OnlineOperationsEndpoints.cs:384` (409 `STOCK_NOT_AVAILABLE`), `NfcOrderingStore.cs:382-390` (siparişi bekletir),
  `PendingOrderConfirmationStore.cs:326-349` (gap `StockItemHasNoDefaultLocation` ön kontrolü),
  `PostgresCrossChannelPortionArbiter.cs:60-86` (`UnconfiguredLine` → `NotConfigured`), `ApiErrorCatalog.cs:717`.
- `OrderStockConsumptionService.cs:371-376` `CollectRequiredLocksAsync` eksik lokasyonu sessizce atlar (değişmez).
- `YemeksepetiOrderIntakeService.cs:244` `UnconfiguredLines` loglar; `YemeksepetiStatusSyncService.cs:216` yalnız iptal yolu;
  `KitchenlessAddStore` ve `OrderSubmissionStockDispatcher` kendi stok istisnasını yakalamaz, `OrderStockConsumptionService`'i çağırır.
- Geri alma (void/iptal/iade) bugün kayıtlı hareketleri ters çevirir: `OrderItemVoidEffects.cs:55-95` `RestoreStockAsync`,
  `OrderCancellation/OrderCancellationStore.cs:100`, `Billing/PaymentRefunds.cs:299-313`,
  `Inventory/MovementReversal/StockMovementReversalService.cs:83-110`. Hiçbir geri alma mevcut eşlemeden veya mevcut
  lokasyondan yeniden hesap yapmaz. Hareket yazılmayan satır geri alınmaz.
- Sürükleyici tüketici yok: istemci `STOCK_ITEM_MISCONFIGURED` veya `PRODUCT_STOCK_NOT_CONFIGURED` metnini işlemez
  (`src/Clients` taraması boş). Mevcut uyarı: `StockSection.tsx:100` lokasyon gönderir; `StockSection.test.tsx:158-177` 409 testi.
- Mevcut testler eski davranışı doğrular: `NfcOrderingHttpTests.cs:210`
  (`AStockItemWithoutADefaultLocationLeavesThePlacedOrderForTheWaiterInsteadOfFailingTheGuest`),
  `CrossChannelPortionArbiterTests.cs:136-146` (`StockItemHasNoDefaultLocation` gap), `ApiErrorCatalogTests.cs:416`,
  `StockMasterHttpTests.cs:366-450` (temizleme ve kilit), `StockMasterDomainTests.cs:101-135`, `StockMasterDatabaseTests.cs:177-188`.
- Üretilmiş demo ve E2E tohumları ürün eşlemesini doğrudan SQL ile yazar: `deploy/docker/seed-demo.sql:48-63`,
  `tests/E2E/Cashier/lib/seed.js:203-208`, `tests/E2E/WaiterPwa/lib/seed.js:236-241`. Her stok kaleminin lokasyonu var;
  kural bu tohumları değiştirmez (tohumlar kuralın dışında kalır, yine de doğrulanır).
- Migration yok: `stock_items.default_location_id` FK `ON DELETE SET NULL` (V11-INV-004, 059). Kısıt eklenmez: mevcut
  satırlar migrate'i kırar.

Uygulama başlamadan önce iki açık karar verilmelidir: (a) atlanan sipariş düşümlerinin kalıcı listesi (tablo, migration
zinciri) mi, yoksa yalnız türetilmiş eksik-lokasyon listesi mi (plan türetilmiş listeyi seçer); (b) modifier stok eşlemesi
kayıt kuralı kapsamında mı (plan kapsam dışı bırakır; çalışma zamanı atlaması yine yapılır).

Plan varsayımları:

1. Kayıt kuralı uygulama katmanında (`StockMasterService`) ve modül istisnasıyla uygulanır; veritabanı kısıtı eklenmez.
2. Eksik kayıtlar için ayrı tablo yok. Uyarı listesi türetilmiş bir okumadır: bağlı ürün eşlemesi olan ve varsayılan lokasyonu
   boş stok kalemleri. Satış sırasında atlanan düşüm `LogWarning` ile loglanır. Listeyi kapatmanın yolu lokasyon atamasıdır.
   Atlanmış her satırın kalıcı kaydı tutulmaz (tablo, migration ve izin zinciri gerektirir). Bu sınır Semih'in onayına sunulur.
3. Modifier stok eşlemesi kayıt kuralının dışındadır (PO kararı yalnız ürünü söyler). Çalışma zamanında modifier satırı da
   aynı şekilde atlanır (bkz. In scope 3). Modifier kayıt kuralı istenirse ayrı karar gerekir.

## Owned surface

- `plan/v1/remediation/V1-RMD-1257-stock-item-default-location-rule-save-and-runtime.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1257/**`
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/Modules/Inventory/StockMaster/Exceptions.cs (Inventory stok ana verisi; yeni `StockItemHasNoDefaultLocationException` ve `StockItemDefaultLocationRequiredException` sınıfları, mevcut dosyaya eklenir)
  - src/Modules/Inventory/StockMaster/StockMasterService.cs (Inventory stok ana verisi; yalnız `AssignProductToStockItemAsync` ve `SetDefaultLocationAsync` kontrolleri)
  - src/Modules/Inventory/StockMaster/IStockMasterService.cs (yalnız gerekiyorsa yeni okuma imzası)
  - src/Modules/Inventory/StockMaster/IProductStockMappingRepository.cs (yalnız "stok kalemine bağlı ürünleri ve lokasyonsuz kalemleri listele" okuması)
  - src/Modules/Inventory/StockMaster/PostgresProductStockMappingRepository.cs (yalnız bu okumanın SQL'i)
  - src/Host/Experience/Inventory/StockMasterEndpoints.cs (Inventory yönetim uçları; yalnız yeni `GET /stock-configuration-gaps` ucu ve PUT default-location yanıt eşlemesi)
  - src/Host/Experience/Inventory/StockMasterContracts.cs (yalnız yeni gap yanıt sözleşmesi)
  - src/Host/Experience/Orders/OrderStockConsumption/OrderStockConsumptionService.cs (V1-RMD-144, V1-RMD-152, V1-RMD-357, V1-RMD-486, V1-RMD-1244 sahipliğinde; yalnız ürün ve modifier satırlarında lokasyon kontrolü: throw yerine atla + LogWarning; eski exception sınıfı silinir)
  - src/Host/Experience/Orders/OrderManagementEndpoints.cs (yalnız `StockItemHasNoDefaultLocationException` eşlemesi kaldırılır)
  - src/Host/Experience/OnlineOrdering/OnlineOperationsEndpoints.cs (yalnız `StockItemHasNoDefaultLocationException` yakalaması kaldırılır)
  - src/Host/Experience/NfcOrdering/NfcOrderingStore.cs (yalnız `StockItemHasNoDefaultLocationException` yakalaması kaldırılır)
  - src/Host/Experience/Orders/PendingOrderConfirmation/PendingOrderConfirmationStore.cs (yalnız `StockItemHasNoDefaultLocation` gap dalı kaldırılır)
  - src/Modules/Inventory/CrossChannelReservation/PostgresCrossChannelPortionArbiter.cs (yalnız lokasyonsuz kalemi `UnconfiguredLine` yerine atlama)
  - src/Modules/Inventory/CrossChannelReservation/CrossChannelReservationModels.cs (yalnız `StockConfigurationGap.StockItemHasNoDefaultLocation` üyesi kaldırılır)
  - src/Host/Experience/OnlineOrdering/YemeksepetiOrderIntakeService.cs (yalnız gap loglaması, kaldırılan üye için)
  - src/Host/Composition/Errors/ApiErrorCatalog.cs (V1-RMD-431 sahipliğinde; yalnız `STOCK_ITEM_MISCONFIGURED` eşlemesi yeni istisna sınıflarına bağlanır)
  - tests/Architecture/ApiConventions/api_convention_allowlist.json (V1-RMD-431 sahipliğinde; yalnız yeni GET ucu için gerekirse tek girdi)
  - tests/Host/Errors/ApiErrorCatalogTests.cs (yalnız iki istisnanın eşlemesi)
  - tests/Host/Experience/Inventory/StockMasterHttpTests.cs (yalnız bağlama ve temizleme kuralı, gap GET testleri)
  - tests/Modules/Inventory/StockMaster/StockMasterDomainTests.cs (yalnız servis kuralı)
  - tests/Modules/Inventory/StockMaster/StockMasterDatabaseTests.cs (yalnız kalıcı kural testleri)
  - tests/Host/Experience/NfcOrdering/NfcOrderingHttpTests.cs (yalnız satır 210 testinin yeni beklentisi ve adı)
  - tests/Modules/Inventory/CrossChannelReservation/CrossChannelPortionArbiterTests.cs (yalnız lokasyonsuz kalem beklentisi)
  - tests/Host/Experience/Orders/TableDraft/OrderManagementTableDraftHttpTests.cs (yalnız lokasyonsuz kalemle sipariş, uyarı ve void/geri alma testleri)
  - src/Clients/PosTerminal/src/features/management-stock/stockApi.ts (yalnız gap GET çağrısı)
  - src/Clients/PosTerminal/src/features/management-stock/StockSection.tsx (yalnız bağlama/temizleme hata metni ve uyarı listesi)
  - src/Clients/PosTerminal/src/features/management-stock/StockSection.test.tsx (yalnız yeni UI ve API testleri)
  - src/Clients/PosTerminal/src/strings.ts (paylaşılan Türkçe sözlük; yalnız yeni metinler)

Migration, csproj, lock dosyası ve paket değişmez. Yeni dosya eklenmez. `HostComposition.cs`, `DualScreenApplication.cs`,
`MigrationManifest.cs` ve `PermissionSplitDatabase.cs` bu göreve dahil değildir. Kapsam dışı dosya gerekirse yürütme durur
ve yeni plan commit'i açılır.

## In scope

1. Kayıt kuralı (ürün bağlama): `AssignProductToStockItemAsync`, stok kaleminin `DefaultLocationId` değeri null ise
   `StockItemHasNoDefaultLocationException` fırlatır. Türkçe mesaj: "Bu stok kalemi için varsayılan lokasyon tanımlı değil;
   ürün bağlamadan önce lokasyon seçin." HTTP: 409 `STOCK_ITEM_MISCONFIGURED`. Bağlama mevcut ise tekrar yazılmaz (upsert değişmez).
2. Kayıt kuralı (temizleme): `SetDefaultLocationAsync` null değer için, stok kalemine bağlı en az bir ürün eşlemesi varsa
   `StockItemDefaultLocationRequiredException` fırlatır. Türkçe mesaj: "Bu stok kalemi bir ürüne bağlı; varsayılan lokasyon boş bırakılamaz."
   HTTP: 409 `STOCK_ITEM_MISCONFIGURED`. Bağlı değilse temizleme (bakiye kilidi kuralı dahil) mevcut gibi çalışır.
   `CreateStockItemAsync` ve `Update` yolu değişmez (yeni kalemin bağlı ürünü yoktur).
3. Çalışma zamanı: `OrderStockConsumptionService` ürün satırında (`:174-175`) ve modifier satırında (`:437-438`) lokasyon
   yoksa satırı atlar, `LogWarning` (ürün, stok kalemi kimlikleri) yazar; istisna fırlatmaz; sipariş tamamlanır. Atlanan
   satır için stok hareketi ve teorik kayıt yazılmaz (1256 kuralıyla aynı yol). `StockItemHasNoDefaultLocationException`
   (Host sınıfı) silinir; yerine Inventory istisnası yalnız kayıt kuralında kullanılır.
4. Çağıranlar: `OrderManagementEndpoints.cs:1442-1443`, `OnlineOperationsEndpoints.cs:384`, `NfcOrderingStore.cs:382-390` ve
   `PendingOrderConfirmationStore.cs:338-349` gap dallarından eski lokasyon yakalaması kaldırılır. Sipariş eksik lokasyonla
   normal akışta tamamlanır. `PostgresCrossChannelPortionArbiter.cs:67-69` lokasyonsuz kalemi `UnconfiguredLine` yapmaz;
   yalnız rezervasyonu atlar (stok ayrılmaz). `StockConfigurationGap.StockItemHasNoDefaultLocation` üyesi silinir.
5. Uyarı listesi (okuma): `GET /api/v1/management/inventory/stock-configuration-gaps` yalnız lokasyonu boş stok kalemlerine
   bağlı ürünleri döner (ürün kimliği ve adı, stok kalemi kimliği ve adı). Yetki: mevcut `GET /products/{id}/stock-mappings`
   ile aynı izin. Yeni migration yok. ApiConventions taraması çalışır; gerekirse allowlist'e tek girdi.
6. Yönetim UI (`StockSection`): uyarı listesi bölümü ("Varsayılan lokasyonu eksik stok kalemleri") ve her satırda
   "Lokasyon ata" eylemi (mevcut PUT default-location). Bağlama ve temizleme hataları yalnız Türkçe sözlükten gösterilir;
   `STOCK_ITEM_MISCONFIGURED` için ham kod veya İngilizce metin gösterilmez.
7. Void / iptal / iade: değişiklik yok; kanıt testleri:
   a. Lokasyonsuz kalemle satış → sipariş iptali/void → stok değişmez (hareket yok).
   b. Lokasyonsuz kalemle satış → yönetici lokasyon atar → void → stok geri eklenmez (hareket yok).
   c. Lokasyonlu satış → void → hareket geri alınır (mevcut davranış korunur).
8. Kırmızı (düzeltme öncesi): kural yok kayıt 409 bekler; temizleme bağlıyken 409; bağlı değilken temizleme 200; sipariş
   lokasyonsuzken 200 ve hareket yok; uyarı listesi eksik kalemi döner; `NfcOrderingHttpTests` ve arbiter testleri yeni beklentiyle.
9. Yeşil: `tests/Modules/Inventory`, `tests/Host/Experience/Inventory`, `tests/Host/Experience/Orders`,
   `tests/Host/Experience/NfcOrdering`, `tests/Host/Experience/OnlineOrdering`, `tests/Host/Errors`,
   `tests/Architecture/ApiConventions`, `tests/Architecture/ModuleBoundaries` exit 0; migrate boş veritabanında exit 0.
   Client: `node tools/client-build-gate/clientBuildGate.js --base <görev başlangıç commit'i>` exit 0 (lint, tsc, vite build).
10. Mutasyon (en az 3, `cp` yedeği, geri alma, `cmp`): M1 ürün bağlama kuralı kaldırılır; M2 temizleme kuralı kaldırılır;
    M3 çalışma zamanı atlama yerine yeniden istisna fırlatılır.
11. Kanıt: `evidence/V1-RMD-1257/` altında kırmızı, yeşil, mutasyon, diff, allowlist, client gate, plan-audit ve
    consistency-audit çıktıları; `RESULT.md`, `REVIEWS.md`. İncelemeler: `qa-backend`, `qa-frontend`, `qa-test-kalitesi`
    (salt okunur). FAIL bulgu düzeltme ve ikinci tur gerektirir.

## Out of scope

- Veritabanı `CHECK`/`NOT NULL` kısıtı (mevcut satırları kırar), tablo, migration ve kalıcı uyarı kaydı.
- Modifier stok eşlemesi kayıt kuralı (karar gerekir; çalışma zamanı atlaması bu görevde yapılır).
- `PRODUCT_STOCK_NOT_CONFIGURED` (ürünün hiç eşlemesi yok): değişmez.
- Raporlama atfı (`PostgresMenuInventoryReportingService.cs:484-513`, V1-RMD-1246/1250 yolu): değişmez.
- Demo ve E2E tohum dosyaları: değişmez (kendi lokasyonları vardır).
- Stok hareketi, sayım, fire ve transfer uçları.
- Istemcide `PRODUCT_STOCK_NOT_CONFIGURED` metni ve diğer ekranlar.

## Dependencies

- V1-RMD-1256
- V1-RMD-1246
- V1-RMD-1250
- V1-RMD-431

## Blocker

- Yerine geçildi (CTO kararı 2026-12-04): modifier stok eşlemeleri kayıt kuralına girdi (gövde değişti) ve bağımlılık V1-RMD-1256
  yerine V1-RMD-1258 oldu. Uygulama V1-RMD-1259 altında yapılır; bu görev kapanmaz ve yürütülmez. Bu görev ancak V1-RMD-1259 `Done` olduğunda kapanır.

## Acceptance evidence

1. Kırmızı: yeni testler düzeltme öncesi başarısız (`evidence/V1-RMD-1257/red-*.log`).
2. Yeşil: listelenen test projeleri, arch testleri, migrate ve client gate exit 0 (`evidence/V1-RMD-1257/green-*.log`,
   `client-build-gate.log`).
3. M1-M3 kırmızı; `cp` yedeği ve `cmp` ile geri alındı (`evidence/V1-RMD-1257/mutation-*.log`).
4. Allowlist diff, `plan_audit_tool.py validate` ve `consistency_audit.py` temiz; `REVIEWS.md` içinde PASS.
5. Elle senaryo: eksik lokasyonlu ürün siparişi tamamlanır, uyarı listesinde görünür, lokasyon atanınca liste boşalır;
   void sonrası stok değişmez.

## Handoff

- None
