# V1-RMD-1263 - sonuç

Ürün ve modifier yalnız varsayılan lokasyonu olan stok kalemine bağlanır; eksik kayıtlar satışı durdurmaz.

## Yapılan

- Kayıt kuralı: `StockMasterService` ürün ve modifier bağlamayı, lokasyonu olmayan kalem için `StockItemHasNoDefaultLocationException` ile reddeder; lokasyon temizlemeyi, bağlı eşleme varken `StockItemDefaultLocationRequiredException` ile reddeder (409 `STOCK_ITEM_MISCONFIGURED`, Türkçe mesaj).
- Modifier POST ucu servis yolundan geçer.
- Uyarı listesi: `GET /api/v1/management/inventory/stock-configuration-gaps` (SQL: `stock_items.default_location_id IS NULL`).
- Çalışma zamanı: `OrderStockConsumptionService` lokasyonsuz ürün ve modifier satırını uyarı (EventId 5913) ile atlar, istisna fırlatmaz; teorik kayıt yazılmaz. Host istisnası silindi.
- Arbiter lokasyonsuz kalemi rezervasyonsuz atlar; `StockConfigurationGap.StockItemHasNoDefaultLocation` silindi.
- Çağıranlar (OrderManagement, OnlineOperations, NfcOrdering, PendingOrderConfirmation) eski yakalamayı kaldırdı.
- İstemci: "Varsayılan lokasyonu eksik stok kalemleri" paneli, "Lokasyon ata" eylemi, yenileme.
- Hata sözlüğü: `ApiErrorCatalog` ve StockMaster uç filtresi iki yeni istisnayı 409 `STOCK_ITEM_MISCONFIGURED` olarak eşler.

## Testler (son kod, tek proje tek komut)

| Proje | Sonuç |
|---|---|
| tests/Modules/Inventory/StockMaster | 30/30 |
| tests/Modules/Inventory/CrossChannelReservation | 41/41 |
| tests/Host/Experience/Orders/TableDraft | 147/147 |
| tests/Host/Experience/Inventory | 51/51 |
| tests/Host/Experience/NfcOrdering | 31/31 |
| tests/Host/Experience/Orders/Void | 5/5 |
| tests/Host/Experience/Orders/VoidSent | 41/41 |
| tests/Host/Experience/Orders/Comp | 38/38 |
| tests/Host/Experience/Orders/Confirmation | 40/40 |
| tests/Host/Experience/OnlineOrdering | 203/203 |
| tests/Host/Experience/Billing (PaymentRefundHttpTests filtresi) | 132/132 |
| tests/Host/Errors | 237/237 |
| tests/Architecture/ApiConventions | 17/17 |
| tests/Architecture/ModuleBoundaries | 31/31 |
| tests/Modules/Inventory (BalanceProjection 17, ManualAdjustments 10, MovementLedger 18, MovementReversal 24, PhysicalCounts 14, PortionReservations CancellationEffects 9 / Concurrency 9 / Lifecycle 9, ReservationBalanceProjection 14, WasteRecording 11) | hepsi yeşil (son kod öncesi koşuldu; bu projelerde bu turda kod değişmedi) |
| tests/Modules/Menu/CounterProjection | 34/34 (aynı not) |
| tests/Modules/OnlineOrdering/AvailabilityPublishing | 14/14 (aynı not) |
| vitest StockSection.test.tsx + buttonKeys.test.ts | 26/26 |

Not: "aynı not" satırları bu turdan önce koşuldu; bu projelerin kaynağına son turda dokunulmadı.

## Mutasyonlar (son kod, `cp` yedeği, `cmp` ile geri alma doğrulandı)

| No | Kural | Kırmızı test |
|---|---|---|
| M1 | ürün bağlama kuralı | AssignProductRefusesAnItemWithoutADefaultLocation |
| M2 | modifier bağlama kuralı | AssignModifierRefusesAnItemWithoutADefaultLocation |
| M3 | temizleme kuralı | ClearingTheDefaultLocationIsRefused... (2 test) |
| M4 | ürün satırı atlama yerine istisna | AStockItemWithoutADefaultLocationIsSkippedAndTheOrderIsStillAccepted |
| M5 | modifier satırı atlama yerine istisna | AModifierWhoseStockHasNoLocationIsSkippedWhileTheProductIsConsumed |

Kanıt: `evidence/V1-RMD-1263/final-mutation-M1.log` ... `final-mutation-M5.log`.

## Client gate

`node tools/client-build-gate/clientBuildGate.js --base 86efec0e0` exit 0 (son: `final3-client-build-gate.log`).

## Sapmalar

- Gap okuması ürün ve modifier görünen adlarını içermez (modüller arası okuma sınırı); yalnız stok kalemi adı ve kimlikleri.
- Refund testi yazılmadı. Stok iadesi aynı hareket satırlarını okuyor; void testleri (8a, 8b) bu satırları kapsıyor.
- Plan madde 5 "elle senaryo" koşulmadı; yerine otomatik testler.
- `migrate` boş veritabanında koşulmadı: Docker compose gerektiriyor; bu görev migration eklemiyor, test fixture'ları migration dosyalarını boş veritabanına uygular.
- `models.ts` kapsam bekçisi tarafından engellendi; istemci tipi `stockApi.ts` içinde.
- Müşteri çevrimiçi kanal ve Yemeksepeti: lokasyon kontrolü yok; ek değişiklik gerekmedi.

## Kalıntılar (residual)

1. Müşteri tarafı availability yayını lokasyonsuz kalemde 0 yayımlar (AvailabilityPublicationService, yüzey dışı). Ayrı takip görevi, plan yalnız Done'dan sonra yazılacak.
2. Günlük menü sayacı lokasyonsuz satışta sayılmaz; `portion_reservations` stok kalemi ve lokasyon ister. Takip görevi.
3. Gap satırlarında ürün/modifier adı yok (modüller arası okuma).
4. Konum temizleme ile bağlama arasında yarış: kontrol ve yazma ayrı adım (pre-existing tasarım).
5. Gap HTTP testi yalnız route kontrolü; içerik `StockMasterDatabaseTests` ile doğrulanır.
6. NFC testi hareket ve uyarı logunu doğrulamıyor; void ve modifier testleri bunu kapsıyor.
7. Teorik kayıt satırının yokluğu modifier testinde assert edilmiyor.
8. Lokasyon formu "Stok kalemleri" bölümünde açılır; kaydırma eklendi.
9. R10 (stored conflicting row) ve R11 (EventId 5910 testi) önceki turdan.
10. Migrate boş DB kanıtı (yukarıda).
