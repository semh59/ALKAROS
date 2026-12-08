# V1-RMD-1261 - Ürün ve modifier yalnız varsayılan lokasyonu olan stok kalemine bağlanır; eksik kayıtlar satışı durdurmaz (V1-RMD-1259 yerine)

- Task ID: V1-RMD-1261
- Status: Blocked
- Assignee: Unassigned
- Work type: implementation
- Surface state: Existing

## Goal

Ürün kararı (PO, 2026-12-03): bir ürün, varsayılan lokasyonu (`stock_items.default_location_id`) olmayan bir stok kalemine
bağlanamaz; Türkçe mesajla reddedilir. CTO kararları (2026-12-04): (a) atlanan düşümlerin listesi türetilmiştir, kalıcı tablo
yoktur; (b) modifier stok eşlemeleri de aynı kayıt kuralına girer; (c) kural servis katmanında tutulur (`StockMasterService`);
uç katmanında yalnız bir koruma yapılmaz. Kuralın kurulmasından önce oluşmuş eksik kayıtlar satışı durdurmaz: stok düşümü yapılmaz
ve yönetici eksik kalemlerin listesini görür.

Bu görev V1-RMD-1259'un yerine geçer. 1259 `Blocked` durumuna alınır: kural servis katmanında kalacağı için
`StockMasterService` kurucusu modifier eşlemesi deposunu alır ve bu kurucuyu kullanan 16 test dosyası değişir; bu dosyalar 1259 yüzeyinde
değildi. Bağımlılık V1-RMD-1262 (R9) olarak eklendi: R9 önce kapanır.

Kod kanıtı (`git grep`, 2026-12-08):

- Ürün bağlama kuralı yok: `StockMasterEndpoints.cs` POST `/products/{id}/stock-mappings` -> `StockMasterService.AssignProductToStockItemAsync`
  yalnız stok kaleminin varlığını denetler (`StockMasterService.cs:136-149`).
- Modifier bağlama doğrudan repository'ye yazar: `StockMasterEndpoints.cs:149-158` (`IModifierStockMappingRepository.AddOrUpdateAsync`).
  Kural için servis yoluna alınır (`StockMasterService.AssignModifierToStockItemAsync`); kurucuya `IModifierStockMappingRepository` eklenir.
- Varsayılan lokasyonu temizleme: PUT `/stock-items/{id}/default-location` (`StockMasterEndpoints.cs:271-292`) bakiye satırı
  varsa 409 `STOCK_LOCATION_LOCKED` verir; bağlı ürün kontrolü yoktur. `StockMasterService.SetDefaultLocationAsync` null kabul eder
  (`StockMasterService.cs:111-134`).
- Lokasyon silme: `PostgresStockLocationRepository.cs:134`. FK `ON DELETE SET NULL` lokasyonu boşaltır. Karar: bu yol kural
  kapsamında değildir; oluşan eksik kayıt uyarı listesinde görünür ve satışı durdurmaz.
- Eksik lokasyon çalışma zamanında bugün 409 üretir (satışı durdurur): `OrderStockConsumptionService.cs:185` (ürün) ve
  `:450` (modifier), `StockItemHasNoDefaultLocationException` (`:518-`). Çağıranlar: `OrderManagementEndpoints.cs:1442-1443`
  (409 `STOCK_ITEM_MISCONFIGURED`), `OnlineOperationsEndpoints.cs:384`, `NfcOrderingStore.cs:384`,
  `PendingOrderConfirmationStore.cs:338-349` (gap `StockItemHasNoDefaultLocation`), `PostgresCrossChannelPortionArbiter.cs:69`
  (`UnconfiguredLine`), `CrossChannelReservationModels.cs:102`, `ApiErrorCatalog.cs:721`.
- Yemeksepeti: `YemeksepetiOrderIntakeService.cs` (`UnconfiguredLines` loglar) ve `YemeksepetiStatusSyncService.cs`.
  Trendyol Go intake arbiter kullanmaz; değişmez (residual not).
- İstemci: `STOCK_ITEM_MISCONFIGURED` yalnız Host dosyalarında geçer; Cashier, WaiterPwa ve PosTerminal'de bağlı metin yoktur.
  Mevcut uyarı: `StockSection.tsx:100`, `StockSection.test.tsx:158-177`.
- Sipariş void/iptal/iade geri alması (`OrderItemVoidEffects.cs:55-95`, `OrderCancellationStore.cs:100`, `PaymentRefunds.cs:299-313`,
  `StockMovementReversalService.cs:83-110`) kayıtlı hareketleri ters çevirir; değişmez, kanıt testleri eklenir.
