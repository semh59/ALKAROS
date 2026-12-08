# V1-RMD-1259 - Ürün ve modifier yalnız varsayılan lokasyonu olan stok kalemine bağlanır; eksik kayıtlar satışı durdurmaz (V1-RMD-1257 yerine)

- Task ID: V1-RMD-1259
- Status: Blocked
- Assignee: Unassigned
- Work type: implementation
- Surface state: Existing

## Goal

Ürün kararı (PO, 2026-12-03): bir ürün, varsayılan lokasyonu (`stock_items.default_location_id`) olmayan bir stok kalemine
bağlanamaz; Türkçe mesajla reddedilir. CTO kararları (2026-12-04): (a) atlanan düşümlerin listesi türetilmiştir, kalıcı tablo
yoktur; (b) modifier stok eşlemeleri de aynı kayıt kuralına girer. Kuralın kurulmasından önce oluşmuş eksik kayıtlar satışı
durdurmaz: stok düşümü yapılmaz ve yönetici eksik kalemlerin listesini görür.

Bu görev V1-RMD-1257'nin yerine geçer. Gövde (modifier kayıt kuralı) ve bağımlılık (V1-RMD-1256 yerine V1-RMD-1258) değiştiği
için yeni numara alındı. 1257 Blocked'a alınır ve bu göreve yönlendirilir.

Kod kanıtı (`git grep`, 2026-12-04):

- Ürün bağlama kuralı yok: `StockMasterEndpoints.cs` POST `/products/{id}/stock-mappings` → `StockMasterService.AssignProductToStockItemAsync`
  yalnız stok kaleminin varlığını denetler.
- Modifier bağlama doğrudan repository'ye yazar: `StockMasterEndpoints.cs:149-158` (`IModifierStockMappingRepository.AddOrUpdateAsync`).
  Kural için servis yoluna alınır (`StockMasterService` yeni `AssignModifierToStockItemAsync`).
- Varsayılan lokasyonu temizleme: PUT `/stock-items/{id}/default-location` (`StockMasterEndpoints.cs:271-292`) bakiye satırı
  varsa 409 `STOCK_LOCATION_LOCKED` verir; bağlı ürün kontrolü yoktur. `StockMasterService.SetDefaultLocationAsync` null kabul eder.
  Bu tek null-yazan servis yoludur (`SetReorderPointAsync` ve `CreateStockItemAsync` lokasyonu korur).
- Lokasyon silme: `PostgresStockLocationRepository.cs:134` (`DELETE FROM inventory.stock_locations`). FK `ON DELETE SET NULL`
  (V11-INV-004, 059) lokasyonu boşaltır. Karar: bu yol kural kapsamında değildir (kayıt kuralı yalnız bağlama ve temizleme
  anındadır); oluşan eksik kayıt uyarı listesinde görünür ve satışı durdurmaz.
- Eksik lokasyon çalışma zamanında bugün 409 üretir (satışı durdurur): `OrderStockConsumptionService.cs:174-175` (ürün) ve
  `:437-438` (modifier), `StockItemHasNoDefaultLocationException` (`:506-516`). Çağıranlar: `OrderManagementEndpoints.cs:1442-1443`
  (409 `STOCK_ITEM_MISCONFIGURED`), `OnlineOperationsEndpoints.cs:384` (`STOCK_NOT_AVAILABLE`), `NfcOrderingStore.cs:382-390`
  (siparişi bekletir), `PendingOrderConfirmationStore.cs:326-349` (gap `StockItemHasNoDefaultLocation` ön kontrolü),
  `PostgresCrossChannelPortionArbiter.cs:60-86` (`UnconfiguredLine` → `NotConfigured`), `ApiErrorCatalog.cs:717`.
- Yemeksepeti: `YemeksepetiOrderIntakeService.cs:244` (`UnconfiguredLines` loglar) ve `YemeksepetiStatusSyncService.cs:216`.
  Trendyol Go: arbiter veya `StockConfigurationGap` çağrısı yoktur (`git grep`); TGO intake kural dışıdır, değişmez (residual not).
- İstemci: `STOCK_ITEM_MISCONFIGURED` ve `STOCK_NOT_AVAILABLE` `src` altında yalnız Host dosyalarında geçer; Cashier, WaiterPwa ve
  PosTerminal JS/TS tarafında bu kodlara bağlı metin yoktur. Mevcut uyarı: `StockSection.tsx:100`, `StockSection.test.tsx:158-177`.
