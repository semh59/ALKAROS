# V1-RMD-1252 - Birim kuralı olmayan reçete birimi çalışma zamanında sessizce 1:1 dönüştürülmez (V1-RMD-1248 yerine)

- Task ID: V1-RMD-1252
- Status: Blocked
- Assignee: Unassigned
- Work type: implementation
- Surface state: Existing

## Goal

V1-RMD-1251 kayıt yollarını kapatır; eski kötü satırlar ve kural tanımlanmadan önce kaydedilen veriler ise çalışma
zamanında hâlâ `UnitConverter` 1:1 yolundan geçebilir. Bu görev üç çalışma zamanı yolunu düzeltir. Satış hiçbir
durumda durdurulmaz; yalnız üretim ve maliyet (satış değildir) kural yoksa reddedilir:

- Üretim partisi tüketimi (`ProductionStockEffectService`): kural yoksa parti reddedilir (üretim satış değildir). Bugün
  `Convert` aynı `Count` boyutunda 1:1 döner; sessiz yanlış stok düşümü olur.
- Sipariş teorik tüketimi (`OrderStockConsumptionService.RecordTheoreticalConsumptionAsync`): kural yoksa o malzeme
  satırı teorik kayda yazılmaz, uyarı günlüğe düşer ve sipariş tamamlanır. Bugün `TryConvert` 1:1 kabul eder.
  Satış, stok düşümü ve ödeme akışı etkilenmez; kötü satır V1-RMD-1251 raporunda görünür.
- Reçete maliyet anlık görüntüsü (`RecipeCostSnapshotService`): kural yoksa anlık görüntü yazılmaz; Türkçe 422
  `UNIT_RULE_MISSING` döner. Bugün `Convert` 1:1 kabul eder ve yanlış maliyeti kalıcı yazar.

Kod kanıtı (bu görev açılmadan okundu):

- `src/Modules/Production/StockEffects/ProductionStockEffectService.cs` satır 196-212 (`Convert`, yalnız
  `UnknownUnitException` ve `IncompatibleUnitDimensionException` yakalanır) ve 605-615 (`ActualQuantityInYieldUnit`).
- `src/Host/Experience/Orders/OrderStockConsumption/OrderStockConsumptionService.cs` satır 309-358
  (`RecordTheoreticalConsumptionAsync`, `TryConvert` kullanır; bu serviste `ILogger` yoktur).
- `src/Modules/Recipes/CostSnapshots/IRecipeCostSnapshotService.cs` satır 81 (`Convert`).
- `src/Host/Composition/Errors/ApiErrorCatalog.cs` `RecipeCostSnapshots` alanı (satır 392-), `ProductionManagement` alanı
  (satır 278-).

## Owned surface

