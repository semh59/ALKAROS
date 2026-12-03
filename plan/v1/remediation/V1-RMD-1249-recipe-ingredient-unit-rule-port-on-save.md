# V1-RMD-1249 - Birim dönüşüm kuralı olmayan reçete malzemesi kayıtta engellenir (V1-RMD-1247 yerine)

- Task ID: V1-RMD-1249
- Status: Blocked
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

Ürün kararı (PO, 2026-12-03, F0191 "Kayıtta engelle"): reçete malzemesinin birimi, stok kaleminin takip birimine
tanımlı bir dönüşüm kuralıyla (aynı birim, aynı fiziksel boyutta birim veya `recipe.unit_conversions` kuralı) bağlı
değilse reçete sürümü kaydedilemez. Ekran Türkçe olarak önce dönüşüm kuralının tanımlanması gerektiğini söyler. Satış
bu kuralla durdurulmaz; satıştaki sessiz 1:1 davranışı V1-RMD-1248 kapsamındadır. Bu görev yalnız kayıt yollarını ve
daha önce kaydedilmiş kötü satırların raporunu kapsar. Kötü satırlar otomatik dönüştürülmez.

Kod kanıtı (bu görev açılmadan okundu):

- `src/BuildingBlocks/Measurements/UnitConverter.cs` `TryConvert` ve `Convert`: aynı `Count` boyutundaki iki birim
  (`adet`, `koli`, `paket`, `porsiyon`, `box`, `pack`, `piece`, `portion`) çarpan 1.0 ile 1:1 döner.
- `src/Modules/Recipes/Versioning/RecipeLifecycleService.cs` `AddIngredientToDraftAsync`: birim yalnız `GetDimension` ile
  bilinen birim mi diye bakar; stok kalemi takip birimiyle karşılaştırılmaz.
- Kayıt yolları: `AddIngredientToDraftAsync` (POST `/api/v1/management/recipes/versions/{versionId}/ingredients`),
  `CreateNextVersionDraftAsync` (kötü satırları yeni taslağa kopyalar), `ActivateVersionAsync`,
  `LockVersionForOperationalUseAsync`.
- İçe aktarma (import) yolu yok. `deploy/docker/seed-demo.sql` yalnız stok kalemi ve ürün eşlemesi ekler, reçete malzemesi
  eklemez. Testler reçeteyi SQL ile doğrudan yazar; bu test verisi kapsam dışıdır.
- Stok kalemi takip birimi değişmez: `StockMasterService` güncelleme yolları mevcut `TrackingUnitCode` değerini geçirir.
- Kuralın kaynağı DB'deki aktif `recipe.unit_conversions` satırları ve standart fiziksel birimlerdir. Kayıt kontrolü
  bellekteki `IUnitConverter` durumuna bağlanmaz; `UnitConversionLoaderHostedService` yeniden deneme penceresinde bellek boş
  olabilir.
