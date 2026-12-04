# V1-RMD-1256 - Kayıtlı kötü reçete satırları çalışma zamanında sessizce dönüştürülmez; adet ve piece eşanlamlıdır (V1-RMD-1255 yerine)

- Task ID: V1-RMD-1256
- Status: Blocked
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

V1-RMD-1255 kapsamı (kayıtlı kötü reçete satırları: satış durmaz, satır sessizce dönüştürülmez, yöneticiye raporlanır)
CTO kararlarıyla (2026-12-03) bu göreve taşındı. İki karar:

1. `src/Modules/Production/StockEffects/Exceptions.cs` yüzey olarak onaylandı. Yalnız `ProductionBatchUnitMismatchException`
   kurucusundaki `innerException` parametresi isteğe bağlı olur; yeni kurucu eklenmez.
2. `adet` ve `piece` aynı birimdir: `StandardUnits` içinde ikisi de `Count` temel birimi, çarpan 1.0. İkisi arasında
   kural olmadan 1:1 dönüşür; çalışma zamanında (`Convert`/`TryConvert`) ve kayıt zamanında (V1-RMD-1254 kuralı,
   `RecipeLifecycleService.HasConversionRule` → `HasStandardConversion`) aynı şekilde. Diğer tüm `Count` çiftleri
   (`koli`, `paket`, `box`, `porsiyon`, ...) açık kural ister. Eşanlamlılık tek yerde, `StandardUnits` içinde tanımlanır.