- `plan/v1/remediation/V1-RMD-1252-recipe-unit-rule-runtime-no-silent-conversion.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1252/**`
- `tests/Host/Experience/Orders/TheoreticalConsumption/OrderTheoreticalConsumptionUnitRuleTests.cs` (yeni; satış tamamlanır ve kötü satır teorik kayda girmez)
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/BuildingBlocks/Measurements/IUnitConverter.cs (V1-RMD-319, V1-RMD-660, V1-RMD-1251 sahipliğinde; yalnız `HasDefinedConversion`)
  - src/BuildingBlocks/Measurements/UnitConverter.cs (V1-RMD-319, V1-RMD-660, V1-RMD-1251 sahipliğinde; yalnız `HasDefinedConversion` uygulaması)
  - tests/BuildingBlocks/Measurements/DimensionSafeUnitTests.cs (V1-RMD-319, V1-RMD-660, V1-RMD-1251 sahipliğinde; yalnız `HasDefinedConversion` testleri)
  - src/Modules/Production/StockEffects/ProductionStockEffectService.cs (V1-RMD-344, V1-RMD-419, V1-RMD-777, V11-RMD-002 sahipliğinde; yalnız iki dönüşüm noktasında kural kontrolü)
  - src/Host/Experience/Orders/OrderStockConsumption/OrderStockConsumptionService.cs (V1-RMD-144, V1-RMD-152, V1-RMD-357, V1-RMD-486, V1-RMD-1244 sahipliğinde; yalnız `RecordTheoreticalConsumptionAsync` kural kontrolü ve `ILogger` kurucu parametresi)
  - src/Modules/Recipes/CostSnapshots/IRecipeCostSnapshotService.cs (V1-RMD-333, V11-RCP-002 sahipliğinde; yalnız dönüşüm noktasında kural kontrolü)
  - src/Modules/Recipes/CostSnapshots/Exceptions.cs (V1-RMD-333 sahipliğinde; yalnız `StockUnitRuleMissingException`)
  - src/Host/Experience/Recipes/RecipeCostSnapshotEndpoints.cs (V1-RMD-247, V1-RMD-333 sahipliğinde; yalnız yeni istisnanın yanıt eşlemesi)
  - src/Host/Composition/Errors/ApiErrorCatalog.cs (V1-RMD-431 sahipliğinde; yalnız `RecipeCostSnapshots` alanına `StockUnitRuleMissingException` kolu)
  - tests/Host/Errors/ApiErrorCatalogTests.cs (V1-RMD-431 sahipliğinde; yalnız yeni kolun testi)
  - tests/Modules/Production/StockEffects/ProductionStockEffectsDatabaseTests.cs (V1-RMD-344, V1-RMD-419, V11-RMD-002 sahipliğinde; yalnız kural eksik parti testi)
  - tests/Modules/Recipes/CostSnapshots/RecipeCostSnapshotDatabaseTests.cs (V1-RMD-333, V1-RMD-423 sahipliğinde; yalnız kural eksik anlık görüntü testi)

Tüketici taraması: `IUnitConverter.HasDefinedConversion` yeni üye; tek uygulama `UnitConverter`. `OrderStockConsumptionService`
kurucusu DI ile kurulur (test kodunda doğrudan `new` çağrısı yok; önceden doğrulandı). `ILogger` DI'da mevcut
standart kayıttır. Migration, csproj, lock dosyası ve paket değişmez.

## In scope

1. Kırmızı testler (düzeltme öncesi başarısız, `evidence/V1-RMD-1252/red.log`):
   - `HasDefinedConversion`: kayıtlı `koli->adet` kuralı varken doğru; kural yokken `adet->koli` yanlış; `kg->g` doğru.
   - Üretim: `adet` malzemeli reçete, `kg` stok kalemi, kural yok → parti reddedilir (`InvalidProductionStockEffectException`),
     hiçbir `production_consumptions` ya da stok hareketi yazılmaz.
   - Üretim: aynı durumda kural tanımlıyken parti başarılı.
   - Maliyet: kural yoksa `RecipeCostSnapshotService` `StockUnitRuleMissingException` fırlatır, anlık görüntü satırı yazılmaz;
     API 422 `UNIT_RULE_MISSING` döner (`ApiErrorCatalogTests` ve HTTP eşlemesi).
   - Sipariş: kural eksik malzemeli ürün siparişi tamamlanır (sipariş durumu başarılı, stok düşümü ürün eşlemesi üzerinden
     yapılır), teorik kayıt yazılmaz, uyarı günlüğü yazılır.
2. Düzeltme:
   - `IUnitConverter.HasDefinedConversion(from, to)`: aynı kod, standart fiziksel eşleşme (`HasStandardConversion`) veya
     bellekte kayıtlı özel kural (iki yön). `TryConvert`/`Convert` değişmez.
   - Üretim: ingredient dönüşümünden önce ve `ActualQuantityInYieldUnit` içinde kural kontrolü; eksikse mevcut
     `InvalidProductionStockEffectException` ya da `ProductionBatchUnitMismatchException` fırlatılır.
   - Sipariş: `RecordTheoreticalConsumptionAsync` kural eksik satırını atlar, `ILogger.LogWarning` ile ürün ve malzeme
     kimliğini kaydeder; `TryConvert` yolu yalnız kuralı olan satırlarda çalışır.
   - Maliyet: `Convert` öncesi kural kontrolü; eksikse `StockUnitRuleMissingException` (Türkçe `UserMessage`).