- Stok kalemi birimi (`inventory.stock_items`) modül içi SQL ile okunmaz: `RecipeVersioningTestDb` yalnız 057 ve 058
  migration'larını uygular, `inventory` şeması yoktur; modül içi okuma mevcut Versioning testlerini kırar. Bu nedenle
  stok birimi `IStockTrackingUnitReader` portu üzerinden alınır; Host adaptörü `RecipeCatalogMappingEndpoints.cs` içinde
  tanımlanır (Host'ta `inventory` şeması vardır). Yeni dosya eklenmez: `src/Modules/Recipes/**` ve
  `src/Host/Experience/Recipes/**` wildcard sahipliğinde; yeni dosya çakışma hatası üretir.

## Owned surface

- `plan/v1/remediation/V1-RMD-1249-recipe-ingredient-unit-rule-required-on-save.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1249/**`
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/BuildingBlocks/Measurements/IUnitConverter.cs (V1-RMD-319, V1-RMD-660 sahipliğinde; yalnız `HasStandardConversion` imzası)
  - src/BuildingBlocks/Measurements/UnitConverter.cs (V1-RMD-319, V1-RMD-660 sahipliğinde; yalnız `HasStandardConversion` uygulaması)
  - tests/BuildingBlocks/Measurements/DimensionSafeUnitTests.cs (V1-RMD-319, V1-RMD-660 sahipliğinde; yalnız `HasStandardConversion` testleri)
  - src/Modules/Recipes/Versioning/RecipeLifecycleService.cs (V11-RCP-001 sahipliğinde; yalnız kayıt kontrolleri, `FindIngredientUnitGapsAsync` ve yeni kurucu parametresi)
  - src/Modules/Recipes/Versioning/IRecipeLifecycleService.cs (V11-RCP-001 sahipliğinde; yalnız `FindIngredientUnitGapsAsync` imzası, `IngredientUnitGap` ve `StockTrackingUnit` kayıtları, `IStockTrackingUnitReader` portu)
  - src/Modules/Recipes/Versioning/Exceptions.cs (V11-RCP-001 sahipliğinde; yalnız `IngredientUnitRuleMissingException`)
  - src/Host/Experience/Recipes/RecipeManagementEndpoints.cs (V1-RMD-275, V1-RMD-319 sahipliğinde; yalnız `GET /unit-gaps`)
  - src/Host/Experience/Recipes/RecipeCatalogMappingEndpoints.cs (V1-RMD-275, V1-RMD-319, V11-RCP-003 sahipliğinde; yalnız `IngredientUnitRuleMissingException` hata eşlemesi, `PostgresStockTrackingUnitReader` Host adaptörü ve DI kaydı)
  - tests/Modules/Recipes/Versioning/RecipeVersionDatabaseTests.cs (V11-RCP-001 sahipliğinde; yalnız kurucu güncellemesi, bellek içi `IStockTrackingUnitReader` test çifti ve yeni kural DB testleri)
  - tests/Host/Experience/Recipes/RecipeManagementHttpTests.cs (V1-RMD-275, V1-RMD-319 sahipliğinde; yalnız 422 `UNIT_RULE_MISSING` ve `unit-gaps` testleri)
  - src/Clients/PosTerminal/src/features/management-recipes/api.ts (V1-RMD-500 sahipliğinde; yalnız `unit-gaps` çağrısı)
  - src/Clients/PosTerminal/src/features/management-recipes/models.ts (V1-RMD-500 sahipliğinde; yalnız `IngredientUnitGap` tipi)
  - src/Clients/PosTerminal/src/features/management-recipes/RecipesSection.tsx (V1-RMD-500, V1-RMD-567 sahipliğinde; yalnız kural hatası metni ve kötü satır listesi)
  - src/Clients/PosTerminal/src/features/management-recipes/RecipesSection.test.tsx (V1-RMD-500 sahipliğinde; yalnız yeni UI testleri)
  - src/Clients/PosTerminal/src/features/management-recipes/api.test.ts (V1-RMD-500 sahipliğinde; yalnız `unit-gaps` testi)
  - src/Clients/PosTerminal/src/strings.ts (paylaşılan Türkçe sözlük; yalnız yeni metinler)

Tüketici taraması: `RecipeLifecycleService` kurucusunu yalnız `tests/Modules/Recipes/Versioning/RecipeVersionDatabaseTests.cs`
ve Host DI kaydı (`RecipeCatalogMappingEndpoints.cs`) çağırır. `IUnitConverter` yalnız `UnitConverter` tarafından uygulanır.
Migration, csproj, lock dosyası ve paket değişmez. Yeni dosya eklenmez: `src/Modules/Recipes/**` ve
`tests/Modules/Recipes/**` üst düzey wildcard sahipliğine tabidir; yeni dosya bu sahipliğle çakışır.

## In scope

1. Kırmızı testler (düzeltme öncesi başarısız, `evidence/V1-RMD-1249/red.log`):
   - `HasStandardConversion`: `kg`-`g` doğru; `adet`-`adet` doğru; `adet`-`koli` yanlış; `kg`-`adet` yanlış; bilinmeyen birim yanlış.
   - Kayıt: `g` malzemesi `kg` stoğa eklenir → başarılı. `adet` malzemesi `kg` stoğa, kural yokken → 422
     `UNIT_RULE_MISSING`. Aynı kayıt aktif `koli->adet` kuralı tanımlıyken → başarılı.
   - Yeni taslak: kötü satırlı sürümden `CreateNextVersionDraftAsync` reddedilir. Etkinleştirme ve kilit: kötü satırlı
     sürüm reddedilir.
   - Rapor: `GET /unit-gaps` kötü satırı listeler; kural tanımlandığında liste boşalır.
2. Kontrol mantığı (`RecipeLifecycleService`): kurucuya `IStockTrackingUnitReader` ve `IUnitConversionRepository` eklenir. Kural kabulü:
   `HasStandardConversion(unit, trackingUnit)` ya da aktif `recipe.unit_conversions` satırı (iki yön). Kötü birim
   `IngredientUnitRuleMissingException` fırlatır; Türkçe `UserMessage` stok kalemi adını, birimi ve takip birimini içerir
   ve kuralı önce tanımlamayı söyler. Kontrol noktaları: `AddIngredientToDraftAsync` (yeni satır), `CreateNextVersionDraftAsync`
   (kopyalanan tüm satırlar), `ActivateVersionAsync` ve `LockVersionForOperationalUseAsync` (sürümün tüm satırları).
3. Okuma: `IStockTrackingUnitReader.GetAsync(stockItemIds)` stok kalemlerinin ad ve takip birimini döndürür; Host adaptörü
   `inventory.stock_items` üzerinde tek `ANY(@ids)` sorgusu yapar. Tüm malzeme satırları `IRecipeRepository.GetAllAsync` ve
   `IRecipeVersionRepository.GetAllVersionsAsync` ile okunur (ek SQL yok). Kötü satır filtresi aynı kural fonksiyonuyla yapılır
   (tek kaynak). Stok kalemi bulunamazsa birim kuralı değerlendirilemez; kalemin varlığı ayrı bir kuraldır ve bu görevde
   değişmez (mevcut davranış).
4. `HasStandardConversion` (Measurements): aynı kod doğru; ikisi de bilinen ve aynı boyutta ve boyut `Count` değilse doğru;
   diğer durumlar yanlış. `TryConvert`/`Convert` davranışı değişmez.
5. HTTP: `RecipeManagementEndpoints` `GET /unit-gaps` (manager yetkisi, mevcut grup). `IngredientUnitRuleMissingException`
   eşlemesi `RecipeCatalogMappingEndpoints.Map` içinde `(422, "UNIT_RULE_MISSING", <Türkçe>)`.
6. İstemci: `RecipesSection.tsx` malzeme eklemede `UNIT_RULE_MISSING` kodunu Türkçe metinle gösterir (ham hata basılmaz);
   yönetim ekranında kötü satır listesi (reçete, malzeme, birim, takip birimi; "dönüşüm kuralı tanımlayın") gösterilir.
   Metinler `strings.ts` içinde.
7. Yeşil: `tests/BuildingBlocks/Measurements`, `tests/Modules/Recipes/Versioning`, `tests/Host/Experience/Recipes` ve
   `tests/Modules/Production/StockEffects` projeleri exit 0. Client: `src/features/management-recipes` vitest,
   `oxlint --max-warnings=0`, `tsc --noEmit`, `node tools/client-build-gate/clientBuildGate.js --base <görev başlangıç commit'i>` exit 0.
8. Mutasyon (cp yedeği, geri alma, cmp; en az 3, her biri kırmızı testi kırmızı bırakmalı):
   - M1: `AddIngredientToDraftAsync` kural kontrolü atlanır.
   - M2: `HasStandardConversion` `Count` boyutunu da 1:1 kabul eder.
   - M3: aktif kural tablosu kontrolü kaldırılır (kural tanımlıyken başarısız kalmalı).
9. Kanıt: `evidence/V1-RMD-1249/` altında kırmızı, yeşil, mutasyon, diff, allowlist, client build gate, plan-audit ve
   consistency-audit çıktıları.

## Out of scope

- Mevcut kötü satırların otomatik düzeltilmesi, silinmesi ya da 1:1 dönüştürülmesi. Kötü satırlar yalnız raporlanır.
- Üretim (`ProductionStockEffectService`), sipariş teorik tüketimi (`OrderStockConsumptionService`) ve maliyet anlık
  görüntüsü (`RecipeCostSnapshotService`) çalışma zamanı davranışı: V1-RMD-1248.
- Üretim partisi portion birimi ile reçete verim birimi karşılaştırması: bu stok takip birimi dönüşümü değildir; mevcut
  `ProductionBatchUnitMismatchException` davranışı korunur.
- Stok hareketi, fire, sayım, satın alma ve envanter ayarlama birim kontrolleri (`CanConvert` 1:1 kabulü): ürün kararı
  yalnız reçete ve üretim tanımlarını kapsar. Ayrı görev gerekir.
- `adet`-`piece`, `porsiyon`-`portion`, `paket`-`pack`, `koli`-`box` gibi eşanlamlı birimler otomatik eşdeğer kabul
  edilmez; operatör `recipe.unit_conversions` ile 1 faktörlü kural tanımlar.
- Migration, şema, yeni dönüşüm kuralı verisi girişi.

## Dependencies

- V11-RCP-001
- V1-RMD-275
- V1-RMD-319
- V1-RMD-660

## Blocker

- Plan kusuru: kapsam V1-RMD-1251 ile değiştirildi (`api_convention_allowlist.json`, `strings.ts` ve yönetim ekranı
  kapsama alındı). Bu görev kapatılmaz; kanıt `evidence/V1-RMD-1251/` altında izlenir.
- Önceki blocker (tarihçe): kapsam eksiği: `tests/Architecture/ApiConventions/api_convention_allowlist.json` bu görevin Owned surface listesinde yok.
  Yeni `GET /api/v1/management/recipes/unit-gaps` uç noktası aynı grubun diğer GET uçları gibi yetki hatasında yalnız
  `code` ve `message` döner; mimari test `EveryRefusalCarriesTheErrorEnvelope` bu uç için allowlist girdisi ister
  (diğer recipes GET uçları V1-RMD-431 gerekçesiyle listelidir). Kanıt: `evidence/V1-RMD-1249/green-arch-apiconventions.log`.
- Yazılmamış kısım: yönetim ekranı (`management-recipes`) Türkçe kural hatası ve kötü satır listesi. Bu UI dosyaları ve
  `strings.ts` sınırlı ek olarak listelidir; arka uç yeşildir.
- Görev ancak Semih `tests/Architecture/ApiConventions/api_convention_allowlist.json` dosyasının bu görevin sınırlı ekine
  eklenmesine karar verirse açılır (ayrı plan commit'i). Bu girdi olmadan uç noktası kabul edilemez.

## Acceptance evidence

1. Kırmızı: kural testleri ve HTTP/DB kayıt testleri düzeltme öncesi başarısız (`evidence/V1-RMD-1249/red.log`).
2. Yeşil: .NET test projeleri ve client kapıları exit code 0 (`evidence/V1-RMD-1249/green-*.log`).
3. M1-M3 kırmızı; cp yedeği ve cmp ile geri alındı (`evidence/V1-RMD-1249/mutation-*.log`).
4. Allowlist diff, `plan_audit_tool.py validate` ve `consistency_audit.py` temiz; `evidence/V1-RMD-1249/REVIEWS.md` içinde
   iki bağımsız salt okunur qa incelemesi (`qa-veritabani`, `qa-backend`).
5. Elle senaryo: yönetici "Reçeteler" ekranında bir reçeteye, takip birimi `kg` olan Un kalemi için birim `adet` ile malzeme
   ekler. Türkçe hata (birim dönüşüm kuralı tanımlanmadan kaydedilemez) görünür. Birim dönüşümleri bölümünde `adet -> kg`
   kuralı tanımlanınca aynı malzeme kaydedilir. Satış bu adımda etkilenmez; sipariş tüketimi V1-RMD-1248 öncesinde mevcut
   1:1 davranışıyla çalışır ve bu not kanıta yazılır.

## Handoff

- V1-RMD-1248
