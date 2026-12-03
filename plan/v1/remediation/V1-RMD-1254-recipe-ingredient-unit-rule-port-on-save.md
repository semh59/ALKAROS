# V1-RMD-1254 - Birim dönüşüm kuralı olmayan reçete malzemesi kayıtta engellenir (V1-RMD-1253 yerine)

- Task ID: V1-RMD-1254
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

Ürün kararı (PO, 2026-12-03, F0191 "Kayıtta engelle"): reçete malzemesinin birimi, stok kaleminin takip birimine
tanımlı bir dönüşüm kuralıyla (aynı birim, aynı fiziksel boyutta birim veya `recipe.unit_conversions` kuralı; iki yön,
büyük/küçük harf ve baştaki-sondaki boşluk yok sayılır) bağlı değilse reçete sürümü kaydedilemez. Ekran Türkçe olarak
önce dönüşüm kuralının tanımlanması gerektiğini söyler. Satış bu kuralla hiçbir durumda durdurulmaz; satıştaki çalışma
zamanı davranışı V1-RMD-1255 kapsamındadır. Bu görev yalnız kayıt yollarını, daha önce kaydedilmiş kötü satırların
raporunu ve yönetim ekranını kapsar. Kötü satırlar otomatik dönüştürülmez, silinmez.