Çalışma zamanı kuralı (V1-RMD-1255'ten korunur): `IUnitConverter.HasDefinedConversion(from, to)` tek kontrol noktasıdır.
Kural eksik kötü satır üretim partisini reddeder (hiçbir stok hareketi yazılmaz), maliyet anlık görüntüsünü reddeder
(Türkçe 422 `UNIT_RULE_MISSING`) ve sipariş teorik tüketiminde yazılmaz (`ILogger.LogWarning`, sipariş tamamlanır).

Kod kanıtı (bu görev açılmadan okundu):

- Stash `stash@{0}` ("V1-RMD-1255 backend, tests and red evidence (blocked: Exceptions.cs surface gap)"): üretim
  `ProductionStockEffectService.cs` iki dönüşüm noktasında `HasDefinedConversion` kullanır; testler
  `DimensionSafeUnitTests.cs`, `ProductionStockEffectsDatabaseTests.cs`, `OrderManagementTableDraftHttpTests.cs`,
  `RecipeCostSnapshotDatabaseTests.cs`, `ApiErrorCatalogTests.cs`; kırmızı kanıt `evidence/V1-RMD-1255/red-*.log`
  (stash'in üçüncü parent'ında, untracked). Stash testlerinde iki hata düzeltilir: `ACountDimension...` testi kural
  olmadan 1:1 beklediği için orijinal assertion geri konur; kural reddi testleri `adet`→`piece` yerine `adet`→`koli`
  kullanır.
- `src/BuildingBlocks/Measurements/UnitConverter.cs`: `HasStandardConversion` iki `Count` birimini (adet, koli) reddeder;
  `Convert` ise 1:1 döner. `RegisterConversion` aynı kodu (`from == to`) faktör 1 ile kabul eder.
- `src/BuildingBlocks/Measurements/StandardUnits.cs`: `Piece` ve `Adet` ikisi de `isBaseUnit: true`, `Count`, çarpan 1.0.
- `src/Modules/Recipes/Versioning/RecipeLifecycleService.cs` satır 58: `HasConversionRule` önce `HasStandardConversion`
  çağırır; eşanlamlı birim burada otomatik kabul edilir.
- `src/Host/Experience/Recipes/UnitConversionLoaderHostedService.cs`: kural tek tek yüklenir; kötü tek satır
  loglanır ve diğerleri yüklenmeye devam eder (eşanlamlı kural için yeni yol gerekmez).

Tüketici taraması (bu görev açılmadan yapıldı):

- `HasStandardConversion`: `IUnitConverter.cs`, `UnitConverter.cs`, `RecipeLifecycleService.cs:58`, `DimensionSafeUnitTests.cs:225`.
  Yeni `HasDefinedConversion` yalnız üretim, sipariş ve maliyet tarafından çağrılır.
- `new UnitConverter(`: üretim ve test kurucuları; `UnitConverter` kurucusu parametresiz kalır.
- `OrderStockConsumptionService` kurucusu: `NfcOrderingEndpoints.cs`, `OrderManagementEndpoints.cs` DI (`TryAddSingleton`,
  ILogger host tarafından çözülür) ve `tests/Host/Experience/Orders/Confirmation/QrOrderExpiryHostedServiceTests.cs:167`
  elle çağrı. Yeni `ILogger<OrderStockConsumptionService>` parametresi bu çağrıya `NullLogger` ile eklenir.
- `ProductionStockEffectService` kurucusu: `ProductionModule.cs` ve `ProductionStockEffectsDatabaseTests.cs:99`; değişmez.
- `RecipeCostSnapshotService` kurucusu: `RecipesModule.cs` ve `RecipeCostSnapshotDatabaseTests.cs:80`; değişmez.
- Adet/piece çiftini kural olmadan reddeden veya 1:1 bekleyen mevcut testler: `DimensionSafeUnitTests.cs:220-223`
  (`adet`-`adet` true, `adet`-`koli` false; `piece` ile çift yok); `ProductionStockEffectsDatabaseTests.cs:584`
  (adet→piece 1:1, korunur ve synonym testi olarak kalır); `OrderManagementTableDraftHttpTests.cs` stash testi
  (adet→piece) `koli` ile yeniden yazılır. Başka `"adet"`/`"piece"` çifti kural bekleyen test bulunmadı
  (`grep` ile doğrulandı).
- DI, migration, `MigrationManifest`, `ModuleRegistry`, `ApiConventions` allowlist, `strings.ts` ve istemci testleri
  bu görevde değişmez: yeni endpoint, yeni DI kaydı, yeni migration ve UI metni yoktur. Türkçe kullanıcı metni
  `StockUnitRuleMissingException.UserMessage` içinde ve `ApiErrorCatalog` üzerinden döner.

## Owned surface

- `plan/v1/remediation/V1-RMD-1256-recipe-unit-rule-runtime-saved-bad-rows-and-piece-synonym.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1256/**`
- `evidence/V1-RMD-1255/**` (1255 kırmızı kanıtı; stash'ten geri yüklenir, değiştirilmez)
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/BuildingBlocks/Measurements/StandardUnits.cs (Measurements yapı bloğu; V1-RMD-319, V1-RMD-660 ile aynı sahiplik; CTO onayı 2026-12-03; yalnız `CanonicalCodes` alanı)
  - src/BuildingBlocks/Measurements/IUnitConverter.cs (V1-RMD-319, V1-RMD-660, V1-RMD-1254 sahipliğinde; yalnız `HasDefinedConversion` imzası ve `HasStandardConversion` açıklaması)
  - src/BuildingBlocks/Measurements/UnitConverter.cs (V1-RMD-319, V1-RMD-660, V1-RMD-1254 sahipliğinde; yalnız `HasDefinedConversion`, eşanlamlı `HasStandardConversion` ve `RegisterConversion` kontrolü)
  - tests/BuildingBlocks/Measurements/DimensionSafeUnitTests.cs (V1-RMD-319, V1-RMD-660, V1-RMD-1254 sahipliğinde; yalnız `HasDefinedConversion`, eşanlamlı çift ve bilinmeyen birim testleri)
  - src/Modules/Production/StockEffects/ProductionStockEffectService.cs (V1-RMD-344, V1-RMD-419, V1-RMD-777, V11-RMD-002 sahipliğinde; yalnız iki dönüşüm noktasında kural kontrolü)
  - src/Modules/Production/StockEffects/Exceptions.cs (CTO onayı 2026-12-03; yalnız `ProductionBatchUnitMismatchException` kurucusundaki `innerException` parametresinin isteğe bağlı yapılması)
  - tests/Modules/Production/StockEffects/ProductionStockEffectsDatabaseTests.cs (V1-RMD-344, V1-RMD-419, V11-RMD-002 sahipliğinde; yalnız kural eksik ve kural tanımlı parti testleri)
  - src/Host/Experience/Orders/OrderStockConsumption/OrderStockConsumptionService.cs (V1-RMD-144, V1-RMD-152, V1-RMD-357, V1-RMD-486, V1-RMD-1244 sahipliğinde; yalnız `RecordTheoreticalConsumptionAsync` kural kontrolü ve `ILogger<OrderStockConsumptionService>` kurucu parametresi)
  - tests/Host/Experience/Orders/Confirmation/QrOrderExpiryHostedServiceTests.cs (V11-RCP-004, V1-RMD-780, V12-QRO-002 sahipliğinde; yalnız `CreateStore` içindeki kurucu çağrısına `NullLogger` argümanı)
  - tests/Host/Experience/Orders/TableDraft/OrderManagementTableDraftHttpTests.cs (V1-RMD-123, V1-RMD-128, V1-RMD-160 sahipliğinde; yalnız kural eksik malzemeli siparişin tamamlandığını ve teorik kayıt yazılmadığını doğrulayan test ve kural tanımlı karşılığı)
  - src/Modules/Recipes/CostSnapshots/IRecipeCostSnapshotService.cs (V1-RMD-333, V11-RCP-002 sahipliğinde; yalnız dönüşüm noktasında kural kontrolü)
  - src/Modules/Recipes/CostSnapshots/Exceptions.cs (V1-RMD-333 sahipliğinde; yalnız `StockUnitRuleMissingException`)
  - src/Host/Composition/Errors/ApiErrorCatalog.cs (V1-RMD-431 sahipliğinde; yalnız `RecipeCostSnapshots` alanına `StockUnitRuleMissingException` kolu)
  - tests/Host/Errors/ApiErrorCatalogTests.cs (V1-RMD-1134, V1-RMD-431 sahipliğinde; yalnız yeni kolun testi)
  - tests/Modules/Recipes/CostSnapshots/RecipeCostSnapshotDatabaseTests.cs (V1-RMD-333, V1-RMD-423 sahipliğinde; yalnız kural eksik anlık görüntü testi)
  - tests/Modules/Recipes/Versioning/RecipeVersionDatabaseTests.cs (V11-RCP-001, V1-RMD-1254 sahipliğinde; yalnız adet→piece kayıt testi ve adet→koli kayıt reddi testi)

Migration, csproj, lock dosyası ve paket değişmez. Yeni dosya eklenmez; yeni test sınıfı yerine mevcut test dosyalarına
yeni test metotları eklenir. Yeni DI kaydı, yeni endpoint, yeni istemci metni ve `ApiConventions` allowlist değişikliği
yoktur. `HostComposition.cs` ve `DualScreenApplication.cs` bu göreve dahil değildir. Kapsam dışı dosya gerekirse
yürütme durur ve yeni plan commit'i açılır.

## In scope

1. Eşanlamlılık (tek yer): `StandardUnits.CanonicalCodes` (`adet` → `piece`, `OrdinalIgnoreCase`). `UnitConverter`
   yalnız bu sözlüğü okur. `HasStandardConversion` iki kodun kanonik karşılığı aynıysa true döner (ikisi de bilinen birim
   olmak koşuluyla). `RegisterConversion` aynı kanonik çifti `from == to` gibi işler: faktör 1 kabul edilir, başka faktör
   `ContradictoryUnitConversionException` fırlatır; böylece kayıtlı bir `adet→piece 12` kuralı eşanlamlılığı geçersiz kılamaz.
2. `IUnitConverter.HasDefinedConversion(from, to)`: iki birim de bilinen birimse ve (`HasStandardConversion` veya bellekte
   iki yönden biriyle kayıtlı özel kural). Bilinmeyen birim (aynı kodlar dahil) false. `Convert`/`TryConvert` davranışı değişmez.
3. Üretim (`ProductionStockEffectService`): ingredient dönüşümünden önce `HasDefinedConversion` (eksikse
   `InvalidProductionStockEffectException`, stok hareketi yok); `ActualQuantityInYieldUnit` içinde kural eksikse
   `ProductionBatchUnitMismatchException` (innerException yok). Stash'teki üretim hunk'ı bu tanımla uygulanır.
4. Sipariş (`OrderStockConsumptionService.RecordTheoreticalConsumptionAsync`): kural eksik veya stok kalemi silinmişse satır
   atlanır, `ILogger.LogWarning` ile ürün, malzeme ve birim kimlikleri yazılır; sipariş tamamlanır; stok düşümü ürün
   eşlemesinden değişmeden yapılır. Kural varsa `Convert` ile yazılır, `TryConvert` kaldırılır.
4a. Sipariş tüketimi için kurucu parametresi: `ILogger<OrderStockConsumptionService>` eklenir; DI değişmez.
5. Maliyet anlık görüntüsü (`IRecipeCostSnapshotService`): `Convert` öncesi `HasDefinedConversion`; eksikse
   `StockUnitRuleMissingException` (Türkçe `UserMessage`: malzeme birimi, takip birimi ve önce birim dönüşüm kuralını
   tanımlama). Anlık görüntü satırı yazılmaz.
6. Hata eşlemesi: `ApiErrorCatalog.RecipeCostSnapshots` içine `StockUnitRuleMissingException => (422, "UNIT_RULE_MISSING", ...)`.
   Üretim yanıtları mevcut eşlemeyle kalır.
7. Kırmızı (düzeltme öncesi, `evidence/V1-RMD-1256/red-*.log`): `HasDefinedConversion` ve eşanlamlı testleri; üretim kural
   yok → reddedilir ve hiçbir tüketim yazılmaz; kural varken başarılı; üretim verim birimi `piece`/`portion` kural yok →
   `ProductionBatchUnitMismatchException`; maliyet kural yok → `StockUnitRuleMissingException` ve satır yok; sipariş
   `koli` malzemesi kural yok → sipariş 200, teorik kayıt yok; `adet`→`piece` kayıt kuralı yok → kabul (synonym).
   Kırmızı kanıt mevcut stash kırmızısının (`evidence/V1-RMD-1255/red-*.log`) ötesinde, yeni testler için de alınır.
8. Yeşil: `tests/BuildingBlocks/Measurements`, `tests/Modules/Production/StockEffects`, `tests/Modules/Recipes/CostSnapshots`,
   `tests/Modules/Recipes/Versioning`, `tests/Host/Errors`, `tests/Host/Experience/Orders` (`OrderManagementTableDraftHttpTests`,
   `QrOrderExpiryHostedServiceTests`), `tests/Host/Experience/Recipes` ve `tests/Host/Experience/Production` exit 0;
   `tests/Architecture/ApiConventions` ve `tests/Architecture/ModuleBoundaries` exit 0; migrate boş geçici veritabanında exit 0.
9. Mutasyon (en az 4; her biri ilgili kırmızı testi kırmızı bırakır; `cp` yedeği, geri alma ve `cmp`):
   - M1: üretim ingredient kural kontrolü kaldırılır.
   - M2: sipariş teorik tüketiminde kural kontrolü kaldırılır (kötü satır kayda girer).
   - M3: maliyet anlık görüntüsünde kural kontrolü kaldırılır.
   - M4: `CanonicalCodes` içinde `adet` → `piece` satırı silinir (adet/piece kural ister).
   - M5: `CanonicalCodes` kapsamı genişletilir (`koli` → `adet` de eşanlamlı) — `koli`/`adet` kural olmadan kabul edilir.
10. Kanıt: `evidence/V1-RMD-1256/` altında kırmızı, yeşil, mutasyon, `diff.patch`, `allowlist-diff.txt`, plan-audit ve
    consistency-audit çıktıları, `RESULT.md`, `REVIEWS.md`. İncelemeler: `qa-backend` ve `qa-test-kalitesi`, salt okunur;
    FAIL bulgu düzeltme ve ikinci tur gerektirir.
11. Elle senaryo (çalıştırılmazsa kanıtta "çalıştırılmadı" yazılır): `adet` malzemeli ürün siparişi kural olmadan `koli`
    stok kalemine tamamlanır; teorik kayıt yazılmaz; aynı reçetede maliyet anlık görüntüsü Türkçe uyarıyla reddedilir.

## Out of scope

- Kötü satırların otomatik düzeltilmesi, silinmesi veya 1:1 dönüştürülmesi. Düzeltme yönetici işidir (V1-RMD-1254 ekranı).
- `koli`, `paket`, `box`, `porsiyon`, `pack`, `portion` ve diğer `Count` çiftlerinin eşanlamlılığı: açık kural gerekir (CTO kararı).
- Stok hareketi, fire, sayım, satın alma ve envanter ayarlama birim kontrolleri (`CanConvert` 1:1 kabulü): ayrı görev.
- Sipariş stok düşümünün (`product_stock_mappings`) birim kontrolü: reçete birimini kullanmaz; değişmez.
- Varsayılan stok lokasyonu kuralı: V1-RMD-1257 (plan, uygulanmaz bu görevde).
- Yeni rapor ekranı, yeni endpoint, migration, şema veya yeni dönüşüm kuralı verisi.
- `HostComposition.cs` ve `DualScreenApplication.cs` değişiklikleri.

## Dependencies

- V1-RMD-1254
- V1-RMD-319
- V1-RMD-660

## Blocker

- Yerine geçildi (CTO onayı 2026-12-04): kod, kanıt ve Owned surface V1-RMD-1258 altında devam eder (RecipeLifecycleService.cs
  kapsama alındı; round-2 bulguları R1-R3 1258'de, R4 residual). Bu görev kapanmaz; kanıt `evidence/V1-RMD-1256/` olarak kalır.

- Kapsam boşluğu (2 tur incelemede bulundu): `src/Modules/Recipes/Versioning/RecipeLifecycleService.cs` `HasConversionRule`
  kayıtlı birim kurallarını ham kodla karşılaştırır; eşanlamlı kod (örn. `piece` için `adet` kuralı) kayıt anında reddedilir,
  çalışma zamanında kabul edilir. Düzeltme bu dosyayı ve `recipe.unit_conversions` kopyalarının tekilliğini gerektirir;
  bu görevin Owned surface'i dışında. Bu görev ancak kapsam kararı plan commit'iyle verildikten sonra `Done` olabilir.
  Çalışma ağacı `git stash` ("V1-RMD-1256 backend, tests and evidence (blocked: RecipeLifecycleService surface gap ...)") içinde.

## Acceptance evidence

1. Kırmızı: yeni ve stash testleri düzeltme öncesi başarısız veya derlenmez (`evidence/V1-RMD-1256/red-*.log`); kayıt
   düzeltme commit'inden önce alınır.
2. Yeşil: listelenen test projeleri, arch testleri, migrate exit 0 (`evidence/V1-RMD-1256/green-*.log`).
3. M1-M5 kırmızı; `cp` yedeği ve `cmp` ile geri alındı (`evidence/V1-RMD-1256/mutation-*.log`).
4. Allowlist diff (yalnız Owned surface), `plan_audit_tool.py validate` ve `consistency_audit.py` temiz; `REVIEWS.md`
   içinde iki bağımsız salt okunur inceleme PASS.
5. Elle senaryo kanıtı (11. madde) veya "çalıştırılmadı" notu.

## Handoff

- V1-RMD-1257
