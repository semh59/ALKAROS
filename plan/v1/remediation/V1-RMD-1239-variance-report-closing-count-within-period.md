# V1-RMD-1239 - Fark raporunun kapanış sayımı yalnız dönem içinden alınır (F0272)

- Task ID: V1-RMD-1239
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

Fark raporunda (actual-vs-theoretical) kapanış sayımı yalnız dönem içinde alınmış sayım olabilir: `from < counted_at <= to`. Dönemde sayım yoksa kapanış tanımsızdır ve kalem, eksik sayım için mevcut dışlama yolunda (`ExcludedForMissingCountsCount`) raporlanır.

Kod kanıtı (bu görev açılmadan önce okundu): `src/Modules/Reporting/MenuInventory/PostgresMenuInventoryReportingService.cs` kapanış `LEFT JOIN LATERAL` alt sorgusu `counted_at <= @to` ile en yakın sayımı alır ve alt sınır yoktur. Dönem öncesi tek sayım hem açılış hem kapanış olur; dönem içi fiş ve üretim çıktısı sahte varyans üretir. Eksik çift zaten C# döngüsünde dışlanır, ancak bu durumda çift eksik sayılmaz.

## Owned surface

- `evidence/V1-RMD-1239/**`
- `plan/v1/remediation/V1-RMD-1239-variance-report-closing-count-within-period.md` (yalnız Status ve Assignee satırları)
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/Modules/Reporting/MenuInventory/PostgresMenuInventoryReportingService.cs (V1-RMD-420 sahipliğinde; yalnız `GetActualVsTheoreticalReportAsync` içindeki kapanış sayımı alt sorgusu)
  - tests/Modules/Reporting/MenuInventory/MenuInventoryReportingDatabaseTests.cs (V1-RMD-420 sahipliğinde; yalnız yeni test metodu)

Tüketici taraması: `GetActualVsTheoreticalReportAsync` çağıranları `src/Host/Experience/InventoryReporting/InventoryReportingEndpoints.cs` ve `ReportingModule.cs`; testleri `tests/Host/Experience/InventoryReporting/InventoryReportingHttpTests.cs` ve `LowStockAlertHostedServiceTests.cs` (sahte servis). Bu testler yalnız koşulur, değişmez. Migration, csproj, lock dosyası ve paket değişmez.

## In scope

1. Kırmızı test (düzeltme öncesi başarısız olmalı): `MenuInventoryReportingDatabaseTests.cs` içinde bir kalem için yalnız dönem başlangıcından önce bir sayım (100) vardır, dönem içinde sayım yoktur. Beklenen: kalem `Items` içinde değildir ve `ExcludedForMissingCountsCount >= 1`.
2. Düzeltme: kapanış alt sorgusuna `AND c.counted_at > @from` eklenir. Dönem sınırı dışındaki kapanış sayımı alınmaz, kalem mevcut dışlama yoluna düşer.
3. Yeşil: `ALKAROS.Reporting.MenuInventory.Tests` içinde `ActualVsTheoretical` testleri; `ALKAROS.Host.Experience.InventoryReporting.Tests` tamamı; exit code 0.
4. Mutasyon (cp yedeği, geri alma, cmp; en az 2):
   - M1: kapanış alt sınırı (`counted_at > @from`) kaldırılır → kırmızı test kırmızı kalır.
   - M2: C# dışlama dalındaki `excluded++` kaldırılır → kırmızı testin `ExcludedForMissingCountsCount` assert'i kırmızı olur.
5. Kanıt: `evidence/V1-RMD-1239/` altında kırmızı, yeşil, mutasyon, diff, allowlist, plan-audit ve consistency-audit çıktıları; SHA256 özeti.

## Out of scope

- Açılış sayımı kuralı (`counted_at <= @from` zaten doğru).
- Aday çift sorgusu (`candidate_pairs`) ve kritik stok raporu.
- Dönemde birden fazla sayım varsa en son sayım seçimi (mevcut davranış korunur).
- İstemci, API şekli, yetki ve migration.

## Dependencies

- None

## Acceptance evidence

1. Kırmızı: yeni test düzeltme öncesi başarısız (`evidence/V1-RMD-1239/red-*.txt`).
2. Yeşil: iki test projesi exit code 0 (`evidence/V1-RMD-1239/green-*.txt`).
3. M1 ve M2 kırmızı; cp yedeği ve cmp ile geri alındı (`evidence/V1-RMD-1239/mutation-*.txt`).
4. Allowlist diff, `plan_audit_tool.py validate` ve `consistency_audit.py` temiz; iki bağımsız salt okunur qa incelemesi (`qa-backend`, `qa-veritabani`) `evidence/V1-RMD-1239/REVIEWS.md` içinde.

## Handoff

- None