Bu görev V1-RMD-1253 yerine açılır. 1253 kapsam kararı beklerken `stash@{0}` ("V1-RMD-1253 backend, UI and evidence
(blocked: scope decision)") içinde uygulama ve kanıt tamamlanmıştı. CTO kararları (2026-12-03, üçü de onaylı) bu görevin
davranışını belirler:

- Karar 1 (kopya, eksik stok kalemi): Bir sürümü kopyalarken stok kalemi silinmiş bir satır yeni taslakta KORUNUR;
  yönetici onu taslakta silebilir. Kopyalama bu satırla reddedilmez. Etkinleştirme (Draft -> Active) ve kilitleme bu satırı
  yine reddeder (`StockItemMissingForIngredientException`). Stok kalemi var ama birim kuralı yoksa kopyalama
  `IngredientUnitRuleMissingException` ile reddedilir (kural değişmez).
- Karar 2 (bilinmeyen birim): Tanınmayan birim kodu (`UnknownUnitException`) malzeme ekleme ucunda 400 döner,
  `UserMessage` Türkçe "Birim tanınmıyor" metnidir (ham hata ve 500 yok). Hata kodu mevcut eşlemeye göre `UNKNOWN_UNIT`.
- Karar 3 (B7 yeniden deneme): Kural tanımlandıktan sonra aynı malzemenin eklenmesi HTTP 200 döner (201 değil); plan ve
  test bu değeri bekler. Malzeme ekleme ucu zaten 200 döndüğü için kod değişmez, yalnız test ve plan düzeltilir.

Önceki tur (V1-RMD-1251, Blocked) kodu `stash@{1}` içinde kaldı; bu görev yalnız 1253 turunun `stash@{0}` içeriğini
uygular. Kapatılan bulgular:

- B1 (kritik, migrate kırılması): `IStockTrackingUnitReader` yalnız Host'ta kayıtlıydı; migrate ve `DefaultCatalog` kompozisyonu
  (`HostComposition.ComposeModules`, `ValidateOnBuild = true`) onu çözemiyordu (exit 2). Çözüm: Postgres okuyucu
  `IRecipeLifecycleService.cs` içinde (`IStockCostResolver.cs` deseni: port ve cross-schema SQL aynı dosyada; Recipes zaten
  `purchasing.*` tablolarını okur) tanımlanır ve `RecipesModule` içinde kaydedilir. Host tarafındaki `TryAddScoped` satırı
  yalnız Host-only test kurulumları için ayna olarak kalır. `HostComposition` değişmez.
- B2 (orta): stok kalemi bulunamazsa satır sessizce atlanıyordu. Kayıtta bu bir kanıt eksikliğidir: ekleme reddedilir
  (`StockItemMissingForIngredientException`, 400 `REFERENCE_NOT_FOUND`, Türkçe). Kötü satır raporunda bu satır da listelenir;
  ad ve takip birimi `null` döner, ekran "Stok kalemi bulunamadı" gösterir. Migration yok, FK eklenmez.
- B3 (düşük): kural kontrolü birim kodlarını kırpmaz. Çözüm: birim kodu tek noktada normalize edilir (`Trim`), kural
  karşılaştırması `OrdinalIgnoreCase` ile yapılır, `HasStandardConversion` ile aynı kurallar.
- B4 (düşük): zaten Active sürümün yeniden etkinleştirilmesi 422 dönüyordu. Çözüm: kural kontrolü yalnız geçiş anında
  yapılır: `ActivateVersionAsync` yalnız `Draft` sürümde, `LockVersionForOperationalUseAsync` yalnız `IsLocked == false`
  sürümde. Zaten etkin/kilitli sürümde işlem 204 kalır.
- B5 (düşük, N+1): `PostgresRecipeVersionRepository.GetAllVersionsAsync` her sürüm için ayrı `GetByIdAsync` çalıştırıyordu.
  Çözüm: bu metot sürüm listesini ve tüm malzeme satırlarını en fazla iki sorguyla okur (`ANY` dizi parametresi). Başka
  `IRecipeVersionRepository` üyesi değişmez.
- B6, B7 (test eksiği): ters yön ve büyük/küçük harf testleri; HTTP testi kuralı tanımladıktan sonra aynı kaydı yeniden
  dener ve 200 bekler (Karar 3).
- UI: ipucu yön kelimesi ("aşağıdaki") kaldırılır, metin dönüşüm bölümünün yerini belirtmez. Dolu liste testi her satırı
  kendi satırı içinde doğrular. Kötü satır silindiğinde eksik listesi de yenilenir. Yeni anahtarlar yerine mevcut `unit` ve
  `ingredient` anahtarları kullanılır.

Kod kanıtı (bu görev açılmadan okundu):

- `src/Modules/Recipes/RecipesModule.cs`: `IRecipeLifecycleService` transient kaydı ve `IUnitConverter` singleton kaydı var;
  `IStockTrackingUnitReader` kaydı yok.
- `src/Host/Composition/HostComposition.cs` (`ComposeModules`) ve `src/Host/DualScreen/DualScreenApplication.cs` yalnız
  `ModuleRegistry.ComposeRoot` + `ApplyComposedModuleServices` kullanır; Host'un `TryAdd` bloğu migrate yolunda çalışmaz.
- `src/Modules/Recipes/Versioning/RecipeLifecycleService.cs`: kurucu çağrıları yalnız
  `tests/Modules/Recipes/Versioning/RecipeVersionDatabaseTests.cs` ve Host DI kayıtlarında; test çiftleri yok.
- `IUnitConverter` uygulayıcısı yalnız `UnitConverter`; `IRecipeVersionRepository` ve `IStockTrackingUnitReader` için test
  çiftleri yok (`grep` ile doğrulandı).
- `RecipeVersion.Activate` zaten Active sürümde idempotenttir (`RecipeVersion.cs` satır 198).
- Yönetim endpoint'leri: `RecipeCatalogMappingEndpoints.cs` `AddRecipeCatalogMappingExperience` (TryAdd) çağrısı
  `RecipeManagementHttpTests.cs` ve `RecipeCatalogMappingHttpTests.cs` tarafından kullanılır.
- Migrate komutu: `dotnet src/Host/bin/Debug/net8.0/ALKAROS.Host.dll --order-manifest database/MigrationComposition/order.json
  --migrations-dir database/migrations --db-url <url>`. Kompozisyon hatası SQL'den önce döner (exit 2).

## Owned surface

- `plan/v1/remediation/V1-RMD-1254-recipe-ingredient-unit-rule-port-on-save.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1254/**`
- `evidence/V1-RMD-1253/**` (1253 turunun kırmızı kanıtı ve önceki tur kanıtları; stash'ten geri yüklenir, değiştirilmez)
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/BuildingBlocks/Measurements/IUnitConverter.cs (V1-RMD-319, V1-RMD-660 sahipliğinde; yalnız `HasStandardConversion` imzası)
  - src/BuildingBlocks/Measurements/UnitConverter.cs (V1-RMD-319, V1-RMD-660 sahipliğinde; yalnız `HasStandardConversion` uygulaması)
  - tests/BuildingBlocks/Measurements/DimensionSafeUnitTests.cs (V1-RMD-319, V1-RMD-660 sahipliğinde; yalnız `HasStandardConversion` testleri)
  - src/Modules/Recipes/RecipesModule.cs (CTO onayı 2026-12-03; yalnız `IStockTrackingUnitReader` kaydı)
  - src/Modules/Recipes/Versioning/RecipeLifecycleService.cs (V11-RCP-001 sahipliğinde; yalnız kayıt kontrolleri, `FindIngredientUnitGapsAsync` ve kurucu parametresi)
  - src/Modules/Recipes/Versioning/IRecipeLifecycleService.cs (V11-RCP-001 sahipliğinde; yalnız `FindIngredientUnitGapsAsync` imzası, `IngredientUnitGap` ve `StockTrackingUnit` kayıtları, `IStockTrackingUnitReader` portu ve `PostgresStockTrackingUnitReader` sınıfı)
  - src/Modules/Recipes/Versioning/Exceptions.cs (V11-RCP-001 sahipliğinde; yalnız `IngredientUnitRuleMissingException` ve `StockItemMissingForIngredientException`)
  - src/Modules/Recipes/Versioning/PostgresRecipeVersionRepository.cs (V11-RCP-001 sahipliğinde; yalnız `GetAllVersionsAsync` toplu okuma)
  - src/Host/Experience/Recipes/RecipeManagementEndpoints.cs (V1-RMD-275, V1-RMD-319 sahipliğinde; yalnız `GET /unit-gaps`)
  - src/Host/Experience/Recipes/RecipeCatalogMappingEndpoints.cs (V1-RMD-275, V1-RMD-319, V11-RCP-003 sahipliğinde; yalnız `IngredientUnitRuleMissingException`, `StockItemMissingForIngredientException` ve bilinmeyen birim (400 `UNKNOWN_UNIT`) hata eşlemesi ile `IStockTrackingUnitReader` TryAdd aynası)
  - tests/Architecture/ApiConventions/api_convention_allowlist.json (V1-RMD-431 sahipliğinde; yalnız `GET /api/v1/management/recipes/unit-gaps` girdisi)
  - tests/Modules/Recipes/Versioning/RecipeVersionDatabaseTests.cs (V11-RCP-001 sahipliğinde; yalnız kurucu güncellemesi, bellek içi `IStockTrackingUnitReader` test çifti ve yeni kural DB testleri)
  - tests/Host/Experience/Recipes/RecipeManagementHttpTests.cs (V1-RMD-275, V1-RMD-319 sahipliğinde; yalnız 422 `UNIT_RULE_MISSING`, 400 eksik stok kalemi, 400 bilinmeyen birim ve `unit-gaps` testleri)
  - src/Clients/PosTerminal/src/features/management-recipes/api.ts (V1-RMD-500 sahipliğinde; yalnız `unit-gaps` çağrısı)
  - src/Clients/PosTerminal/src/features/management-recipes/api.test.ts (V1-RMD-500 sahipliğinde; yalnız `unit-gaps` testi)
  - src/Clients/PosTerminal/src/features/management-recipes/models.ts (V1-RMD-500 sahipliğinde; yalnız `IngredientUnitGap` tipi)
  - src/Clients/PosTerminal/src/features/management-recipes/RecipesSection.tsx (V1-RMD-500, V1-RMD-567 sahipliğinde; yalnız kural hatası metni ve kötü satır listesi)
  - src/Clients/PosTerminal/src/features/management-recipes/RecipesSection.test.tsx (V1-RMD-500 sahipliğinde; yalnız yeni UI testleri)
  - src/Clients/PosTerminal/src/strings.ts (paylaşılan Türkçe sözlük; yalnız yeni metinler)

Migration, csproj, lock dosyası ve paket değişmez. Yeni dosya eklenmez. `HostComposition.cs` ve `DualScreenApplication.cs`
bu göreve dahil değildir. Kapsam dışı dosya gerekirse yürütme durur ve yeni plan commit'i açılır.

Tüketici taraması (1253 turunda yapıldı): `IRecipeLifecycleService` kurucusu yalnız DI ve `RecipeVersionDatabaseTests.cs`
satır 51'de; `IStockTrackingUnitReader` ve `IUnitConversionRepository` kurucu parametresi olarak eklenir, test çifti
bellek içi olarak aynı dosyada tanımlanır. `IUnitConverter` yeni üye almaz.

## In scope

1. Kırmızı testler (düzeltme öncesi başarısız; kayıt `evidence/V1-RMD-1253/red-*.log` ve `prior-round/red-*.log` içindedir ve
   bu görevin kırmızı kanıtı olarak taşınır):
   - B1: migrate komutu (`ALKAROS.Host.dll --order-manifest ...`) RecipesModule kaydı eklenmeden exit 2 döner.
   - `HasStandardConversion`: `kg`-`g` doğru; `adet`-`adet` doğru; `adet`-`koli` yanlış; `kg`-`adet` yanlış; bilinmeyen birim yanlış.
   - Kayıt: `g` malzemesi `kg` stoğa eklenir → başarılı. `adet` malzemesi `kg` stoğa, kural yokken → 422
     `UNIT_RULE_MISSING`. Aynı kayıt aktif `koli->adet` kuralı tanımlıyken → başarılı.
   - B6: ters yön kuralı (`adet->koli` tanımlıyken `koli` malzemesi, takip birimi `adet`) başarılı; büyük/küçük harf
     (`KOLI` kuralı, `koli` malzemesi) başarılı.
   - B3: baştaki-sondaki boşluk (`" Koli "` malzemesi, `koli->adet` kuralı) başarılı.
   - B2: stok kalemi yoksa ekleme 400 `REFERENCE_NOT_FOUND` (Türkçe mesaj) döner; `unit-gaps` bu satırı ad ve takip birimi
     `null` olarak listeler.
   - Bilinmeyen birim (Karar 2): malzeme ekleme 400 döner, `UserMessage` "Birim tanınmıyor"; ham hata ve 500 yok.
   - Kopya (Karar 1): stok kalemi silinmiş satırlı sürümden `CreateNextVersionDraftAsync` başarılı olur ve satır taslakta
     kalır; aynı taslağın etkinleştirilmesi ve kilitlenmesi reddedilir. Stok kalemi var ama kuralı yoksa kopya
     `IngredientUnitRuleMissingException` ile reddedilir.
   - B4: zaten Active sürümü yeniden etkinleştirme 204 (istisna yok); zaten kilitli sürümü kilitleme 204.
   - Rapor: `GET /unit-gaps` kötü satırı listeler; kural tanımlandığında liste boşalır.
   - B7 (Karar 3): HTTP testi: 422 sonrası `POST /unit-conversions` ile kural tanımlanır, aynı malzeme ekleme 200 döner.
   - UI: 422 `UNIT_RULE_MISSING` metni Türkçe; kötü satır listesinde her satır kendi satırında (reçete, malzeme, birim,
     takip birimi); bir satır silinince liste yenilenir; ipucu metninde yön kelimesi yok.
2. Kontrol mantığı (`RecipeLifecycleService`): kurucuya `IStockTrackingUnitReader` ve `IUnitConversionRepository` eklenir
   (mevcut `IUnitConverter` korunur). Kabul: `HasStandardConversion(unit, trackingUnit)` ya da aktif
   `recipe.unit_conversions` satırı (iki yön, normalize edilmiş kod). Kötü birim `IngredientUnitRuleMissingException`
   fırlatır; Türkçe `UserMessage` stok kalemi adını, birimi ve takip birimini içerir ve kuralı önce tanımlamayı söyler.
   Kontrol noktaları: `AddIngredientToDraftAsync` (yeni satır), `CreateNextVersionDraftAsync` (kopyalanan satırlar; Karar 1),
   `ActivateVersionAsync` (yalnız Draft), `LockVersionForOperationalUseAsync` (yalnız kilitsiz sürüm).
3. Okuma: `IStockTrackingUnitReader.GetAsync(stockItemIds)` stok kalemlerinin ad ve takip birimini döndürür;
   Postgres okuyucu `inventory.stock_items` üzerinde tek `ANY(@ids)` sorgusu yapar. Kayıt yolu eksik stok kalemini
   reddeder (B2). Rapor eksik stok kalemini `null` ad ve takip birimiyle listeler. Tüm malzeme satırları
   `IRecipeRepository.GetAllAsync` ve `IRecipeVersionRepository.GetAllVersionsAsync` ile okunur; `GetAllVersionsAsync`
   sürüm ve malzeme satırlarını toplu okur (B5).
4. Kural tek kaynak: kayıt kontrolü ve rapor filtresi aynı özel metotla yapılır; birim kodu `Trim` edilir.
5. `HasStandardConversion` (Measurements): aynı kod doğru; ikisi de bilinen ve aynı boyutta ve boyut `Count` değilse
   doğru; diğer durumlar yanlış. `TryConvert`/`Convert` davranışı değişmez.
6. HTTP: `RecipeManagementEndpoints` `GET /unit-gaps` (manager yetkisi, mevcut grup). Hata eşlemeleri:
   `IngredientUnitRuleMissingException` → `(422, "UNIT_RULE_MISSING", UserMessage)`;
   `StockItemMissingForIngredientException` → `(400, "REFERENCE_NOT_FOUND", UserMessage)`;
   `UnknownUnitException` → `(400, "UNKNOWN_UNIT", "Birim tanınmıyor")`. Allowlist girdisi bu uç için tek satır,
   `task` alanı `V1-RMD-1254`.
7. İstemci: `RecipesSection.tsx` malzeme eklemede `UNIT_RULE_MISSING`, `REFERENCE_NOT_FOUND` ve `UNKNOWN_UNIT` kodlarını Türkçe
   metinle gösterir (ham hata basılmaz); yönetim ekranında kötü satır listesi gösterilir. Metinler `strings.ts` içinde;
   mevcut `unit` ve `ingredient` anahtarları yeniden kullanılır.
8. Yeşil: `tests/BuildingBlocks/Measurements`, `tests/Modules/Recipes/Versioning`, `tests/Host/Experience/Recipes` ve
   `tests/Modules/Production/StockEffects` projeleri exit 0. `tests/Architecture/ApiConventions` ve
   `tests/Architecture/ModuleBoundaries` exit 0. Host kompozisyonu: migrate komutu (boş bir hedef veritabanına, exit 0);
   `ALKAROS.Host.Tests` içinde sınıf filtreli `HostConstructabilityTests`, `HostModuleReachabilityTests` ve
   `MigrationComposition` sınıfları; `DefaultCatalog` kullanan `ChannelReportHttpTests`, `YemeksepetiStatusSyncTests`,
   `TrendyolGoMenuTests`, `OnlinePlatformCredentialHttpTests` ve `ProductionExperienceCompositionTests` sınıfları exit 0.
   Client: `src/features/management-recipes` vitest, `oxlint --max-warnings=0`, `tsc --noEmit`,
   `node tools/client-build-gate/clientBuildGate.js --base <görev başlangıç commit'i>` exit 0.
9. Mutasyon (cp yedeği, geri alma, cmp; en az 3, her biri kırmızı testi kırmızı bırakmalı):
   - M1: `AddIngredientToDraftAsync` kural kontrolü atlanır.
   - M2: `HasStandardConversion` `Count` boyutunu da 1:1 kabul eder.
   - M3: aktif kural tablosu kontrolü kaldırılır (kural tanımlıyken başarısız kalmalı).
   - M4: eksik stok kalemi reddi kaldırılır (sessiz atlama geri gelir).
10. Kanıt: `evidence/V1-RMD-1254/` altında yeşil, mutasyon, diff, allowlist, client build gate, plan-audit ve
    consistency-audit çıktıları; `RESULT.md` ve `REVIEWS.md`. Kırmızı kanıt `evidence/V1-RMD-1253/red-*.log` olarak
    referans verilir ve değiştirilmez.

## Out of scope

- Mevcut kötü satırların otomatik düzeltilmesi, silinmesi ya da 1:1 dönüştürülmesi. Kötü satırlar yalnız raporlanır.
- Satış, sipariş teorik tüketimi (`OrderStockConsumptionService`), üretim (`ProductionStockEffectService`) ve maliyet anlık
  görüntüsü (`RecipeCostSnapshotService`) çalışma zamanı davranışı: V1-RMD-1255.
- Varsayılan stok lokasyonu kuralı: ayrı görev (uygulanmaz).
- Üretim partisi portion birimi ile reçete verim birimi karşılaştırması: mevcut `ProductionBatchUnitMismatchException` davranışı korunur.
- Stok hareketi, fire, sayım, satın alma ve envanter ayarlama birim kontrolleri (`CanConvert` 1:1 kabulü): ayrı görev gerekir.
- `adet`-`piece`, `porsiyon`-`portion`, `paket`-`pack`, `koli`-`box` gibi eşanlamlı birimler otomatik eşdeğer kabul
  edilmez; operatör `recipe.unit_conversions` ile 1 faktörlü kural tanımlar.
- Migration, şema, FK ekleme, yeni dönüşüm kuralı verisi girişi.
- `HostComposition.cs` ve `DualScreenApplication.cs` değişiklikleri.

## Dependencies

- V11-RCP-001
- V1-RMD-275
- V1-RMD-319
- V1-RMD-660
- V1-RMD-431

## Acceptance evidence

1. Kırmızı: B1 migrate exit 2 kaydı ve yeni testlerin düzeltme öncesi başarısızlığı `evidence/V1-RMD-1253/red-*.log`
   ve `evidence/V1-RMD-1253/red-B1-migrate.log` (1253 turunda üretildi, değiştirilmez; `RESULT.md` referans verir).
2. Yeşil: .NET test projeleri, arch testleri, Host kompozisyon sınıfları, migrate exit 0 ve client kapıları exit code 0
   (`evidence/V1-RMD-1254/green-*.log`).
3. M1-M4 kırmızı; cp yedeği ve cmp ile geri alındı (`evidence/V1-RMD-1254/mutation-*.log`).
4. Allowlist diff, `plan_audit_tool.py validate` ve `consistency_audit.py` temiz; `evidence/V1-RMD-1254/REVIEWS.md` içinde
   `qa-veritabani` incelemesi (1253 turunda PASS, kayıt `evidence/V1-RMD-1253/`) ve son diff üzerinde bir salt okunur
   `qa-backend` incelemesi PASS. Bulgu FAIL ise düzeltme ve yeni inceleme zorunludur.
5. Elle senaryo (çalıştırılmazsa kanıtta açıkça "çalıştırılmadı" yazılır): yönetici "Reçeteler" ekranında, takip birimi
   `kg` olan Un kalemine birim `adet` ile malzeme ekler. Türkçe hata (birim dönüşüm kuralı tanımlanmadan kaydedilemez)
   görünür. Birim dönüşümleri bölümünde `adet -> kg` kuralı tanımlanınca aynı malzeme kaydedilir. Satış bu adımda
   etkilenmez; sipariş tüketimi V1-RMD-1255 öncesinde mevcut 1:1 davranışıyla çalışır ve bu not kanıta yazılır.

## Handoff

- V1-RMD-1255
