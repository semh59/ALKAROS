# V1-RMD-1250 - Fark raporunda teorik tüketim varsayılan veya tek sayım lokasyonuna bağlanır (V1-RMD-1246 yerine)

- Task ID: V1-RMD-1250
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

CTO kararı (2026-12-03), V1-RMD-1246 ve V1-RMD-1244 yerine. Fark raporu (`GetActualVsTheoreticalReportAsync`) teorik
tüketimi yalnız `stock_item_id` ile gruplar ve aynı toplamı kalemin sayıldığı her (kalem, lokasyon) satırına yazar.
Kural: teorik tüketim yalnız `recipe.theoretical_consumption_records` kayıtlarından gelir ve tek bir lokasyona yazılır.
Lokasyon sırası: `inventory.stock_items.default_location_id` doluysa o; NULL ise kalemin tam bir lokasyonda sayılması
durumunda o lokasyon. Bunların hiçbiri belirlenemiyorsa teorik tüketim hiçbir satıra yazılmaz ve kalem rapor dışı
sayılır; sayı kalem bazındadır (`(stock item, location)` satırı değil) ve Türkçe nedenle gösterilir.

Rapor dışı kalem iki durumdur:

1. Varsayılan lokasyonu yok ve birden çok lokasyonda sayılıyor (lokasyon belirlenemez).
2. Varsayılan lokasyonu var ama o lokasyonda dönem sonuna kadar sayımı yok ve dönemde teorik tüketimi var
   (tüketim sessizce kaybolmaz).

Kod kanıtı (bu görev açılmadan okundu):

- Gerçek sipariş tüketimi `src/Host/Experience/Orders/OrderStockConsumption/OrderStockConsumptionService.cs` satır 174-175 ve
  437-438: kalemin `DefaultLocationId` değeri NULL ise `StockItemHasNoDefaultLocationException` fırlatılır (mevcut davranış, bu
  görevde değişmez).
- Reçete malzemesinin teorik kaydı (`RecordTheoreticalConsumptionAsync`, aynı dosya 309-358) lokasyon taşımaz; lokasyon yalnız
  `inventory.stock_items.default_location_id` ve sayım kayıtlarından türetilir.
- Açılış sayım kuralı (`counted_at <= @from`) ve `(from, to]` pencere değişmez.
- Tüketici: `GetActualVsTheoreticalReportAsync` çağıranları `src/Host/Experience/InventoryReporting/InventoryReportingEndpoints.cs`
  (JSON geçişi, değişmez) ve `src/Modules/Reporting/ReportingModule.cs`. Public method imzası değişmez.

## Owned surface

