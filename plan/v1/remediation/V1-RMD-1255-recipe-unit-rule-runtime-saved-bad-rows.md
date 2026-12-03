# V1-RMD-1255 - Kayıtlı kötü reçete satırları çalışma zamanında sessizce dönüştürülmez, satış durdurulmaz (V1-RMD-1252 yerine)

- Task ID: V1-RMD-1255
- Status: Blocked
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

V1-RMD-1254 kayıt yollarını kapatır; kural tanımlanmadan önce kaydedilmiş ya da kopyalanmış kötü reçete satırları
çalışma zamanında hâlâ `UnitConverter` 1:1 yolundan geçebilir (aynı boyutlu, farklı birim kodları; örneğin `adet` ve
`koli` ikisi de `Count`, dönüşüm 1:1 döner). Bu görev üç çalışma zamanı yolunu düzeltir. Kural: satış hiçbir durumda
durdurulmaz; kötü satır hiçbir durumda sessizce dönüştürülmez; kötü satır yöneticiye raporlanır.

- Satış (`OrderStockConsumptionService.RecordTheoreticalConsumptionAsync`, teorik tüketim kaydı): sipariş tamamlanır.
  Kural eksik (veya stok kalemi silinmiş) malzeme satırı teorik kayda yazılmaz, `ILogger.LogWarning` ile ürün ve malzeme
  kimliği kaydedilir. Yönetici bu satırı V1-RMD-1254 `GET /unit-gaps` raporunda görür. Stok düşümü ürün eşlemesinden
  yapıldığı için (reçete birimi kullanılmaz) stok hareketi ve ödeme akışı değişmez.
- Üretim partisi (`ProductionStockEffectService`): kural eksikse parti reddedilir (`InvalidProductionStockEffectException`
  ve parti/verim birimi için `ProductionBatchUnitMismatchException`). Hiçbir `production_consumptions` satırı ya da stok
  hareketi yazılmaz. Üretim satış değildir; mevcut hata tipleri kullanılır.
- Reçete maliyet anlık görüntüsü (`RecipeCostSnapshotService`): kural eksikse anlık görüntü yazılmaz; yönetici Türkçe
  422 `UNIT_RULE_MISSING` alır. Bugün `Convert` 1:1 kabul edip yanlış maliyeti kalıcı yazar.

Yaklaşım: `IUnitConverter.HasDefinedConversion(from, to)` tek kontrol noktasıdır: aynı kod (büyük/küçük harf ve boşluk
yok sayılır), `HasStandardConversion` ya da bellekte kayıtlı özel kural (iki yön). Bellekteki kurallar
`UnitConversionLoaderHostedService` ile veritabanından yüklenir ve `POST /unit-conversions` ile güncellenir; böylece
Production, Orders ve Recipes modülleri `Recipes` modülünü referans almadan aynı kuralı kullanır (modül sınırı korunur).

Kod kanıtı (bu görev açılmadan okundu):

- `src/Modules/Production/StockEffects/ProductionStockEffectService.cs` satır 196-212 (ingredient `Convert`, yalnız
  `UnknownUnitException` ve `IncompatibleUnitDimensionException` yakalanır) ve 605-615 (`ActualQuantityInYieldUnit`).
- `src/Host/Experience/Orders/OrderStockConsumption/OrderStockConsumptionService.cs` satır 309-358
  (`RecordTheoreticalConsumptionAsync`, `TryConvert` 1:1 kabul eder; bu serviste `ILogger` yoktur; kurucu 11 parametre).
- `src/Modules/Recipes/CostSnapshots/IRecipeCostSnapshotService.cs` satır 81 (`Convert`); `RecipeCostSnapshotService`
  kurucusu zaten `IUnitConverter` alır, değişmez.
- `src/Host/Composition/Errors/ApiErrorCatalog.cs` `RecipeCostSnapshots` alanı (satır 392-) ve `ProductionManagement`
  alanı (satır 278-; `InvalidProductionStockEffectException` zaten eşlenir).

Tüketici taraması (bu görev açılmadan yapıldı):

- `OrderStockConsumptionService` kurucusu iki yerde elle çağrılır: `tests/Host/Experience/Orders/Confirmation/QrOrderExpiryHostedServiceTests.cs`
  satır 167 (`CreateStore`). DI: `NfcOrderingEndpoints.cs` ve `OrderManagementEndpoints.cs` `TryAddSingleton<OrderStockConsumptionService>()`
  (ILogger<T> host loglamasında otomatik çözülür). Başka `new OrderStockConsumptionService(` yoktur.