3. Hata eşlemesi: `ApiErrorCatalog.RecipeCostSnapshots` içine `StockUnitRuleMissingException => (422, "UNIT_RULE_MISSING", ...)`.
   Üretim yanıtları mevcut eşlemeyle kalır.
4. Yeşil: `tests/BuildingBlocks/Measurements`, `tests/Modules/Production/StockEffects`, `tests/Modules/Recipes/CostSnapshots`,
   `tests/Host/Errors`, `tests/Host/Experience/Orders` (Confirmation ve yeni TheoreticalConsumption klasörü) exit 0;
   `tests/Host/Experience/Production` ve `tests/Host/Experience/Recipes` de koşulur (kural değişikliğinin yan etkisi);
   `tests/Architecture/ApiConventions` ve `tests/Architecture/ModuleBoundaries` exit 0.
5. Mutasyon (cp yedeği, geri alma, cmp; en az 3, her biri kırmızı testi kırmızı bırakmalı):
   - M1: üretim kural kontrolü kaldırılır (sessiz 1:1 geri gelir).
   - M2: sipariş teorik tüketiminde kural kontrolü kaldırılır (kötü satır kayda girer).
   - M3: `HasDefinedConversion` standart eşleşmeyi ya da bellek kuralını yanlış yönle okur.
6. Kanıt: `evidence/V1-RMD-1252/` altında kırmızı, yeşil, mutasyon, diff, allowlist, plan-audit ve consistency-audit çıktıları.

## Out of scope

- Mevcut kötü satırların düzeltilmesi, silinmesi veya 1:1 dönüştürülmesi (raporlama V1-RMD-1251'de).
- Stok hareketi, fire, sayım, satın alma ve envanter ayarlama birim kontrolleri (`CanConvert` 1:1 kabulü): ayrı görev.
- Üretim partisi tüketimi için `SourceLocationId` ve teorik tüketim konum kuralı (V1-RMD-1250 kapsamı dışı).
- Sipariş tüketiminin NULL varsayılan lokasyonda durdurması (mevcut davranış, ayrı karar).
- Migration, şema, yeni dönüşüm kuralı verisi.

## Dependencies

- V1-RMD-1251

## Blocker

- Plan kusuru: kapsam V1-RMD-1255 ile değiştirildi (kayıtlı kötü satırların çalışma zamanı davranışı: satış durdurulmaz,
  kötü satır sessizce dönüştürülmez, yöneticiye raporlanır; `HasDefinedConversion` tek kontrol noktası). Bu görev
  kapatılmaz; kanıt `evidence/V1-RMD-1255/` altında izlenir. Bu görev ancak V1-RMD-1255 `Done` olduğunda kapanır.

## Acceptance evidence

1. Kırmızı: yeni testler düzeltme öncesi başarısız (`evidence/V1-RMD-1252/red.log`).
2. Yeşil: listelenen .NET test projeleri exit code 0 (`evidence/V1-RMD-1252/green-*.log`).
3. M1-M3 kırmızı; cp yedeği ve cmp ile geri alındı (`evidence/V1-RMD-1252/mutation-*.log`).
4. Allowlist diff, `plan_audit_tool.py validate` ve `consistency_audit.py` temiz; `evidence/V1-RMD-1252/REVIEWS.md` içinde
   iki bağımsız salt okunur qa incelemesi (`qa-backend`, `qa-test-kalitesi`).
5. Elle senaryo: kural tanımlanmamış `adet` malzemeli bir ürün sipariş edilir: sipariş tamamlanır, stok ürün
   eşlemesinden düşer. Aynı reçete için maliyet anlık görüntüsü istenir: ekran Türkçe "birim dönüşüm kuralı" uyarısı
   gösterir. Üretim partisi başlatılırsa parti reddedilir ve stok değişmez.

## Handoff

- None
