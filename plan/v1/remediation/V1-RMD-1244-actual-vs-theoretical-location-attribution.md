# V1-RMD-1244 - Fark raporunda teorik tüketim iki lokasyonda çift sayılıyor

- Task ID: V1-RMD-1244
- Status: Blocked
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

Fark raporu (`GetActualVsTheoreticalReportAsync`) teorik tüketimi yalnız `stock_item_id` ile gruplar ve aynı toplamı,
kalemin sayıldığı her (kalem, lokasyon) satırına yazar. Kalem iki lokasyonda sayılmışsa teorik tüketim iki kez
raporlanır ve varyans yanlış çıkar. Düzeltme: teorik tüketim yalnız sistemin gerçek tüketimi yazdığı lokasyona
bağlanır.

Kod kanıtı (bu görev açılmadan okundu): `src/Host/Experience/Orders/OrderStockConsumption/OrderStockConsumptionService.cs`
satır 174-175 ve 437-438: gerçek `Consumption` hareketi her zaman kalemin `DefaultLocationId` değeriyle yazılır;
`recipe.theoretical_consumption_records` (migration 116) lokasyon taşımaz; reçete tabanlı teorik satırların gerçek
hareket karşılığı yoktur. Bu yüzden lokasyon yalnız `inventory.stock_items.default_location_id` üzerinden türetilebilir.
Açılış sayım kuralı (`counted_at <= @from`) doğrudur ve V1-RMD-1239 ile onaylanmıştır; değişmez.

## Owned surface

- `plan/v1/remediation/V1-RMD-1244-actual-vs-theoretical-location-attribution.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1244/**`
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/Modules/Reporting/MenuInventory/PostgresMenuInventoryReportingService.cs (V1-RMD-420 ve V11-RPT-003 sahipliğinde; yalnız `GetActualVsTheoreticalReportAsync` içindeki `theoretical` alt sorgusu ve onun dış eşleşmesi)
  - tests/Modules/Reporting/MenuInventory/MenuInventoryReportingDatabaseTests.cs (V1-RMD-420 sahipliğinde; yalnız yeni test metotları)

Tüketici taraması: `GetActualVsTheoreticalReportAsync` çağıranları `src/Host/Experience/InventoryReporting/InventoryReportingEndpoints.cs`
ve `src/Modules/Reporting/ReportingModule.cs`; testleri `tests/Host/Experience/InventoryReporting/InventoryReportingHttpTests.cs`.
Public imza değişmez; bu tüketiciler yalnız koşulur. Migration, csproj, lock dosyası, paket ve constructor değişmez.

## In scope

1. Kırmızı test (düzeltme öncesi başarısız): bir kalemin `default_location_id` değeri L1'dir; kalem L1 ve L2 lokasyonlarında
   dönem açılış ve kapanış sayımına sahiptir; dönemde 65 kg teorik tüketim kaydı vardır. Beklenen: L1 satırı
   `TheoreticalUsage = 65`, L2 satırı `TheoreticalUsage = 0`. Düzeltme öncesi L2 satırı da 65 alır.
2. Düzeltme: `theoretical` alt sorgusu `stock_items.default_location_id` ile birlikte gruplanır ve dış eşleşme hem
   `stock_item_id` hem `stock_location_id` ile yapılır. Reversal (iptal edilmiş kalem) filtresi aynen kalır.
3. Yeşil: `tests/Modules/Reporting/MenuInventory` projesi tamamı ve `tests/Host/Experience/InventoryReporting` projesi tamamı, exit code 0.
4. Mutasyon (cp yedeği, geri alma, cmp; en az 2):
   - M1: dış eşleşmeden `stock_location_id` koşulu kaldırılır → kırmızı test kırmızı kalır.
   - M2: `NOT EXISTS` reversal filtresi kaldırılır → mevcut iptal edilmiş kalem testi kırmızı olur.
5. Kanıt: `evidence/V1-RMD-1244/` altında kırmızı, yeşil, mutasyon, diff, allowlist, plan-audit ve consistency-audit çıktıları.

## Out of scope

- Açılış sayım kuralı, kapanış sayım alt sorgusu, üretim (`production`) CTE'si ve `candidate_pairs`.
- Kalemin dönem içinde `default_location_id` değişmesinin tarihsel izlenmesi (teorik kayıt lokasyon taşımaz; güncel varsayılan kullanılır).
- Yeni şema değişikliği, yeni kolon, yeni lokasyon tablosu.
- Kritik stok raporu ve istemci.

## Dependencies

- V1-RMD-420
- V1-RMD-1239

## Blocker

- Kırmızı test (`evidence/V1-RMD-1244/red.log`) ve düzeltme (`evidence/V1-RMD-1244/proposed-fix.patch`) hazır. Düzeltme
  sonrası iki mevcut test kırılıyor (`ActualVsTheoreticalReportComputesVarianceForAFullyCoveredItem`,
  `ActualVsTheoreticalReportDoesNotCountAVoidedItemWhoseStockWasGivenBack`); bu testlerin kalemleri `default_location_id`
  taşımıyor. `stock_items.default_location_id` NULL olabilir (domain `Guid?`, `ON DELETE SET NULL`) ve reçete malzemesinin
  teorik kaydı bu kontrol olmadan yazılır. Yani düzeltme, NULL lokasyonlu kalemin teorik tüketimini raporda sessizce düşürür.
- Ürün kararı gerekir: NULL varsayılan lokasyonlu teorik tüketim için (A) raporda hiç yer almaz, gerçek tüketim açıklanamayan
  fark olur; (B) eski davranış, sayıldığı her lokasyona yazılır (çift sayım yalnız bu durumda kalır); (C) tek sayılan
  lokasyona yazılır, birden çok sayım varsa dışlanır.
- Seçilen kural iki mevcut testin kurulumunu değiştirmeyi gerektirebilir; bu dosyanın sınırlı eki yalnız yeni test
  metotlarına izin verir. Bu yüzden görev ancak Semih kuralı seçtikten sonra yeni planla açılır; karar gelene kadar kod yazılmaz.
- Host `ALKAROS.Host.Experience.InventoryReporting.Tests` düzeltmeyle 10/10 geçiyor (`evidence/V1-RMD-1244/host-reporting-with-fix.log`).
- Açılış sayım kuralı (`counted_at <= @from`) değişmedi; V1-RMD-1239 ile doğrulanmış ve bu incelemede de doğru bulundu.

## Acceptance evidence

1. Kırmızı: yeni test düzeltme öncesi başarısız (`evidence/V1-RMD-1244/red.log`).
2. Yeşil: iki test projesi exit code 0 (`evidence/V1-RMD-1244/green-*.log`).
3. M1 ve M2 kırmızı; cp yedeği ve cmp ile geri alındı (`evidence/V1-RMD-1244/mutation-*.log`).
4. Allowlist diff, `plan_audit_tool.py validate` ve `consistency_audit.py` temiz; `evidence/V1-RMD-1244/REVIEWS.md` içinde iki bağımsız salt okunur qa incelemesi (`qa-veritabani`, `qa-backend`).
5. Elle senaryo: bir stok kalemi varsayılan lokasyonu Mutfak olarak tanımlanır, aynı kalem Bar'da da sayılır, bir sipariş
   tüketimi Mutfak'tan düşer; fark raporunda Bar satırının teorik tüketimi 0, Mutfak satırınki sipariş tüketimi kadar görünür.

## Handoff

- None