- `ProductionStockEffectService` kurucusu `ProductionModule.cs` (RegisterTransient) ve
  `tests/Modules/Production/StockEffects/ProductionStockEffectsDatabaseTests.cs` satır 99; kurucu değişmez.
- `RecipeCostSnapshotService` kurucusu `RecipesModule.cs` ve `RecipeCostSnapshotDatabaseTests.cs` satır 80; değişmez.
- `IUnitConverter` uygulayıcısı yalnız `UnitConverter` (`grep` ile doğrulandı); yeni üye tek uygulamaya eklenir.
  Yeni DI kaydı yoktur.
- `ApiErrorCatalog` yeni istisna için yalnız `RecipeCostSnapshots` alanına kol ekler; yeni endpoint yoktur, ApiConventions
  allowlist ve `strings.ts` değişmez (UI metni yoktur; Türkçe mesaj `UserMessage` içindedir).
- Mevcut teorik tüketim testleri: `tests/Host/Experience/Orders/TableDraft/OrderManagementTableDraftHttpTests.cs` (satır 1967).

## Owned surface

- `plan/v1/remediation/V1-RMD-1255-recipe-unit-rule-runtime-saved-bad-rows.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1255/**`
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/BuildingBlocks/Measurements/IUnitConverter.cs (V1-RMD-319, V1-RMD-660, V1-RMD-1254 sahipliğinde; yalnız `HasDefinedConversion` imzası)
  - src/BuildingBlocks/Measurements/UnitConverter.cs (V1-RMD-319, V1-RMD-660, V1-RMD-1254 sahipliğinde; yalnız `HasDefinedConversion` uygulaması)
  - tests/BuildingBlocks/Measurements/DimensionSafeUnitTests.cs (V1-RMD-319, V1-RMD-660, V1-RMD-1254 sahipliğinde; yalnız `HasDefinedConversion` testleri)
  - src/Modules/Production/StockEffects/ProductionStockEffectService.cs (V1-RMD-344, V1-RMD-419, V1-RMD-777, V11-RMD-002 sahipliğinde; yalnız iki dönüşüm noktasında kural kontrolü)
  - tests/Modules/Production/StockEffects/ProductionStockEffectsDatabaseTests.cs (V1-RMD-344, V1-RMD-419, V11-RMD-002 sahipliğinde; yalnız kural eksik parti testleri)
  - src/Host/Experience/Orders/OrderStockConsumption/OrderStockConsumptionService.cs (V1-RMD-144, V1-RMD-152, V1-RMD-357, V1-RMD-486, V1-RMD-1244 sahipliğinde; yalnız `RecordTheoreticalConsumptionAsync` kural kontrolü ve `ILogger<OrderStockConsumptionService>` kurucu parametresi)
  - tests/Host/Experience/Orders/Confirmation/QrOrderExpiryHostedServiceTests.cs (V11-RCP-004, V1-RMD-780, V12-QRO-002 sahipliğinde; yalnız `CreateStore` içindeki kurucu çağrısına `NullLogger` argümanı)
  - tests/Host/Experience/Orders/TableDraft/OrderManagementTableDraftHttpTests.cs (V1-RMD-123, V1-RMD-128, V1-RMD-160 sahipliğinde; yalnız kural eksik malzemeli siparişin tamamlandığını ve teorik kayıt yazılmadığını doğrulayan yeni test)
  - src/Modules/Recipes/CostSnapshots/IRecipeCostSnapshotService.cs (V1-RMD-333, V11-RCP-002 sahipliğinde; yalnız dönüşüm noktasında kural kontrolü)
  - src/Modules/Recipes/CostSnapshots/Exceptions.cs (V1-RMD-333 sahipliğinde; yalnız `StockUnitRuleMissingException`)
  - src/Host/Composition/Errors/ApiErrorCatalog.cs (V1-RMD-431 sahipliğinde; yalnız `RecipeCostSnapshots` alanına `StockUnitRuleMissingException` kolu)
  - tests/Host/Errors/ApiErrorCatalogTests.cs (V1-RMD-1134, V1-RMD-431 sahipliğinde; yalnız yeni kolun testi)
  - tests/Modules/Recipes/CostSnapshots/RecipeCostSnapshotDatabaseTests.cs (V1-RMD-333, V1-RMD-423 sahipliğinde; yalnız kural eksik anlık görüntü testi)