- `plan/v1/remediation/V1-RMD-1250-actual-vs-theoretical-attribution-by-default-location.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1250/**`
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/Modules/Reporting/MenuInventory/PostgresMenuInventoryReportingService.cs (V1-RMD-420, V11-RPT-003, V1-RMD-1239, V1-RMD-1241, V1-RMD-1243 sahipliğinde; yalnız `GetActualVsTheoreticalReportAsync` ve sayaç doldurması)
  - src/Modules/Reporting/MenuInventory/ReportingModels.cs (V1-RMD-1241 ve ilgili rapor görevleri sahipliğinde; yalnız `ActualVsTheoreticalReport` kaydı)
  - tests/Modules/Reporting/MenuInventory/MenuInventoryReportingDatabaseTests.cs (V1-RMD-420, V1-RMD-1239 sahipliğinde; yalnız aşağıdaki test metotları, test verisi tarihleri ve yardımcılar)
  - tests/Host/Experience/InventoryReporting/InventoryReportingHttpTests.cs (V11-RPT-003 sahipliğinde; yalnız yeni alanın sözleşme testi)
  - src/Clients/PosTerminal/src/features/management-stock/models.ts (V1-RMD-501 sahipliğinde; yalnız rapor tipi)
  - src/Clients/PosTerminal/src/features/management-stock/StockSection.tsx (V1-RMD-501, V1-RMD-1241, V1-RMD-1243 sahipliğinde; yalnız dışlanma ipucu)
  - src/Clients/PosTerminal/src/features/management-stock/StockSection.test.tsx (V1-RMD-501 sahipliğinde; yalnız dışlanma ipucu testi)
  - src/Clients/PosTerminal/src/businessDayDefaults.test.tsx (V1-RMD-827 sahipliğinde; yalnız rapor fixture'ına yeni alan)
  - src/Clients/PosTerminal/src/strings.ts (paylaşılan Türkçe sözlük; yalnız `managementText.stock` altına yeni metin)

Migration, csproj, lock dosyası ve constructor değişmez. Yeni dosya eklenmez.

## In scope

1. Kırmızı testler (düzeltme öncesi başarısız, `evidence/V1-RMD-1250/red.log`), `MenuInventoryReportingDatabaseTests` içinde:
   - `ActualVsTheoreticalReportAttributesTheoreticalUsageOnlyToTheDefaultLocation`: default L1, L1 ve L2'de sayım, dönemde
     65 kg teorik tüketim. Beklenen: L1 satırı 65, L2 satırı 0.
   - `ActualVsTheoreticalReportAttributesNullDefaultToTheSingleCountedLocation`: default NULL, yalnız L1'de sayım; beklenen
     L1 satırı 65, sayaç 0.
   - `ActualVsTheoreticalReportExcludesNullDefaultItemCountedAtSeveralLocations`: default NULL, L1 ve L2'de sayım, 65 kg tüketim;
     beklenen satır yok, sayaç 1 (kalem sayısı, satır sayısı değil).
   - `ActualVsTheoreticalReportExcludesNullDefaultItemEvenWhenFilteredToOneLocation`: aynı kalem, `LocationId = L1` filtresiyle;
     beklenen satır yok, sayaç 1.
   - `ActualVsTheoreticalReportExcludesItemWhoseDefaultLocationHasNoCount`: default L1, yalnız L2'de sayım, 65 kg tüketim;
     beklenen satır yok (L2 satırında 0 teorik görünmez), sayaç 1.
   - Rastgele iş günü tarihi (yaklaşık satır 1061, `Random.Shared.Next(-500, 500)`) sabit bir tarihle değiştirilir;
     test sonucu çalıştırma zamanına bağlı olmaz.
   - Mevcut iki test (`ActualVsTheoreticalReportComputesVarianceForAFullyCoveredItem`,
     `ActualVsTheoreticalReportDoesNotCountAVoidedItemWhoseStockWasGivenBack`) kırılırsa yalnız kurulumları düzeltilir;
     beklenen değerler değişmez.
2. Düzeltme, `PostgresMenuInventoryReportingService.cs`:
   - `counted_locations` CTE: `stock_item_id`, `COUNT(DISTINCT stock_location_id)` ve tek lokasyon; `counted_at <= @to`;
     `@locId` filtresi YOK.
   - Teorik alt sorgusu: `COALESCE(si_t.default_location_id, CASE WHEN cl.location_count = 1 THEN cl.only_location_id END)`
     ile gruplanır; dış eşleşme hem `stock_item_id` hem `stock_location_id` ile yapılır. Reversal (`NOT EXISTS`) filtresi aynen kalır.
   - Belirsiz kalem kümesi (`@locId`'den bağımsız): (a) `default_location_id IS NULL AND location_count > 1`; (b) dönemde
     reversal dışı teorik tüketimi olan ve varsayılan lokasyonunda `counted_at <= @to` sayımı olmayan kalem. Bu kalemlerin
     satırları döngüde atlanır ve sayaç kalem sayısıdır (`COUNT(DISTINCT stock_item_id)`).
   - Sayaç, mevcut satır döngüsündeki `ExcludedForMissingCountsCount` mantığından önce hesaplanır; bu iki sayaç çakışmaz.
3. Sayaç: `ReportingModels.cs` içindeki `ActualVsTheoreticalReport` kaydına `int ExcludedForAmbiguousLocationCount` eklenir,
   XML doc satırıyla açıklanır (kalem sayısı; iki durum; sayaç `@locId` filtresinden bağımsızdır).
4. Client: `models.ts` tip alanı; `StockSection.tsx` içinde sayaç > 0 ise ayrı Türkçe ipucu. Metin `strings.ts`
   `managementText.stock` altında: "Teorik tüketimi bir lokasyona bağlanamayan {n} kalem rapor dışı bırakıldı: varsayılan
   lokasyonu yok ve birden çok lokasyonda sayılıyor ya da varsayılan lokasyonunda sayımı yok." `businessDayDefaults.test.tsx`
   fixture'ına alan eklenir.
5. Yeşil: `tests/Modules/Reporting/MenuInventory` ve `tests/Host/Experience/InventoryReporting` projeleri exit 0;
   `src/features/management-stock` ve `businessDayDefaults` vitest dosyaları; `oxlint --max-warnings=0`; `tsc --noEmit`;
   `node tools/client-build-gate/clientBuildGate.js --base <görev başlangıç commit'i>` exit 0.
6. Mutasyon (cp yedeği, geri alma, cmp; en az 3, her biri kırmızı testi kırmızı bırakmalı):
   - M1: dış eşleşmeden `stock_location_id` koşulu kaldırılır.
   - M2: belirsizlik `counted_locations` yerine `@locId` filtreli aday çiftlerinden hesaplanır.
   - M3: NULL varsayılan ve birden çok sayılan kalem dışlanmak yerine ilk sayılan lokasyona yazılır.
   - M4: sayaç satır sayısına döner (`(item, location)` başına artar).
7. Kanıt: `evidence/V1-RMD-1250/` altında kırmızı, yeşil, mutasyon, diff, client build gate, plan-audit ve
   consistency-audit çıktıları.

## Out of scope

- Açılış sayım kuralı, kapanış sayım alt sorgusu, üretim (`production`) CTE'si ve `candidate_pairs` kuralı.
- Üretim partisi tüketimi (`ProductionStockEffectService`): lokasyonu `SourceLocationId` alır; CTO kararı yalnız teorik tüketimi kapsar.
- Sipariş tüketiminde NULL varsayılan lokasyonun siparişi durdurması (mevcut davranış, `StockItemHasNoDefaultLocationException`).
  Stok satışının varsayılan lokasyon eksikliği istisnası bu görevin dışındadır.
- Kalemin dönem içinde `default_location_id` değişmesinin tarihsel izlenmesi.
- Yeni şema, yeni kolon, yeni lokasyon tablosu, istemci dışı sözleşme değişikliği.

## Dependencies

- V1-RMD-420
- V1-RMD-1239
- V1-RMD-1243

## Acceptance evidence

1. Kırmızı: yeni test metotları düzeltme öncesi başarısız (`evidence/V1-RMD-1250/red.log`).
2. Yeşil: iki .NET test projesi ve client kapıları exit code 0 (`evidence/V1-RMD-1250/green-*.log`).
3. M1-M4 kırmızı; cp yedeği ve cmp ile geri alındı (`evidence/V1-RMD-1250/mutation-*.log`).
4. Allowlist diff, `plan_audit_tool.py validate` ve `consistency_audit.py` temiz; `evidence/V1-RMD-1250/REVIEWS.md` içinde
   iki bağımsız salt okunur qa incelemesi (`qa-veritabani`, `qa-backend`).
5. Elle senaryo: stok kalemi A'nın varsayılan lokasyonu boş; A Mutfak ve Bar'da sayılır. Dönemde 65 kg teorik tüketim
   kaydı oluşur. Fark raporunda A satırları yerine "rapor dışı" sayacı ve Türkçe ipucu görünür. Varsayılan lokasyon
   Mutfak yapıldığında Mutfak satırında 65 kg teorik tüketim görünür, Bar satırında 0 görünür.

## Handoff

- None
