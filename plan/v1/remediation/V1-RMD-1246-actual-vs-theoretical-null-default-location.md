# V1-RMD-1246 - Fark raporunda NULL varsayılan lokasyonlu teorik tüketim sayım lokasyonuna bağlanır

- Task ID: V1-RMD-1246
- Status: Blocked
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

V1-RMD-1244 yerine (CTO kararı, 2026-12-03). Fark raporu (`GetActualVsTheoreticalReportAsync`) teorik tüketimi yalnız
`stock_item_id` ile gruplar ve aynı toplamı kalemin sayıldığı her (kalem, lokasyon) satırına yazar; kalem iki lokasyonda
sayılmışsa teorik tüketim iki kez raporlanır. Karar kuralı: teorik tüketim `inventory.stock_items.default_location_id`
doluysa o lokasyona yazılır. NULL ise: kalem tam bir lokasyonda sayılıyorsa o lokasyona yazılır; birden çok lokasyonda
sayılıyorsa kalemin bütün satırları rapor dışı bırakılır ve bu sayı yeni `ExcludedForAmbiguousLocationCount` alanıyla
Türkçe nedenle gösterilir. Hiçbir durumda aynı teorik tüketim iki satıra yazılmaz.

Kod kanıtı (bu görev açılmadan okundu):

- Gerçek sipariş tüketimi `src/Host/Experience/Orders/OrderStockConsumption/OrderStockConsumptionService.cs` satır 174-175 ve
  437-438: kalemin `DefaultLocationId` değeri NULL ise `StockItemHasNoDefaultLocationException` fırlatılır; istisna bu serviste
  yakalanmaz, transaction geri alınır. Yani ürün eşlemesindeki NULL varsayılan lokasyonlu kalem siparişi durdurur (mevcut
  davranış; bu görevde değişmez).
- Reçete malzemesinin teorik kaydı (`RecordTheoreticalConsumptionAsync`, aynı dosya 309-358) lokasyon taşımaz ve gerçek
  hareket üretmez; lokasyon yalnız `inventory.stock_items.default_location_id` ve sayım kayıtlarından türetilir.
- Açılış sayım kuralı (`counted_at <= @from`) ve `(from, to]` pencere değişmez.

## Owned surface

