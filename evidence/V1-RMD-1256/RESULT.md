# V1-RMD-1256 sonuç

- Görev: kayıtlı kötü reçete satırları çalışma zamanında sessizce dönüştürülmez; adet ve piece eşanlamlıdır (V1-RMD-1255 yerine).
- Başlangıç: `58193cfc9` (plan), `196aacdab` (InProgress baseline). Stash: `stash@{0}` (1255) uygulandı, stash silinmedi.

## Değişen dosyalar (allowlist içinde)

- Birim yapı bloğu: `StandardUnits.cs` (`CanonicalCodes`: adet -> piece), `UnitConverter.cs` (Normalize, HasStandardConversion eşanlamı, HasDefinedConversion, RegisterConversion eşanlam kontrolü), `IUnitConverter.cs`.
- Üretim: `ProductionStockEffectService.cs` (ingredient ve verim birimi kural kontrolü), `Exceptions.cs` (`ProductionBatchUnitMismatchException` innerException isteğe bağlı; taban `ProductionStockEffectException` kurucusu `Exception?` kabul eder: derleme için gerekli, CTO yüzey onayı kapsamında).
- Sipariş: `OrderStockConsumptionService.cs` (kural yoksa satır atlanır, LogWarning, ILogger kurucu parametresi).
- Maliyet: `IRecipeCostSnapshotService.cs`, `Recipes/CostSnapshots/Exceptions.cs` (`StockUnitRuleMissingException`, Türkçe UserMessage).
- Hata eşlemesi: `ApiErrorCatalog.cs` (422 `UNIT_RULE_MISSING`).
- Testler: DimensionSafeUnitTests, ProductionStockEffectsDatabaseTests, OrderManagementTableDraftHttpTests, RecipeCostSnapshotDatabaseTests, RecipeVersionDatabaseTests, ApiErrorCatalogTests, QrOrderExpiryHostedServiceTests (NullLogger).

## Kırmızı (düzeltme öncesi, HEAD kaynaklarıyla)

- Measurements: derleme kırmızı (`HasDefinedConversion` yok) — `red-build-measurements.log`.
- Production: 2 başarısız (kuralsız adet->koli reddi, piece->portion parti reddi) — `red-production-stockeffects.log`.
- TableDraft: koli Theory çağrısı başarısız (kayıt yazılıyor) — `red-orders-tabledraft.log`.
- Versioning: adet->piece kayıt kabulü başarısız — `red-recipes-versioning.log`.
- CostSnapshots: derleme kırmızı (`StockUnitRuleMissingException` yok) — `red-build-costsnapshots.log`.
- Stash'in kendi kırmızı kanıtı: `evidence/V1-RMD-1255/` (korundu).

## Yeşil (final)

| Proje | Sonuç | Kanıt |
|---|---|---|
| Measurements | 42/42 | `final3-measurements.log` |
| Production StockEffects | 14/14 | `final3-production-stockeffects.log` |
| Recipes CostSnapshots | 16/16 | `final3-costsnapshots.log` |
| Recipes Versioning | 40/40 | `final3-recipes-versioning.log` |
| Host Orders TableDraft | 92/92 (üç ad grubu: 57+14+21) | `final3-orders-g1/g2/g3.log` |
| Host Errors | 236/236 | `final3-host-errors.log` |
| Host Experience Recipes | 24/24 | `final3-host-recipes.log` |
| Host Experience Orders Confirmation (QR expiry) | 6/6 | `green-qr-expiry.log` (ilk tur; sonrasında OrderStockConsumptionService değişmedi) |
| Host Experience Production | 4/4 | `green-host-production.log` (ilk tur) |
| Architecture ApiConventions | 17/17 | `final3-apiconventions.log` |
| Architecture ModuleBoundaries | 31/31 | `final3-architecture.log` |
| Migrate (boş geçici veritabanı `alkaros_mig_1256`) | exit 0, 235 uygulandı | `green-migrate.log` |