- Stok kalemine bağlı eşlemeler: `IProductStockMappingRepository.GetByStockItemIdAsync` mevcut; `IModifierStockMappingRepository`
  için bu okuma yoktur ve eklenir.
- `StockMasterService` kurucusunu doğrudan kullanan 16 test dosyası (`git grep "new StockMasterService("`); listesi Sınırlı ek'tedir.
- Demo ve E2E tohumları ürün eşlemesini doğrudan SQL ile yazar; her stok kaleminin lokasyonu var; değişmez.
- Migration yok. Kısıt eklenmez (mevcut satırlar migrate'i kırar).

Plan varsayımları (CTO onaylı):

1. Kayıt kuralı `StockMasterService` içinde uygulanır. Veritabanı kısıtı eklenmez.
2. Eksik kayıtlar için ayrı tablo yok. Uyarı listesi türetilmiş bir okumadır: bağlı ürün veya modifier eşlemesi olan ve varsayılan
   lokasyonu boş stok kalemleri. Satış sırasında atlanan düşüm `LogWarning` ile loglanır. Listeyi kapatmanın yolu lokasyon atamasıdır.
3. Modifier stok eşlemesi kayıt kuralına girer (CTO 2026-12-04). Çalışma zamanında modifier satırı da aynı şekilde atlanır.
4. Temizleme kuralı (`SetDefaultLocationAsync` null) için bağlı ürün veya modifier eşlemesi olan stok kalemi için servis okuması
   yapılır; bu okuma iki depodan gelir.

## Owned surface

- `plan/v1/remediation/V1-RMD-1261-stock-item-default-location-rule-save-and-runtime.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1261/**`

- Sınırlı ek — aşağıdaki yollar başka görevlerin (Done veya ilgili) sahipliğindedir; bu görev yalnız listelenen değişikliği yapar
(geri-tik olmadan):

  - src/Modules/Inventory/StockMaster/Exceptions.cs (yeni `StockItemDefaultLocationRequiredException`, `StockItemHasNoDefaultLocationException` sınıfları)
  - src/Modules/Inventory/StockMaster/StockMasterService.cs (kurucuya `IModifierStockMappingRepository`; `AssignProductToStockItemAsync`, yeni `AssignModifierToStockItemAsync`, `SetDefaultLocationAsync` kontrolleri)
  - src/Modules/Inventory/StockMaster/IStockMasterService.cs (yeni `AssignModifierToStockItemAsync` imzası ve gap okuma imzası)
  - src/Modules/Inventory/StockMaster/IProductStockMappingRepository.cs (yalnız lokasyonsuz kalemleri listeleyen okuma)
  - src/Modules/Inventory/StockMaster/PostgresProductStockMappingRepository.cs (yalnız bu okumanın SQL'i)
  - src/Modules/Inventory/ModifierStock/IModifierStockMappingRepository.cs (`GetByStockItemIdAsync` ve lokasyonsuz kalemleri listeleyen okuma)
  - src/Modules/Inventory/ModifierStock/PostgresModifierStockMappingRepository.cs (yalnız bu okumaların SQL'i)
  - src/Modules/Inventory/InventoryModule.cs (yalnız DI kaydının değişmediğinin doğrulanması; değişiklik beklenmez)
  - src/Host/Experience/Inventory/StockMasterEndpoints.cs (modifier POST'un servis yolu, yeni `GET /stock-configuration-gaps` ucu, default-location yanıt eşlemesi)
  - src/Host/Experience/Inventory/StockMasterContracts.cs (yalnız yeni gap yanıt sözleşmesi)
  - src/Host/Experience/Orders/OrderStockConsumption/OrderStockConsumptionService.cs (yalnız ürün ve modifier satırlarında lokasyon kontrolü: istisna yerine atla + LogWarning; eski istisna sınıfı silinir)
  - src/Host/Experience/Orders/OrderManagementEndpoints.cs (yalnız `StockItemHasNoDefaultLocationException` eşlemesi kaldırılır)
  - src/Host/Experience/OnlineOrdering/OnlineOperationsEndpoints.cs (yalnız istisna yakalaması kaldırılır)
  - src/Host/Experience/NfcOrdering/NfcOrderingStore.cs (yalnız istisna yakalaması kaldırılır)
  - src/Host/Experience/Orders/PendingOrderConfirmation/PendingOrderConfirmationStore.cs (yalnız `StockItemHasNoDefaultLocation` gap dalı kaldırılır)
  - src/Modules/Inventory/CrossChannelReservation/PostgresCrossChannelPortionArbiter.cs (yalnız lokasyonsuz kalemi `UnconfiguredLine` yerine atlama)
  - src/Modules/Inventory/CrossChannelReservation/CrossChannelReservationModels.cs (yalnız `StockItemHasNoDefaultLocation` üyesi kaldırılır)
  - src/Host/Experience/OnlineOrdering/YemeksepetiOrderIntakeService.cs (yalnız gap loglaması; TGO intake değişmez)
  - src/Host/Experience/OnlineOrdering/YemeksepetiStatusSyncService.cs (yalnız inceleme; kaldırılan üye kullanılıyorsa aynı değişiklik)
  - src/Host/Composition/Errors/ApiErrorCatalog.cs (yalnız `STOCK_ITEM_MISCONFIGURED` eşlemesi yeni istisna sınıflarına bağlanır)
  - src/Clients/PosTerminal/src/features/management-stock/stockApi.ts (yalnız gap GET çağrısı)
  - src/Clients/PosTerminal/src/features/management-stock/StockSection.tsx (yalnız bağlama/temizleme hata metni ve uyarı listesi)
  - src/Clients/PosTerminal/src/features/management-stock/StockSection.test.tsx (yalnız yeni UI ve API testleri)
  - src/Clients/PosTerminal/src/strings.ts (paylaşılan Türkçe sözlük; yalnız yeni metinler)
  - tests/Modules/Inventory/StockMaster/StockMasterDomainTests.cs (kural ve fake'ler)
  - tests/Modules/Inventory/StockMaster/StockMasterDatabaseTests.cs (kalıcı kural testleri)
  - tests/Host/Experience/Inventory/StockMasterHttpTests.cs (bağlama, modifier bağlama, temizleme ve gap GET testleri)
  - tests/Host/Errors/ApiErrorCatalogTests.cs (yalnız iki istisnanın eşlemesi)
  - tests/Host/Experience/NfcOrdering/NfcOrderingHttpTests.cs (yalnız satır 210 testinin yeni beklentisi ve adı)
  - tests/Modules/Inventory/CrossChannelReservation/CrossChannelPortionArbiterTests.cs (yalnız lokasyonsuz kalem beklentisi)
  - tests/Host/Experience/Orders/TableDraft/OrderManagementTableDraftHttpTests.cs (yalnız lokasyonsuz kalemle sipariş, uyarı ve void/iptal geri alma testleri)
  - tests/Host/Experience/Billing/PaymentRefundHttpTests.cs (yalnız lokasyonsuz kalemle iade testi ve lokasyonlu iade geri alma korunumu)
  - tests/Architecture/ApiConventions/api_convention_allowlist.json (yalnız yeni GET ucu için gerekirse tek girdi)
  - tests/Modules/Inventory/BalanceProjection/StockBalanceDatabaseTests.cs (yalnız kurucuya yeni argüman)
  - tests/Modules/Inventory/CrossChannelReservation/CrossChannelReservationTestDatabase.cs (yalnız kurucuya yeni argüman)
  - tests/Modules/Inventory/ManualAdjustments/ManualAdjustmentDatabaseTests.cs (yalnız kurucuya yeni argüman)
  - tests/Modules/Inventory/MovementLedger/StockMovementDatabaseTests.cs (yalnız kurucuya yeni argüman)
  - tests/Modules/Inventory/MovementReversal/PartialStockReturnTests.cs (yalnız kurucuya yeni argüman)
  - tests/Modules/Inventory/MovementReversal/StockMovementReversalDatabaseTests.cs (yalnız kurucuya yeni argüman)
  - tests/Modules/Inventory/PhysicalCounts/PhysicalCountDatabaseTests.cs (yalnız kurucuya yeni argüman)
  - tests/Modules/Inventory/PortionReservations/CancellationEffects/PortionReservationCancellationEffectsDatabaseTests.cs (yalnız kurucuya yeni argüman)
  - tests/Modules/Inventory/PortionReservations/Concurrency/PortionReservationConcurrencyDatabaseTests.cs (yalnız kurucuya yeni argüman)
  - tests/Modules/Inventory/PortionReservations/Lifecycle/PortionReservationLifecycleDatabaseTests.cs (yalnız kurucuya yeni argüman)
  - tests/Modules/Inventory/ReservationBalanceProjection/ReservationBalanceProjectionDatabaseTests.cs (yalnız kurucuya yeni argüman)
  - tests/Modules/Inventory/WasteRecording/WasteRecordingDatabaseTests.cs (yalnız kurucuya yeni argüman)
  - tests/Modules/Menu/CounterProjection/DailyMenuCounterEndToEndTests.cs (yalnız kurucuya yeni argüman)
  - tests/Modules/OnlineOrdering/AvailabilityPublishing/AvailabilityPublicationTests.cs (yalnız kurucuya yeni argüman)

Migration, csproj, lock dosyası ve paket değişmez. Yeni dosya eklenmez. `HostComposition.cs`, `DualScreenApplication.cs`,
`MigrationManifest.cs` ve `PermissionSplitDatabase.cs` bu göreve dahil değildir. Kapsam dışı dosya gerekirse yürütme durur ve yeni
plan commit'i açılır. `RecipeLifecycleService.cs` bu göreve dahil değildir (V1-RMD-1262).

## In scope

1. Ürün bağlama kuralı: `AssignProductToStockItemAsync`, stok kaleminin `DefaultLocationId` değeri null ise
   `StockItemHasNoDefaultLocationException` fırlatır. Türkçe mesaj: "Bu stok kalemi için varsayılan lokasyon tanımlı değil;
   ürün bağlamadan önce lokasyon seçin." HTTP 409 `STOCK_ITEM_MISCONFIGURED`. Bağlama mevcut ise tekrar yazılmaz.
2. Modifier bağlama kuralı: `AssignModifierToStockItemAsync` aynı kontrolü yapar; `StockMasterEndpoints` modifier POST ucu bu servis
   yolunu kullanır (doğrudan repository çağrısı kalkar). Aynı 409 ve mesaj.
3. Temizleme kuralı: `SetDefaultLocationAsync` null değer için, stok kalemine bağlı en az bir ürün veya modifier eşlemesi varsa
   `StockItemDefaultLocationRequiredException` fırlatır. Türkçe mesaj: "Bu stok kalemi bir ürüne bağlı; varsayılan lokasyon boş
   bırakılamaz." HTTP 409 `STOCK_ITEM_MISCONFIGURED`. Bağlı değilse temizleme (bakiye kilidi kuralı dahil) mevcut gibi çalışır.
4. Çalışma zamanı: `OrderStockConsumptionService` ürün satırında ve modifier satırında lokasyon yoksa satırı atlar, `LogWarning`
   (stok kalemi ve malzeme kimlikleri) yazar; istisna fırlatmaz; sipariş tamamlanır. Atlanan satır için stok hareketi ve teorik kayıt
   yazılmaz. `StockItemHasNoDefaultLocationException` (Host sınıfı) silinir.
5. Çağıranlar: `OrderManagementEndpoints`, `OnlineOperationsEndpoints`, `NfcOrderingStore` ve `PendingOrderConfirmationStore` eski
   lokasyon yakalamasını kaldırır. Sipariş eksik lokasyonla normal akışta tamamlanır. `PostgresCrossChannelPortionArbiter` lokasyonsuz
   kalemi `UnconfiguredLine` yapmaz; yalnız rezervasyonu atlar (stok ayrılmaz). `StockConfigurationGap.StockItemHasNoDefaultLocation`
   üyesi silinir.
6. Uyarı listesi (okuma): `GET /api/v1/management/inventory/stock-configuration-gaps` lokasyonu boş stok kalemlerine bağlı ürün ve
   modifier eşlemelerini döner (eşleme türü, kimlik ve ad; stok kalemi kimliği ve adı). Yetki: mevcut
   `GET /products/{id}/stock-mappings` ile aynı izin. Yeni migration yok. ApiConventions taraması çalışır.
7. Yönetim UI (`StockSection`): uyarı listesi bölümü ("Varsayılan lokasyonu eksik stok kalemleri") ve her satırda "Lokasyon ata"
   eylemi (mevcut PUT default-location). Bağlama ve temizleme hataları yalnız Türkçe sözlükten gösterilir; `STOCK_ITEM_MISCONFIGURED`
   için ham kod veya İngilizce metin gösterilmez.
8. Void / iptal / iade: geri alma kodu değişmez; kanıt testleri:
   a. Lokasyonsuz kalemle satış -> sipariş iptali/void -> stok değişmez (hareket yok).
   b. Lokasyonsuz kalemle satış -> yönetici lokasyon atar -> void -> stok geri eklenmez (hareket yok).
   c. Lokasyonlu satış -> void/iade -> hareket geri alınır (mevcut davranış korunur).
9. Kırmızı (düzeltme öncesi, `evidence/V1-RMD-1261/red-*.log`): kural yok kayıt 409 bekler (ürün ve modifier); temizleme bağlıyken 409;
   bağlı değilken temizleme 200; sipariş lokasyonsuzken 200 ve hareket yok; uyarı listesi eksik kalemi döner;
   `NfcOrderingHttpTests` ve arbiter testleri yeni beklentiyle.
10. Yeşil: `tests/Modules/Inventory`, `tests/Host/Experience/Inventory`, `tests/Host/Experience/Orders` (TableDraft üç ad grubu),
    `tests/Host/Experience/NfcOrdering`, `tests/Host/Experience/OnlineOrdering`, `tests/Host/Experience/Billing` (`PaymentRefundHttpTests`),
    `tests/Host/Errors`, `tests/Architecture/ApiConventions`, `tests/Architecture/ModuleBoundaries` exit 0; migrate boş veritabanında exit 0.
    Client: `node tools/client-build-gate/clientBuildGate.js --base <görev başlangıç commit'i>` exit 0 (lint, tsc, vite build).
    Vitest: `StockSection.test.tsx` tek fork.
11. Mutasyon (en az 4, `cp` yedeği, geri alma, `cmp`): M1 ürün bağlama kuralı kaldırılır; M2 modifier bağlama kuralı kaldırılır;
    M3 temizleme kuralı kaldırılır; M4 çalışma zamanı atlama yerine yeniden istisna fırlatılır.
12. Kanıt: `evidence/V1-RMD-1261/` altında kırmızı, yeşil, mutasyon, diff, allowlist, client gate, plan-audit ve
    consistency-audit çıktıları; `RESULT.md`, `REVIEWS.md`. İncelemeler: `qa-backend`, `qa-frontend`, `qa-test-kalitesi`
    (salt okunur; üç inceleme). FAIL bulgu düzeltme ve ikinci tur gerektirir. Kanıt son kod değişikliğinden sonra üretilir.

## Out of scope

- Veritabanı `CHECK`/`NOT NULL` kısıtı, tablo, migration ve kalıcı uyarı kaydı (CTO kararı: türetilmiş liste).
- Lokasyon silmenin (FK `SET NULL`) kayıt kuralına bağlanması: karar gerektirir; bu görevde uyarı listesinde görünür.
- `PRODUCT_STOCK_NOT_CONFIGURED` (ürünün hiç eşlemesi yok): değişmez.
- Trendyol Go intake: arbiter kullanmaz, kural dışıdır; değişmez.
- Raporlama atfı (`PostgresMenuInventoryReportingService.cs`): değişmez.
- Demo ve E2E tohum dosyaları: değişmez.
- Stok hareketi, sayım, fire ve transfer uçları.
- İstemcide `PRODUCT_STOCK_NOT_CONFIGURED` metni ve diğer ekranlar.

## Dependencies

- V1-RMD-1262
- V1-RMD-1258
- V1-RMD-1260
- V1-RMD-1250
- V1-RMD-431

## Blocker

- Yüzey eksik: `tests/Host/Experience/Orders/Confirmation/QrOrderExpiryHostedServiceTests.cs` `PendingOrderConfirmationStore`
  kurucusunu kullanır ve kurucudan `stockMappings` argümanı kaldırıldığı için derlenmesi bu dosyanın değişmesini gerektirir; dosya
  bu görevin yüzeyinde yoktur. Bu görev ancak yerine geçen V1-RMD-1263 `Done` olduğunda kapanır; kendi yüzeyinde uygulanmaz.

## Acceptance evidence

1. Kırmızı: yeni testler düzeltme öncesi başarısız (`evidence/V1-RMD-1261/red-*.log`).
2. Yeşil: listelenen test projeleri, arch testleri, migrate ve client gate exit 0 (`evidence/V1-RMD-1261/green-*.log`, `client-build-gate.log`).
3. M1-M4 kırmızı; `cp` yedeği ve `cmp` ile geri alındı (`evidence/V1-RMD-1261/mutation-*.log`).
4. Allowlist diff, `plan_audit_tool.py validate` ve `consistency_audit.py` temiz; `REVIEWS.md` içinde üç inceleme PASS.
5. Elle senaryo: eksik lokasyonlu ürün siparişi tamamlanır, uyarı listesinde görünür, lokasyon atanınca liste boşalır; void sonrası stok değişmez.

## Handoff

- V1-RMD-1263
