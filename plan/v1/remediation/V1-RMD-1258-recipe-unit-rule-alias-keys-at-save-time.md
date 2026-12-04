# V1-RMD-1258 - Kayıtlı kötü reçete satırları çalışma zamanında sessizce dönüştürülmez; adet ve piece eşanlamlıdır; kayıt kontrolü eşanlamlı kuralı görür (V1-RMD-1256 yerine)

- Task ID: V1-RMD-1258
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

V1-RMD-1256 kapsamının (kayıtlı kötü reçete satırları, adet/piece eşanlamlılığı) devamıdır. 1256 `RecipeLifecycleService`
yüzey boşluğu nedeniyle Blocked kaldı. CTO onayı (2026-12-04): bu görev 1256 yüzeyinin tamamını, `RecipeLifecycleService.cs`
dosyasını ve ham birim kodu karşılaştıran diğer yerleri kapsar. 1256 kodu ve kanıtı `git stash` içindedir; bu görev onu uygular.

Kapsam kararları (1256'dan devralındı, değişmedi):

1. `adet` ve `piece` aynı birimdir: `StandardUnits` içinde ikisi de `Count` temel birimi, çarpan 1.0. Diğer tüm `Count` çiftleri
   açık kural ister. Eşanlamlılık tek yerde (`StandardUnits.CanonicalCodes`) tanımlanır.
2. Çalışma zamanı kuralı: `IUnitConverter.HasDefinedConversion(from, to)` tek kontrol noktasıdır. Kural eksik kötü satır
   üretim partisini reddeder (stok hareketi yok), maliyet anlık görüntüsünü reddeder (Türkçe 422 `UNIT_RULE_MISSING`) ve
   sipariş teorik tüketiminde yazılmaz (`ILogger.LogWarning`, sipariş tamamlanır).

1256 round-2 incelemesinde (`qa-backend` ve `qa-test-kalitesi`, FAIL) kalan gerçek bulgular bu göreve alınır:

- R1 (`qa-backend` #1, surface gap): `RecipeLifecycleService.HasConversionRule` ham kodla karşılaştırır. Alias ile kayıtlı kural
  (örn. `koli`→`adet` kuralı, ingredient birimi `piece`) kayıt anında reddedilir, çalışma zamanında kabul edilir. Düzeltme:
  kanonik kod tek yardımcıdan (`StandardUnits.Canonical`) alınır; kayıt kontrolü ve `FindIngredientUnitGapsAsync` aynı
  kanonik karşılaştırmayı kullanır. `UnitConverter.Normalize` aynı yardımcıyı çağırır (eşanlamlı tanım tek yerde kalır).
- R2 (`qa-test-kalitesi` #8): teorik kayıt testi stok düşümünü (ürün eşlemesi, 10→8) doğrulamıyor. Düzeltme: stok bakiyesi
  assertion'ı eklenir.
- R3 (`qa-test-kalitesi`): `LogWarning` içeriği testsiz. Düzeltme: test dosyası içinde yakalayan bir `ILoggerProvider` ile
  mesajda ürün, malzeme ve birim kimliklerinin bulunduğu doğrulanır.
- R4 (residual, kapsam dışı): aynı kanonik çiftin iki yazımıyla (`koli`→`adet` ve `koli`→`piece`) DB'de zaten kaydedilmiş
  çift satırlarının açılışta hangisinin yükleneceği (sıra bağımlılığı) ve `Count` çiftlerinin stok hareketi / satın alma /
  fire / envanter ayarlama yollarındaki 1:1 kabulü (`CanConvert`). Bu bulgular ayrı görevdir; bu görevde kapatılmaz.

Ham birim kodu karşılaştıran yerlerin taraması (bu görev açılmadan yapıldı, `git grep`):

- Ham kod karşılaştırması ve kural kontrolü: `RecipeLifecycleService.cs:54-64` (düzeltilir), `:83` (gap listesi, düzeltilir).
- Ham eşitlik kısayolu, sonra `CanConvert`/`Convert`: `InventoryAdjustmentService.cs:75`, `StockMovementService.cs:62`,
  `WasteRecordingService.cs:107`, `IPurchasingService.cs:244` (yalnız incelenir; değişiklik gerekmez: `CanConvert` synonym'u
  zaten kabul eder, kısayol yanlış sonuç üretmez).
- `ProductionStockEffectService.cs:607` (`batchUnitCode` ile `yieldUnitCode` ham eşitliği, sonra `Convert`): yalnız incelenir,
  1256 kapsamında değişir (kural kontrolü eklenir).
- `UnitConverter.Normalize` zaten kanonik; tek kaynak `StandardUnits.Canonical` olur.
- İstemci (`src/Clients`) birim karşılaştırması yok (`git grep` boş).
- DI kayıtları (`TryAddSingleton<IUnitConverter, UnitConverter>`), `new UnitConverter(` çağrıları, `RecipeManagementEndpoints`
  POST (`converter.RegisterConversion` kayıttan önce, bellek içi reddi), `UnitConversionLoaderHostedService` ve arch allowlist
  için değişiklik yok: yeni endpoint, DI kaydı, migration, istemci metni veya `ApiConventions` girdisi yoktur.

Yeni dosya, migration, csproj, lock veya paket yoktur.

## Owned surface

- `plan/v1/remediation/V1-RMD-1258-recipe-unit-rule-alias-keys-at-save-time.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1258/**`
- `evidence/V1-RMD-1256/**` ve `evidence/V1-RMD-1255/**` (stash'ten geri yüklenir; değiştirilmez, bu görevin Done commit'inde izlenir)
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/BuildingBlocks/Measurements/StandardUnits.cs (Measurements yapı bloğu; V1-RMD-319, V1-RMD-660 ile aynı sahiplik; CTO onayı 2026-12-03 ve 2026-12-04; `CanonicalCodes` alanı ve public `Canonical(string code)` yardımcısı)
  - src/BuildingBlocks/Measurements/IUnitConverter.cs (V1-RMD-319, V1-RMD-660, V1-RMD-1254 sahipliğinde; yalnız `HasDefinedConversion` imzası ve `HasStandardConversion` açıklaması)
  - src/BuildingBlocks/Measurements/UnitConverter.cs (V1-RMD-319, V1-RMD-660, V1-RMD-1254 sahipliğinde; yalnız `HasDefinedConversion`, eşanlamlı `HasStandardConversion`, `RegisterConversion` kontrolü ve `Normalize`in `StandardUnits.Canonical` çağrısı)
  - tests/BuildingBlocks/Measurements/DimensionSafeUnitTests.cs (V1-RMD-319, V1-RMD-660, V1-RMD-1254 sahipliğinde; yalnız `HasDefinedConversion`, eşanlamlı çift ve bilinmeyen birim testleri)
  - src/Modules/Production/StockEffects/ProductionStockEffectService.cs (V1-RMD-344, V1-RMD-419, V1-RMD-777, V11-RMD-002 sahipliğinde; yalnız iki dönüşüm noktasında kural kontrolü ve `:607` batch/yield eşitlik dalında kural kontrolü)
  - src/Modules/Production/StockEffects/Exceptions.cs (CTO onayı 2026-12-03; yalnız `ProductionBatchUnitMismatchException` kurucusundaki `innerException` parametresinin isteğe bağlı yapılması)
  - tests/Modules/Production/StockEffects/ProductionStockEffectsDatabaseTests.cs (V1-RMD-344, V1-RMD-419, V11-RMD-002 sahipliğinde; yalnız kural eksik ve kural tanımlı parti testleri)
  - src/Host/Experience/Orders/OrderStockConsumption/OrderStockConsumptionService.cs (V1-RMD-144, V1-RMD-152, V1-RMD-357, V1-RMD-486, V1-RMD-1244 sahipliğinde; yalnız `RecordTheoreticalConsumptionAsync` kural kontrolü ve `ILogger<OrderStockConsumptionService>` kurucu parametresi)
  - tests/Host/Experience/Orders/Confirmation/QrOrderExpiryHostedServiceTests.cs (V11-RCP-004, V1-RMD-780, V12-QRO-002 sahipliğinde; yalnız `CreateStore` içindeki kurucu çağrısına `NullLogger` argümanı)
  - tests/Host/Experience/Orders/TableDraft/OrderManagementTableDraftHttpTests.cs (V1-RMD-123, V1-RMD-128, V1-RMD-160 sahipliğinde; yalnız kural eksik malzemeli siparişin tamamlandığını, teorik kaydın yazılmadığını, stok bakiyesinin değişmediğini ve `LogWarning` içeriğini doğrulayan testler ile kural tanımlı karşılığı; test içi yakalayan `ILoggerProvider`)
  - src/Modules/Recipes/CostSnapshots/IRecipeCostSnapshotService.cs (V1-RMD-333, V11-RCP-002 sahipliğinde; yalnız dönüşüm noktasında kural kontrolü)
  - src/Modules/Recipes/CostSnapshots/Exceptions.cs (V1-RMD-333 sahipliğinde; yalnız `StockUnitRuleMissingException`)
  - src/Modules/Recipes/Versioning/RecipeLifecycleService.cs (V11-RCP-001, V1-RMD-1254 sahipliğinde; yalnız `HasConversionRule` ve `FindIngredientUnitGapsAsync` kuralının kanonik karşılaştırmaya çevrilmesi, 1256 yüzeyine ek olarak CTO kararı 2026-12-04)
  - src/Host/Composition/Errors/ApiErrorCatalog.cs (V1-RMD-431 sahipliğinde; yalnız `RecipeCostSnapshots` alanına `StockUnitRuleMissingException` kolu)
  - tests/Host/Errors/ApiErrorCatalogTests.cs (V1-RMD-1134, V1-RMD-431 sahipliğinde; yalnız yeni kolun testi)
  - tests/Modules/Recipes/CostSnapshots/RecipeCostSnapshotDatabaseTests.cs (V1-RMD-333, V1-RMD-423 sahipliğinde; yalnız kural eksik anlık görüntü testi)
  - tests/Modules/Recipes/Versioning/RecipeVersionDatabaseTests.cs (V11-RCP-001, V1-RMD-1254 sahipliğinde; adet→piece kayıt testi, adet→koli kayıt reddi, alias-anahtarlı kuralın kayıt ve gap kontrolü ve kayıt/çalışma zamanı tutarlılık testi)
  - src/Modules/Inventory/ManualAdjustments/InventoryAdjustmentService.cs (V1-RMD-1254 yüzeyi dışında; yalnız incelenir, değişiklik beklenmez)
  - src/Modules/Inventory/MovementLedger/StockMovementService.cs (yalnız incelenir, değişiklik beklenmez)
  - src/Modules/Inventory/WasteRecording/WasteRecordingService.cs (yalnız incelenir, değişiklik beklenmez)
  - src/Modules/Purchasing/OrdersAndReceipts/IPurchasingService.cs (yalnız incelenir, değişiklik beklenmez)

Migration, csproj, lock dosyası ve paket değişmez. Yeni dosya eklenmez; yeni test sınıfı yerine mevcut test dosyalarına
yeni test metotları eklenir. Yeni DI kaydı, yeni endpoint, yeni istemci metni ve `ApiConventions` allowlist değişikliği
yoktur. `HostComposition.cs` ve `DualScreenApplication.cs` bu göreve dahil değildir. Kapsam dışı dosya gerekirse
yürütme durur ve yeni plan commit'i açılır.

## In scope

1. Eşanlamlılık (tek yer): `StandardUnits.CanonicalCodes` (`adet` → `piece`, `OrdinalIgnoreCase`) ve public
   `StandardUnits.Canonical(string code)` (bilinmeyen kod olduğu gibi, trim ve küçük harf ile döner). `UnitConverter.Normalize`
   yalnız bu yardımcıyı çağırır. `HasStandardConversion` iki kodun kanonik karşılığı aynıysa true döner (ikisi de bilinen birim
   olmak koşuluyla). `RegisterConversion` aynı kanonik çifti `from == to` gibi işler: faktör 1 kabul edilir, başka faktör
   `ContradictoryUnitConversionException` fırlatır; yazım farklı ama faktör aynıysa kabul edilir.
2. `IUnitConverter.HasDefinedConversion(from, to)`: iki birim de bilinen birimse ve (`HasStandardConversion` veya bellekte
   iki yönden biriyle kayıtlı özel kural). Bilinmeyen birim (aynı kodlar dahil) false. `Convert`/`TryConvert` davranışı değişmez.
3. Kayıt kontrolü (R1): `RecipeLifecycleService.HasConversionRule` ve `FindIngredientUnitGapsAsync` aynı kanonik karşılaştırmayı
   kullanır: ingredient birimi, takip birimi ve kayıtlı kuralın iki ucu `StandardUnits.Canonical` ile karşılaştırılır. Bilinen
   birim koşulu bu kayıt kontrolünde yoktur (kayıtlı kural DB'den gelir; mevcut davranış korunur). Tutarlılık testi: aynı
   girdide kayıt kontrolü ile çalışma zamanı (`HasDefinedConversion`) ayrışmaz: `adet`/`piece` çifti, iki yönde alias kuralı,
   `Count` çifti kuralsız (reddedilir), bilinmeyen birim (çalışma zamanı reddeder).
4. Üretim (`ProductionStockEffectService`): ingredient dönüşümünden önce `HasDefinedConversion` (eksikse
   `InvalidProductionStockEffectException`, stok hareketi yok); `ActualQuantityInYieldUnit` içinde (`:607` dahil) kural eksikse
   `ProductionBatchUnitMismatchException` (innerException yok).
4a. Sipariş (`OrderStockConsumptionService.RecordTheoreticalConsumptionAsync`): kural eksik veya stok kalemi silinmişse satır
   atlanır, `ILogger.LogWarning` ile ürün, malzeme ve birim kimlikleri yazılır; sipariş tamamlanır; stok düşümü ürün
   eşlemesinden değişmeden yapılır. Kural varsa `Convert` ile yazılır, `TryConvert` kaldırılır. Kurucu parametresi:
   `ILogger<OrderStockConsumptionService>`; DI değişmez.
5. Maliyet anlık görüntüsü (`IRecipeCostSnapshotService`): `Convert` öncesi `HasDefinedConversion`; eksikse
   `StockUnitRuleMissingException` (Türkçe `UserMessage`: malzeme birimi, takip birimi ve önce birim dönüşüm kuralını
   tanımlama). Anlık görüntü satırı yazılmaz.
6. Hata eşlemesi: `ApiErrorCatalog.RecipeCostSnapshots` içine `StockUnitRuleMissingException => (422, "UNIT_RULE_MISSING", ...)`.
   Üretim yanıtları mevcut eşlemeyle kalır.
7. Round-2 düzeltmeleri R2 ve R3: teorik kayıt testi stok bakiyesinin ürün eşlemesi kadar (10→8) düştüğünü doğrular; `LogWarning`
   test içinde yakalanır ve içeriği (ürün, malzeme, birim kimlikleri) doğrulanır.
8. Kırmızı (düzeltme öncesi, `evidence/V1-RMD-1258/red-*.log`): `HasDefinedConversion` ve eşanlamlı testleri; alias-anahtarlı
   kuralın kayıt kontrolü (`koli` takip birimi, `piece` ingredient, `koli`→`adet` kuralı → kabul, gap listesinde yok);
   üretim kural yok → reddedilir ve hiçbir tüketim yazılmaz; kural varken başarılı; üretim verim birimi `piece`/`portion`
   kural yok → `ProductionBatchUnitMismatchException`; maliyet kural yok → `StockUnitRuleMissingException` ve satır yok;
   sipariş `koli` malzemesi kural yok → sipariş 200, teorik kayıt yok, stok değişmez, uyarı loglanır; `adet`→`piece` kayıt
   kuralı yok → kabul (synonym). Kırmızı kanıt yeni testler için de alınır.
9. Yeşil: `tests/BuildingBlocks/Measurements`, `tests/Modules/Production/StockEffects`, `tests/Modules/Recipes/CostSnapshots`,
   `tests/Modules/Recipes/Versioning`, `tests/Host/Errors`, `tests/Host/Experience/Orders` (`OrderManagementTableDraftHttpTests`,
   `QrOrderExpiryHostedServiceTests`), `tests/Host/Experience/Recipes` ve `tests/Host/Experience/Production` exit 0;
   `tests/Architecture/ApiConventions` ve `tests/Architecture/ModuleBoundaries` exit 0; migrate boş geçici veritabanında exit 0.
   Test sınıfı (`OrderManagementTableDraftHttpTests`) üç ad grubunda koşulur (1256 kanıtındaki gruplar).
10. Mutasyon (en az 5; her biri ilgili kırmızı testi kırmızı bırakır; `cp` yedeği, geri alma ve `cmp`):
   - M1: üretim ingredient kural kontrolü kaldırılır.
   - M2: sipariş teorik tüketiminde kural kontrolü kaldırılır (kötü satır kayda girer).
   - M3: maliyet anlık görüntüsünde kural kontrolü kaldırılır.
   - M4: `CanonicalCodes` içinde `adet` → `piece` satırı silinir.
   - M5: `CanonicalCodes` kapsamı genişletilir (`koli` → `adet` de eşanlamlı).
   - M6: `RecipeLifecycleService.HasConversionRule` ham karşılaştırmaya döner (R1 kırmızısı).
11. Kanıt: `evidence/V1-RMD-1258/` altında kırmızı, yeşil, mutasyon, `diff.patch`, `allowlist-diff.txt`, plan-audit ve
    consistency-audit çıktıları, `RESULT.md`, `REVIEWS.md`. İncelemeler: `qa-backend` ve `qa-test-kalitesi`, salt okunur;
    FAIL bulgu düzeltme ve ikinci tur gerektirir. Kanıt, son kod değişikliğinden sonra üretilir (eski log kabul edilmez).
12. Elle senaryo (çalıştırılmazsa kanıtta "çalıştırılmadı" yazılır): `adet` malzemeli ürün siparişi kural olmadan `koli`
    stok kalemine tamamlanır; teorik kayıt yazılmaz; aynı reçetede maliyet anlık görüntüsü Türkçe uyarıyla reddedilir.

## Out of scope

- Kötü satırların otomatik düzeltilmesi, silinmesi veya 1:1 dönüştürülmesi. Düzeltme yönetici işidir (V1-RMD-1254 ekranı).
- `koli`, `paket`, `box`, `porsiyon`, `pack`, `portion` ve diğer `Count` çiftlerinin eşanlamlılığı: açık kural gerekir (CTO kararı).
- Stok hareketi, fire, sayım, satın alma ve envanter ayarlama birim kontrolleri (`CanConvert` 1:1 kabulü): ayrı görev (R4).
- DB'de aynı kanonik çiftin iki satırının tekilleştirilmesi (R4): POST/DB tarafı, ayrı görev.
- Sipariş stok düşümünün (`product_stock_mappings`) birim kontrolü: reçete birimini kullanmaz; değişmez.
- Varsayılan stok lokasyonu kuralı: V1-RMD-1259 (plan, bu görevde uygulanmaz).
- Yeni rapor ekranı, yeni endpoint, migration, şema veya yeni dönüşüm kuralı verisi.
- `HostComposition.cs` ve `DualScreenApplication.cs` değişiklikleri.

## Dependencies

- V1-RMD-1254
- V1-RMD-319
- V1-RMD-660

## Acceptance evidence

1. Kırmızı: yeni ve stash testleri düzeltme öncesi başarısız veya derlenmez (`evidence/V1-RMD-1258/red-*.log`); kayıt
   düzeltme commit'inden önce alınır.
2. Yeşil: listelenen test projeleri, arch testleri, migrate exit 0 (`evidence/V1-RMD-1258/green-*.log`).
3. M1-M6 kırmızı; `cp` yedeği ve `cmp` ile geri alındı (`evidence/V1-RMD-1258/mutation-*.log`).
4. Allowlist diff (yalnız Owned surface), `plan_audit_tool.py validate` ve `consistency_audit.py` temiz; `REVIEWS.md`
   içinde iki bağımsız salt okunur inceleme PASS.
5. Elle senaryo kanıtı (12. madde) veya "çalıştırılmadı" notu.

## Handoff

- V1-RMD-1259