- Sipariş void/iptal/iade geri alması: `OrderItemVoidEffects.cs:55-95` `RestoreStockAsync`, `OrderCancellation/OrderCancellationStore.cs:100`,
  `Billing/PaymentRefunds.cs:299-313`, `Inventory/MovementReversal/StockMovementReversalService.cs:83-110`. Bu yollar kayıtlı
  hareketleri ters çevirir; mevcut eşlemeden veya lokasyondan yeniden hesap yapmaz. Değişmez; kanıt testleri eklenir.
- Mevcut testler eski davranışı doğrular: `NfcOrderingHttpTests.cs:210`, `CrossChannelPortionArbiterTests.cs:136-146`,
  `ApiErrorCatalogTests.cs:416`, `StockMasterHttpTests.cs:366-450`, `StockMasterDomainTests.cs:101-135`, `StockMasterDatabaseTests.cs:177-188`.
- Demo ve E2E tohumları ürün eşlemesini doğrudan SQL ile yazar (`deploy/docker/seed-demo.sql:48-63`,
  `tests/E2E/Cashier/lib/seed.js:203-208`, `tests/E2E/WaiterPwa/lib/seed.js:236-241`). Her stok kaleminin lokasyonu var; değişmez.
- Migration yok. Kısıt eklenmez (mevcut satırlar migrate'i kırar).

Plan varsayımları (CTO onaylı):

1. Kayıt kuralı uygulama katmanında (`StockMasterService`) ve modül istisnasıyla uygulanır; veritabanı kısıtı eklenmez.
2. Eksik kayıtlar için ayrı tablo yok. Uyarı listesi türetilmiş bir okumadır: bağlı ürün veya modifier eşlemesi olan ve varsayılan
   lokasyonu boş stok kalemleri. Satış sırasında atlanan düşüm `LogWarning` ile loglanır. Listeyi kapatmanın yolu lokasyon atamasıdır.
3. Modifier stok eşlemesi kayıt kuralına girer (CTO 2026-12-04). Çalışma zamanında modifier satırı da aynı şekilde atlanır.

## Owned surface

- `plan/v1/remediation/V1-RMD-1259-stock-item-default-location-rule-save-and-runtime.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1259/**`
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/Modules/Inventory/StockMaster/Exceptions.cs (Inventory stok ana verisi; yeni `StockItemDefaultLocationRequiredException` ve `StockItemHasNoDefaultLocationException` sınıfları)
  - src/Modules/Inventory/StockMaster/StockMasterService.cs (Inventory stok ana verisi; `AssignProductToStockItemAsync`, yeni `AssignModifierToStockItemAsync` ve `SetDefaultLocationAsync` kontrolleri)
  - src/Modules/Inventory/StockMaster/IStockMasterService.cs (yeni `AssignModifierToStockItemAsync` imzası ve gerekiyorsa gap okuma imzası)
  - src/Modules/Inventory/StockMaster/IProductStockMappingRepository.cs (yalnız "stok kalemine bağlı ürünleri ve lokasyonsuz kalemleri listele" okuması)
  - src/Modules/Inventory/StockMaster/PostgresProductStockMappingRepository.cs (yalnız bu okumanın SQL'i)
  - src/Modules/Inventory/ModifierStock/IModifierStockMappingRepository.cs (yalnız modifier için aynı gap okuması)
  - src/Modules/Inventory/ModifierStock/PostgresModifierStockMappingRepository.cs (yalnız bu okumanın SQL'i)
  - src/Modules/Inventory/InventoryModule.cs (yalnız mevcut kayıtların değişmeden kalması doğrulanır; yeni kayıt gerekmez, değişiklik beklenmez)
  - src/Host/Experience/Inventory/StockMasterEndpoints.cs (Inventory yönetim uçları; modifier POST'un servis yoluna alınması, yeni `GET /stock-configuration-gaps` ucu, PUT default-location yanıt eşlemesi)
  - src/Host/Experience/Inventory/StockMasterContracts.cs (yalnız yeni gap yanıt sözleşmesi)
  - src/Host/Experience/Orders/OrderStockConsumption/OrderStockConsumptionService.cs (V1-RMD-144, V1-RMD-152, V1-RMD-357, V1-RMD-486, V1-RMD-1244 sahipliğinde; yalnız ürün ve modifier satırlarında lokasyon kontrolü: throw yerine atla + LogWarning; eski exception sınıfı silinir)
  - src/Host/Experience/Orders/OrderManagementEndpoints.cs (yalnız `StockItemHasNoDefaultLocationException` eşlemesi kaldırılır)
  - src/Host/Experience/OnlineOrdering/OnlineOperationsEndpoints.cs (yalnız `StockItemHasNoDefaultLocationException` yakalaması kaldırılır)
  - src/Host/Experience/NfcOrdering/NfcOrderingStore.cs (yalnız `StockItemHasNoDefaultLocationException` yakalaması kaldırılır)
  - src/Host/Experience/Orders/PendingOrderConfirmation/PendingOrderConfirmationStore.cs (yalnız `StockItemHasNoDefaultLocation` gap dalı kaldırılır)
  - src/Modules/Inventory/CrossChannelReservation/PostgresCrossChannelPortionArbiter.cs (yalnız lokasyonsuz kalemi `UnconfiguredLine` yerine atlama)
  - src/Modules/Inventory/CrossChannelReservation/CrossChannelReservationModels.cs (yalnız `StockConfigurationGap.StockItemHasNoDefaultLocation` üyesi kaldırılır)
  - src/Host/Experience/OnlineOrdering/YemeksepetiOrderIntakeService.cs (yalnız gap loglaması, kaldırılan üye için; TGO intake değişmez)
  - src/Host/Experience/OnlineOrdering/YemeksepetiStatusSyncService.cs (yalnız inceleme; kaldırılan üye kullanılıyorsa aynı değişiklik)
  - src/Host/Composition/Errors/ApiErrorCatalog.cs (V1-RMD-431 sahipliğinde; yalnız `STOCK_ITEM_MISCONFIGURED` eşlemesi yeni istisna sınıflarına bağlanır)
  - tests/Architecture/ApiConventions/api_convention_allowlist.json (V1-RMD-431 sahipliğinde; yalnız yeni GET ucu için gerekirse tek girdi)
  - tests/Host/Errors/ApiErrorCatalogTests.cs (yalnız iki istisnanın eşlemesi)
  - tests/Host/Experience/Inventory/StockMasterHttpTests.cs (yalnız bağlama, modifier bağlama, temizleme ve gap GET testleri)
  - tests/Modules/Inventory/StockMaster/StockMasterDomainTests.cs (yalnız servis kuralı ve `IProductStockMappingRepository` / `IModifierStockMappingRepository` fake'leri)
  - tests/Modules/Inventory/StockMaster/StockMasterDatabaseTests.cs (yalnız kalıcı kural testleri)
  - tests/Host/Experience/NfcOrdering/NfcOrderingHttpTests.cs (yalnız satır 210 testinin yeni beklentisi ve adı)
  - tests/Modules/Inventory/CrossChannelReservation/CrossChannelPortionArbiterTests.cs (yalnız lokasyonsuz kalem beklentisi)
  - tests/Host/Experience/Orders/TableDraft/OrderManagementTableDraftHttpTests.cs (yalnız lokasyonsuz kalemle sipariş, uyarı ve void/iptal geri alma testleri)
  - tests/Host/Experience/Billing/PaymentRefundHttpTests.cs (yalnız lokasyonsuz kalemle iade testi ve lokasyonlu iade geri alma korunumu)
  - src/Clients/PosTerminal/src/features/management-stock/stockApi.ts (yalnız gap GET çağrısı)
  - src/Clients/PosTerminal/src/features/management-stock/StockSection.tsx (yalnız bağlama/temizleme hata metni ve uyarı listesi)
  - src/Clients/PosTerminal/src/features/management-stock/StockSection.test.tsx (yalnız yeni UI ve API testleri)
  - src/Clients/PosTerminal/src/strings.ts (paylaşılan Türkçe sözlük; yalnız yeni metinler)

Migration, csproj, lock dosyası ve paket değişmez. Yeni dosya eklenmez. `HostComposition.cs`, `DualScreenApplication.cs`,
`MigrationManifest.cs` ve `PermissionSplitDatabase.cs` bu göreve dahil değildir. Kapsam dışı dosya gerekirse yürütme durur
ve yeni plan commit'i açılır. Bu göreve ait ön koşul: V1-RMD-1258 `Done` olmadan başlanmaz (ortak `OrderStockConsumptionService`,
TableDraft testleri ve `ApiErrorCatalog`).

## In scope

1. Ürün bağlama kuralı: `AssignProductToStockItemAsync`, stok kaleminin `DefaultLocationId` değeri null ise
   `StockItemHasNoDefaultLocationException` fırlatır. Türkçe mesaj: "Bu stok kalemi için varsayılan lokasyon tanımlı değil;
   ürün bağlamadan önce lokasyon seçin." HTTP: 409 `STOCK_ITEM_MISCONFIGURED`. Bağlama mevcut ise tekrar yazılmaz (upsert değişmez).
2. Modifier bağlama kuralı: `StockMasterService.AssignModifierToStockItemAsync` aynı kontrolü yapar; `StockMasterEndpoints`
   modifier POST ucu bu servis yolunu kullanır (doğrudan repository çağrısı kalkar). Aynı 409 ve mesaj.
3. Temizleme kuralı: `SetDefaultLocationAsync` null değer için, stok kalemine bağlı en az bir ürün veya modifier eşlemesi varsa
   `StockItemDefaultLocationRequiredException` fırlatır. Türkçe mesaj: "Bu stok kalemi bir ürüne bağlı; varsayılan lokasyon boş
   bırakılamaz." HTTP: 409 `STOCK_ITEM_MISCONFIGURED`. Bağlı değilse temizleme (bakiye kilidi kuralı dahil) mevcut gibi çalışır.
   `CreateStockItemAsync` ve `Update` yolu değişmez. Lokasyon silme (FK `SET NULL`) kural kapsamında değildir (bkz. Goal).
4. Çalışma zamanı: `OrderStockConsumptionService` ürün satırında (`:174-175`) ve modifier satırında (`:437-438`) lokasyon
   yoksa satırı atlar, `LogWarning` (ürün veya modifier, stok kalemi ve malzeme kimlikleri) yazar; istisna fırlatmaz; sipariş
   tamamlanır. Atlanan satır için stok hareketi ve teorik kayıt yazılmaz (1258 kuralıyla aynı yol). `StockItemHasNoDefaultLocationException`
   (Host sınıfı) silinir.
5. Çağıranlar: `OrderManagementEndpoints.cs:1442-1443`, `OnlineOperationsEndpoints.cs:384`, `NfcOrderingStore.cs:382-390` ve
   `PendingOrderConfirmationStore.cs:338-349` gap dallarından eski lokasyon yakalaması kaldırılır. Sipariş eksik lokasyonla normal
   akışta tamamlanır. `PostgresCrossChannelPortionArbiter.cs:67-69` lokasyonsuz kalemi `UnconfiguredLine` yapmaz; yalnız
   rezervasyonu atlar (stok ayrılmaz). `StockConfigurationGap.StockItemHasNoDefaultLocation` üyesi silinir.
6. Uyarı listesi (okuma): `GET /api/v1/management/inventory/stock-configuration-gaps` lokasyonu boş stok kalemlerine bağlı
   ürün ve modifier eşlemelerini döner (ürün veya modifier kimliği ve adı, stok kalemi kimliği ve adı). Yetki: mevcut
   `GET /products/{id}/stock-mappings` ile aynı izin. Yeni migration yok. ApiConventions taraması çalışır; gerekirse allowlist'e tek girdi.
7. Yönetim UI (`StockSection`): uyarı listesi bölümü ("Varsayılan lokasyonu eksik stok kalemleri") ve her satırda "Lokasyon ata"
   eylemi (mevcut PUT default-location). Bağlama ve temizleme hataları yalnız Türkçe sözlükten gösterilir; `STOCK_ITEM_MISCONFIGURED`
   için ham kod veya İngilizce metin gösterilmez.
8. Void / iptal / iade: geri alma kodu değişmez; kanıt testleri:
   a. Lokasyonsuz kalemle satış → sipariş iptali/void → stok değişmez (hareket yok).
   b. Lokasyonsuz kalemle satış → yönetici lokasyon atar → void → stok geri eklenmez (hareket yok).
   c. Lokasyonlu satış → void/iade → hareket geri alınır (mevcut davranış korunur).
9. Kırmızı (düzeltme öncesi, `evidence/V1-RMD-1259/red-*.log`): kural yok kayıt 409 bekler (ürün ve modifier); temizleme
   bağlıyken 409; bağlı değilken temizleme 200; sipariş lokasyonsuzken 200 ve hareket yok; uyarı listesi eksik kalemi döner;
   `NfcOrderingHttpTests` ve arbiter testleri yeni beklentiyle.
10. Yeşil: `tests/Modules/Inventory`, `tests/Host/Experience/Inventory`, `tests/Host/Experience/Orders` (TableDraft üç ad grubu),
    `tests/Host/Experience/NfcOrdering`, `tests/Host/Experience/OnlineOrdering`, `tests/Host/Experience/Billing` (`PaymentRefundHttpTests`),
    `tests/Host/Errors`, `tests/Architecture/ApiConventions`, `tests/Architecture/ModuleBoundaries` exit 0; migrate boş veritabanında exit 0.
    Client: `node tools/client-build-gate/clientBuildGate.js --base <görev başlangıç commit'i>` exit 0 (lint, tsc, vite build).
    Vitest: `StockSection.test.tsx` tek fork.
11. Mutasyon (en az 4, `cp` yedeği, geri alma, `cmp`): M1 ürün bağlama kuralı kaldırılır; M2 modifier bağlama kuralı kaldırılır;
    M3 temizleme kuralı kaldırılır; M4 çalışma zamanı atlama yerine yeniden istisna fırlatılır.
12. Kanıt: `evidence/V1-RMD-1259/` altında kırmızı, yeşil, mutasyon, diff, allowlist, client gate, plan-audit ve
    consistency-audit çıktıları; `RESULT.md`, `REVIEWS.md`. İncelemeler: `qa-backend`, `qa-frontend`, `qa-test-kalitesi`
    (salt okunur; üç inceleme). FAIL bulgu düzeltme ve ikinci tur gerektirir. Kanıt son kod değişikliğinden sonra üretilir.

## Out of scope

- Veritabanı `CHECK`/`NOT NULL` kısıtı (mevcut satırları kırar), tablo, migration ve kalıcı uyarı kaydı (CTO kararı: türetilmiş liste).
- Lokasyon silmenin (FK `SET NULL`) kayıt kuralına bağlanması: karar gerektirir; bu görevde uyarı listesinde görünür.
- `PRODUCT_STOCK_NOT_CONFIGURED` (ürünün hiç eşlemesi yok): değişmez.
- Trendyol Go intake: arbiter kullanmaz, kural dışıdır; değişmez.
- Raporlama atfı (`PostgresMenuInventoryReportingService.cs:484-513`, V1-RMD-1246/1250 yolu): değişmez.
- Demo ve E2E tohum dosyaları: değişmez.
- Stok hareketi, sayım, fire ve transfer uçları.
- Istemcide `PRODUCT_STOCK_NOT_CONFIGURED` metni ve diğer ekranlar.

## Dependencies

- V1-RMD-1258
- V1-RMD-1260
- V1-RMD-1250
- V1-RMD-431

## Blocker

- Yüzey yetersiz: kural servis katmanında kalacağı için `StockMasterService` kurucusu modifier eşlemesi deposunu alır; bu kurucuyu kullanan
  16 test dosyası ve gap okuması bu göreve dahil değildir. Bu görev ancak yerine geçen V1-RMD-1261 `Done` olduğunda kapanır; kendi
  yüzeyinde uygulanmaz.

## Acceptance evidence

1. Kırmızı: yeni testler düzeltme öncesi başarısız (`evidence/V1-RMD-1259/red-*.log`).
2. Yeşil: listelenen test projeleri, arch testleri, migrate ve client gate exit 0 (`evidence/V1-RMD-1259/green-*.log`,
   `client-build-gate.log`).
3. M1-M4 kırmızı; `cp` yedeği ve `cmp` ile geri alındı (`evidence/V1-RMD-1259/mutation-*.log`).
4. Allowlist diff, `plan_audit_tool.py validate` ve `consistency_audit.py` temiz; `REVIEWS.md` içinde üç inceleme PASS.
5. Elle senaryo: eksik lokasyonlu ürün siparişi tamamlanır, uyarı listesinde görünür, lokasyon atanınca liste boşalır;
   void sonrası stok değişmez.

## Handoff

- V1-RMD-1261