Migration, csproj, lock dosyası ve paket değişmez. Yeni dosya eklenmez; yeni test sınıfı yerine mevcut test dosyalarına
yeni test metotları eklenir. Yeni DI kaydı ve yeni endpoint yoktur. `HostComposition.cs` ve `DualScreenApplication.cs`
bu göreve dahil değildir. Kapsam dışı dosya gerekirse yürütme durur ve yeni plan commit'i açılır.

## In scope

1. Kırmızı testler (düzeltme öncesi başarısız; kayıt `evidence/V1-RMD-1255/red-*.log`, düzeltme commit'inden önce alınır):
   - `HasDefinedConversion`: aynı kod doğru (`adet`-`ADET ` boşluklu); `kg`-`g` doğru; kayıtlı `koli->adet` kuralı varken
     `adet->koli` doğru; kural yokken `adet`-`koli` yanlış; `kg`-`adet` yanlış; bilinmeyen birim yanlış.
   - Üretim: `adet` malzemeli reçete, `kg` stok kalemi (kural yok) → parti `InvalidProductionStockEffectException` ile
     reddedilir; `production_consumptions` ve stok hareketi yazılmaz. Aynı durumda kayıtlı kural varken parti başarılı.
   - Üretim verim birimi: parti birimi `koli`, verim birimi `adet`, kural yok → `ProductionBatchUnitMismatchException`.
   - Maliyet: kural yoksa `RecipeCostSnapshotService` `StockUnitRuleMissingException` fırlatır, anlık görüntü satırı
     yazılmaz; `ApiErrorCatalog` 422 `UNIT_RULE_MISSING` ve Türkçe mesaj döner.
   - Sipariş: kural eksik `adet` malzemeli ürün siparişi tamamlanır (sipariş durumu başarılı, ürün stok eşlemesi düşer),
     bu malzeme için teorik kayıt yazılmaz; aynı ürün kural tanımlıyken teorik kayıt yazılır.
2. Düzeltme:
   - `IUnitConverter.HasDefinedConversion(from, to)`: `HasStandardConversion` veya bellekte kayıtlı özel kural (iki yön).
     `TryConvert`/`Convert` davranışı değişmez.
   - Üretim: ingredient dönüşümünden önce kural kontrolü (eksikse `InvalidProductionStockEffectException`); `ActualQuantityInYieldUnit`
     içinde kural kontrolü (eksikse `ProductionBatchUnitMismatchException`). Mevcut `UnknownUnitException`/`IncompatibleUnitDimensionException` yakalaması korunur.
   - Sipariş: `RecordTheoreticalConsumptionAsync` kural eksik veya stok kalemi yok ise satırı atlar ve
     `ILogger.LogWarning` (ürün, malzeme, birim kimlikleri) yazar; kural varsa `Convert` ile kaydeder (`TryConvert` kaldırılır,
     çünkü kural kontrolünden sonra başarısız dönüşüm durumu oluşmaz).
   - Maliyet: `Convert` öncesi kural kontrolü; eksikse `StockUnitRuleMissingException` (Türkçe `UserMessage`: malzeme birimi,
     takip birimi ve kuralı önce tanımlama).
3. Hata eşlemesi: `ApiErrorCatalog.RecipeCostSnapshots` içine `StockUnitRuleMissingException => (422, "UNIT_RULE_MISSING", ...)`.
   Üretim yanıtları mevcut eşlemeyle kalır.
4. Yeşil: `tests/BuildingBlocks/Measurements`, `tests/Modules/Production/StockEffects`, `tests/Modules/Recipes/CostSnapshots`,
   `tests/Host/Errors` ve `tests/Host/Experience/Orders` (`OrderManagementTableDraftHttpTests`, `QrOrderExpiryHostedServiceTests`
   sınıfları) exit 0; `tests/Host/Experience/Production` ve `tests/Host/Experience/Recipes` de koşulur (kural değişikliğinin yan etkisi);
   `tests/Architecture/ApiConventions` ve `tests/Architecture/ModuleBoundaries` exit 0. Host kompozisyonu: migrate komutu exit 0.
5. Mutasyon (cp yedeği, geri alma, cmp; en az 3, her biri kırmızı testi kırmızı bırakmalı):
   - M1: üretim ingredient kural kontrolü kaldırılır (sessiz 1:1 geri gelir).
   - M2: sipariş teorik tüketiminde kural kontrolü kaldırılır (kötü satır kayda girer).
   - M3: maliyet anlık görüntüsünde kural kontrolü kaldırılır.
   - M4: `HasDefinedConversion` bellek kuralını tek yönden okur.
6. Kanıt: `evidence/V1-RMD-1255/` altında kırmızı, yeşil, mutasyon, diff, allowlist, plan-audit ve consistency-audit çıktıları;
   `RESULT.md` ve `REVIEWS.md`.

## Out of scope

- Kötü satırların otomatik düzeltilmesi, silinmesi veya 1:1 dönüştürülmesi. Kötü satırların düzeltmesi yönetici işidir (V1-RMD-1254 ekranı).
- Stok hareketi, fire, sayım, satın alma ve envanter ayarlama birim kontrolleri (`CanConvert` 1:1 kabulü): ayrı görev gerekir.
- Sipariş stok düşümünün (`product_stock_mappings`) birim kontrolü: reçete birimini kullanmaz; değişmez.
- Sipariş teorik tüketiminde NULL varsayılan lokasyon ve sayım lokasyonu kuralı: V1-RMD-1250 ve ayrı karar.
- Varsayılan stok lokasyonu kuralı: ayrı görev (uygulanmaz).
- Yeni rapor ekranı veya yeni endpoint: kötü satırlar V1-RMD-1254 `GET /unit-gaps` raporunda izlenir.
- Migration, şema, yeni dönüşüm kuralı verisi.
- `HostComposition.cs` ve `DualScreenApplication.cs` değişiklikleri.

## Dependencies

- V1-RMD-1254
- V1-RMD-319
- V1-RMD-660

## Blocker

- Kapsam boşluğu: `src/Modules/Production/StockEffects/Exceptions.cs` Owned surface'de yok. Üretim birim kontrolü
  (`ActualQuantityInYieldUnit`) kural yoksa `ProductionBatchUnitMismatchException`'ı iç istisnasız fırlatmalı; bu
  istisnanın kurucusundaki `innerException` parametresi zorunludur. Parametrenin isteğe bağlı yapılması bu dosyayı gerektirir.
  Karar: dosya (yalnız bu kurucu) sınırlı ek olarak eklensin mi, yoksa yeni plan commit'i mi?
- Karar gerekli (davranış değişikliği): `ACountDimensionCrossUnitIngredientConvertsThroughTheSharedUnitConverterWithNoCustomDbRow`
  testi `adet` ile `piece` arasında kural olmadan 1:1 dönüşüm bekliyordu. 1253 kararı (eşanlamlı birimler otomatik
  eşdeğer değildir) gereği bu test artık kural ister; uygulamada test kural olmadan reddi, kural varken dönüşümü ayrı ayrı doğrular.
- Karar verildi (CTO, 2026-12-03): `Exceptions.cs` yüzey olarak onaylandı; `adet` ve `piece` eşanlamlıdır. Kapsam
  V1-RMD-1256 ile değiştirildi. Bu görev kapatılmaz ve yeniden InProgress yapılmaz; kod ve kırmızı kanıt
  `git stash` ("V1-RMD-1255 backend, tests and red evidence (blocked: Exceptions.cs surface gap)") içinde kalır ve
  V1-RMD-1256 tarafından kullanılır. Bu görev ancak V1-RMD-1256 `Done` olduğunda kapanır.
  Kod ve kırmızı kanıt `git stash` ("V1-RMD-1255 backend, tests and red evidence (blocked: Exceptions.cs surface gap)") içinde.

## Acceptance evidence

1. Kırmızı: yeni testler düzeltme öncesi başarısız (`evidence/V1-RMD-1255/red-*.log`); bu kayıt, düzeltme commit'inden önce alınır.
2. Yeşil: listelenen .NET test projeleri ve arch testleri exit code 0 (`evidence/V1-RMD-1255/green-*.log`).
3. M1-M4 kırmızı; cp yedeği ve cmp ile geri alındı (`evidence/V1-RMD-1255/mutation-*.log`).
4. Allowlist diff, `plan_audit_tool.py validate` ve `consistency_audit.py` temiz; `evidence/V1-RMD-1255/REVIEWS.md` içinde
   iki bağımsız salt okunur qa incelemesi (`qa-backend`, `qa-test-kalitesi`) PASS. Bulgu FAIL ise düzeltme ve yeni inceleme zorunludur.
5. Elle senaryo (çalıştırılmazsa kanıtta açıkça "çalıştırılmadı" yazılır): kural eksik `adet` malzemeli ürün sipariş edilir:
   sipariş tamamlanır; yönetici V1-RMD-1254 raporunda aynı satırı görür. Aynı reçete için maliyet anlık görüntüsü istenir:
   Türkçe "birim dönüşüm kuralı" uyarısı görünür. Üretim partisi başlatılırsa parti reddedilir ve stok değişmez.

## Handoff

- None