- `plan/v1/remediation/V1-RMD-1246-actual-vs-theoretical-null-default-location.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1246/**`
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/Modules/Reporting/MenuInventory/PostgresMenuInventoryReportingService.cs (V1-RMD-420, V11-RPT-003, V1-RMD-1239, V1-RMD-1241, V1-RMD-1243 sahipliğinde; yalnız `GetActualVsTheoreticalReportAsync` ve yeni sayaç doldurması)
  - src/Modules/Reporting/MenuInventory/ReportingModels.cs (V1-RMD-1241 ve ilgili rapor görevleri sahipliğinde; yalnız `ActualVsTheoreticalReport` kaydı)
  - tests/Modules/Reporting/MenuInventory/MenuInventoryReportingDatabaseTests.cs (V1-RMD-420, V1-RMD-1239 sahipliğinde; yalnız aşağıdaki test metotları)
  - tests/Host/Experience/InventoryReporting/InventoryReportingHttpTests.cs (V11-RPT-003 sahipliğinde; yalnız yeni alanın sözleşme testi)
  - src/Clients/PosTerminal/src/features/management-stock/models.ts (V1-RMD-501 sahipliğinde; yalnız rapor tipi)
  - src/Clients/PosTerminal/src/features/management-stock/StockSection.tsx (V1-RMD-501, V1-RMD-1241, V1-RMD-1243 sahipliğinde; yalnız dışlanma ipucu)
  - src/Clients/PosTerminal/src/features/management-stock/StockSection.test.tsx (V1-RMD-501 sahipliğinde; yalnız dışlanma ipucu testi)
  - src/Clients/PosTerminal/src/businessDayDefaults.test.tsx (V1-RMD-827 sahipliğinde; yalnız rapor fixture'ına yeni alan)

Tüketici taraması: `GetActualVsTheoreticalReportAsync` çağıranları `src/Host/Experience/InventoryReporting/InventoryReportingEndpoints.cs`
(JSON geçişi, değişmez) ve `src/Modules/Reporting/ReportingModule.cs`. Public method imzası değişmez. Migration, csproj,
lock dosyası ve constructor değişmez. Client türü `models.ts` içindeki `excludedForMissingCountsCount` yanına aynı yapıda
`excludedForAmbiguousLocationCount` alanı eklenir.

## In scope

1. Kırmızı testler (düzeltme öncesi başarısız, `evidence/V1-RMD-1246/red.log`), `MenuInventoryReportingDatabaseTests` içinde:
   - `ActualVsTheoreticalReportAttributesTheoreticalUsageOnlyToTheDefaultLocation`: default L1, L1 ve L2'de sayım, dönemde
     65 kg teorik tüketim. Beklenen: L1 satırı 65, L2 satırı 0.
   - `ActualVsTheoreticalReportAttributesNullDefaultToTheSingleCountedLocation`: default NULL, yalnız L1'de sayım; beklenen
     L1 satırı 65.
   - `ActualVsTheoreticalReportExcludesNullDefaultCountedAtSeveralLocations`: default NULL, L1 ve L2'de sayım; beklenen
     satır yok, `ExcludedForAmbiguousLocationCount` iki satır için 2.
   - `ActualVsTheoreticalReportExcludesNullDefaultAmbiguousItemEvenWhenFilteredToOneLocation`: aynı kalem, `LocationId = L1`
     filtresiyle; beklenen satır yok (filtre yüzünden tek lokasyon görünmemeli).
   - İki mevcut test (`ActualVsTheoreticalReportComputesVarianceForAFullyCoveredItem`,
     `ActualVsTheoreticalReportDoesNotCountAVoidedItemWhoseStockWasGivenBack`) düzeltmeden sonra kırılırsa yalnız kurulumları
     (default lokasyon ya da tek sayım) düzeltilir; beklenen değerler değişmez.
2. Düzeltme, `PostgresMenuInventoryReportingService.cs`:
   - `counted_locations` CTE: `stock_item_id`, `COUNT(DISTINCT stock_location_id)` ve tek lokasyon; filtre `counted_at <= @to`,
     `@locId` filtresi YOK (aday çiftleri filtrelenir, ama belirsizlik tüm sayımlara göre hesaplanır).
   - Teorik alt sorgusu: `COALESCE(si_t.default_location_id, CASE WHEN cl.location_count = 1 THEN cl.only_location_id END)`
     ile gruplanır; dış eşleşme hem `stock_item_id` hem `stock_location_id` ile yapılır. Reversal (`NOT EXISTS`) filtresi aynen kalır.
   - Aday satırlarda `si.default_location_id IS NULL AND cl.location_count > 1` bayrağı; C# döngüsünde bayraklı satır
     `ExcludedForAmbiguousLocationCount` sayacına eklenir ve `items` listesine girmez. Bu kontrol açılış/kapanış NULL kontrolünden önce yapılır.
3. Sayaç: `ReportingModels.cs` içindeki `ActualVsTheoreticalReport` kaydına `int ExcludedForAmbiguousLocationCount` eklenir,
   XML doc satırıyla açıklanır (`(stock item, location)` çiftleri, NULL varsayılan ve birden çok sayılan lokasyon).
4. Client: `models.ts` tip alanı; `StockSection.tsx` içinde sayaç > 0 ise ayrı Türkçe ipucu:
   "Varsayılan lokasyonu olmayan ve birden çok lokasyonda sayılan {n} kalem satırı, teorik tüketimin hangi lokasyona
   yazılacağı belirlenemediği için rapor dışı bırakıldı." Metin `strings.ts` veya bileşendeki mevcut Türkçe sözlükten gelir.
   `businessDayDefaults.test.tsx` fixture'ına alan eklenir.
5. Yeşil: `tests/Modules/Reporting/MenuInventory` ve `tests/Host/Experience/InventoryReporting` projeleri tamamı exit 0;
   `src/features/management-stock` ve `businessDayDefaults` vitest dosyaları; `oxlint --max-warnings=0`; `tsc --noEmit`;
   `node tools/client-build-gate/clientBuildGate.js --base <görev başlangıç commit'i>` exit 0.
6. Mutasyon (cp yedeği, geri alma, cmp; en az 3, her biri kırmızı testi kırmızı bırakmalı):
   - M1: dış eşleşmeden `stock_location_id` koşulu kaldırılır.
   - M2: belirsizlik `counted_locations` yerine `@locId` filtreli aday çiftlerinden hesaplanır.
   - M3: NULL varsayılan ve birden çok sayılan kalem dışlanmak yerine ilk sayılan lokasyona yazılır.
7. Kanıt: `evidence/V1-RMD-1246/` altında kırmızı, yeşil, mutasyon, diff, allowlist, client build gate, plan-audit ve
   consistency-audit çıktıları.

## Out of scope

- Açılış sayım kuralı, kapanış sayım alt sorgusu, üretim (`production`) CTE'si ve `candidate_pairs` kuralı.
- Varsayılan lokasyonda hiç sayımı olmayan kalemin teorik tüketimi: mevcut davranış korunur (teorik kayıt hiçbir satırda
  görünmez). Bu ayrı bir ürün kararıdır.
- Üretim partisi tüketimi (`ProductionStockEffectService`): lokasyonu `SourceLocationId` alır, `default_location_id` değil.
  CTO kararı yalnız teorik tüketimi kapsar; üretim tüketimi için karar ayrıca alınmalıdır.
- Sipariş tüketiminde NULL varsayılan lokasyonun siparişi durdurması (mevcut davranış, `StockItemHasNoDefaultLocationException`).
- Kalemin dönem içinde `default_location_id` değişmesinin tarihsel izlenmesi.
- Yeni şema, yeni kolon, yeni lokasyon tablosu, istemci dışı sözleşme değişikliği.

## Dependencies

- V1-RMD-420
- V1-RMD-1239
- V1-RMD-1243

## Blocker

- Plan kusuru: kapsam V1-RMD-1250 ile değiştirildi (CTO kararı 2026-12-03; `strings.ts` ve istemci testleri
  kapsama alındı; sayaç kalem sayısına çevrildi). Bu görev kapatılmaz; kanıt `evidence/V1-RMD-1250/` altında izlenir.
- Önceki blocker (tarihçe): kapsam eksiği: `src/Clients/PosTerminal/src/strings.ts` (paylaşılan Türkçe sözlük, `managementText.stock`) bu görevin
  Owned surface listesinde yok. Yeni UI metni (`excludedAmbiguousLocation`) yalnız oraya yazılabilir; kapsam bekçisi
  yazmayı reddetti. Satır içi Türkçe metin `features/management-stock` için kullanılmaz.
- Arka uç kısmı yeşil: `evidence/V1-RMD-1246/red.log`, `green-menuinventory.log`, `green-host-reporting.log`.
  Arka uç değişikliği ayrı tutuldu; UI kısmı ve client kapıları çalıştırılmadı.
- Görev ancak Semih `strings.ts` dosyasının bu görevin sınırlı ekine eklenmesine karar verirse açılır (ayrı plan commit'i);
  UI ipucunun kapsamdan çıkarılması kararı da bu görevi ancak yeni plan ile yeniden açar.

## Acceptance evidence

1. Kırmızı: yeni test metotları düzeltme öncesi başarısız (`evidence/V1-RMD-1246/red.log`).
2. Yeşil: iki .NET test projesi ve client kapıları exit code 0 (`evidence/V1-RMD-1246/green-*.log`).
3. M1-M3 kırmızı; cp yedeği ve cmp ile geri alındı (`evidence/V1-RMD-1246/mutation-*.log`).
4. Allowlist diff, `plan_audit_tool.py validate` ve `consistency_audit.py` temiz; `evidence/V1-RMD-1246/REVIEWS.md` içinde
   iki bağımsız salt okunur qa incelemesi (`qa-veritabani`, `qa-backend`).
5. Elle senaryo: stok kalemi A'nın varsayılan lokasyonu boş; A Mutfak ve Bar'da sayılır. Dönemde 65 kg teorik tüketim
   kaydı oluşur. Fark raporunda A satırları yerine "rapor dışı" sayacı ve Türkçe ipucu görünür. Varsayılan lokasyon
   Mutfak yapıldığında Mutfak satırında 65 kg teorik tüketim görünür, Bar satırında 0 görünür.

## Handoff

- None