Not: Tam TableDraft sınıfı tek koşuda iki kez test host kilitlendi ("Test ana işlemi kilitlendi"); aynı sınıf üç ad grubunda koşularak tamamlandı. Kök neden doğrulanmadı.

## Mutasyon (cp yedeği, geri alma, cmp ile doğrulandı)

- M1 (üretim ingredient kural kontrolü kaldırıldı): 1 başarısız — `mutation-M1.log`.
- M2 (sipariş teorik kayıtta kural kontrolü adet/adet'e çevrildi): 1 başarısız — `mutation-M2.log`.
- M3 (maliyet kural kontrolü adet/adet'e çevrildi): 1 başarısız — `mutation-M3.log`.
- M4 (adet->piece eşanlamı kaldırıldı): 1 başarısız — `mutation-M4.log`.
- M5 (koli da piece'e eşanlamlı yapıldı): 2 başarısız — `mutation-M5.log`.
- Her mutasyondan sonra kaynak dosyası yedekten geri kopyalandı ve `cmp` ile doğrulandı; geri alma sonrası testler yeniden derlenip final koşuldu.

## Analiz ve doğrulamalar

- `plan_audit_tool.py validate` ve `consistency_audit.py`: bu RESULT'un sonunda çalıştırıldı (aşağıdaki kapanış bölümüne bakın).
- Client gate: kapsam dışı (`src/Clients` değişmedi).
- Allowlist: `allowlist-diff.txt` (yalnız Owned surface yolları).

## Kalan açıklar (bilinçli)

- Atlanan sipariş satırı için LogWarning içeriği test edilmedi (logger yakalama altyapısı yok).
- `RecipeManagementEndpoints` POST: bilinmeyen birimli kural kaydı reddedilmiyor; çalışma zamanında reddediliyor (plan kapsamında değil, test yok).
- Stok hareketi, sayım, fire, satın alma (`InventoryAdjustmentService`, `StockMovementService`, `WasteRecordingService`, `PurchasingService`) `CanConvert` ile Count çiftlerini 1:1 kabul ediyor: plan kapsam dışı (ayrı görev).
- Kayıt zamanı kontrolü (`RecipeLifecycleService.HasConversionRule`) DB'deki kural metinlerini karşılaştırır; eşanlam üzerinden kayıtlı kuralı görmez (yalnız reddeder, güvenli yön).
- Kanıt: `diff.patch` ve `RESULT.md` görev kapanışından önce üretildi; `REVIEWS.md` inceleme sonuçlarını içerir.

## Son durum (kapanış)

- Durum: **Blocked**. Done kapısı geçilmedi: iki tur inceleme, ikisi de FAIL (`REVIEWS.md`).
- Açık surface gap: `src/Modules/Recipes/Versioning/RecipeLifecycleService.cs` alias-anahtarlı birim kurallarını görmüyor (kayıt anı ile çalışma zamanı ayrışıyor). Bu dosya Owned surface dışında; plan değişikliği gerekir.
- Son koşular (`final5-*.log`, `restored-*.log`): Measurements 44/44, Production 14/14, CostSnapshots 16/16, Versioning 40/40, Host Errors 236/236, TableDraft 92/92 (57+14+21), Host Recipes 24/24, Host Production 4/4, QR 6/6, ApiConventions 17/17, Architecture 31/31.
- Mutasyon (`mutation5-*.log`): M1-M6 kırmızı; her biri cp ile geri alındı, `cmp` doğrulandı.
- Migrate: `green-migrate.log`, boş geçici veritabanı `alkaros_mig_1256` exit 0 (drop, güvenlik freni nedeniyle yapılmadı; el ile silinmesi gerekir).
- Tam TableDraft sınıfı tek koşuda iki kez test host kilitlendi; üç ad grubunda geçti. Kök neden doğrulanmadı.
- Kalan açıklar: REVIEWS.md içinde listelenmiştir.
