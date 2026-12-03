# V1-RMD-1241 - Fark raporu yüzde sütunu oran ölçeğinde gösterilir

- Task ID: V1-RMD-1241
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

Fark raporunun "Fark %" sütunu backend'in döndürdüğü oranı yüzde olarak göstermeyi bekler, ama oran olduğu gibi basılır: 0,25 (yani %25) ekranda "%0.25" olur. Kod kanıtı (bu görev açılmadan önce okundu):

- `src/Modules/Reporting/MenuInventory/PostgresMenuInventoryReportingService.cs:584` `variancePercentage = varianceQuantity / explainedUsage` hesaplar: ondalık oran, 100 ile çarpılmamış.
- `src/Modules/Reporting/MenuInventory/ReportingModels.cs:122-139` alanı "açıklanan kullanıma göre" ilişkili olarak tanımlar; testler oranı doğrular (`tests/Modules/Reporting/MenuInventory/MenuInventoryReportingDatabaseTests.cs:627`, `5m / 65m`).
- Host `src/Host/Experience/InventoryReporting/InventoryReportingEndpoints.cs:71-82` kaydı değiştirmeden döndürür; ölçek dönüşümü yoktur.
- İstemci `src/Clients/PosTerminal/src/features/management-stock/StockSection.tsx:139` `%${stat(row.variancePercentage)}` basar; `stat` yalnız biçimlendirir (`formatQuantity`).
- İstemci testi `StockSection.test.tsx` fixture'ında `variancePercentage: 25` kullanır; yanlış ölçek testte gizlenmiştir.

Karar: hata istemcidedir. Backend sözleşmesi oran olarak kalır (backend testleri ve `VariancePercentage` tanımı buna dayanır). İstemci oranı 100 ile çarpıp gösterir.

## Owned surface

- `evidence/V1-RMD-1241/**`
- `plan/v1/remediation/V1-RMD-1241-variance-report-percent-scale.md` (yalnız Status ve Assignee satırları)
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/Clients/PosTerminal/src/features/management-stock/StockSection.tsx (V1-RMD-501 sahipliğinde; yalnız fark tablosunun "Fark %" hücresi)
  - src/Clients/PosTerminal/src/features/management-stock/StockSection.test.tsx (V1-RMD-501 sahipliğinde; yalnız fark raporu fixture'ı ve yüzde testi)

Tüketici taraması: `variancePercentage` istemcide yalnız `models.ts`, `StockSection.tsx` ve bu testte geçer. Backend, migration, csproj ve lock dosyası değişmez.

## In scope

1. Kırmızı istemci testi (düzeltme öncesi başarısız olmalı): fixture `variancePercentage: 0.25` ile, yüzde hücresi tam olarak `%25` içerir.
2. Düzeltme `StockSection.tsx` içinde yalnız "Fark %" hücresi: oran 100 ile çarpılıp `formatQuantity` ile biçimlenir; `null` ise "—" kalır.
3. Yeşil: `src/features/management-stock` altındaki vitest dosyaları; `oxlint --max-warnings=0`; `tsc --noEmit`.
4. Client build gate: `node tools/client-build-gate/clientBuildGate.js --base <görev başlangıç commit'i>` exit code 0.
5. Mutasyon (cp yedeği, geri alma, cmp; en az 2):
   - M1: çarpma kaldırılır (ham oran basılır) → kırmızı test kırmızı kalır.
   - M2: `%` öneki kaldırılır → kırmızı test kırmızı kalır.
6. Kanıt: `evidence/V1-RMD-1241/` altında kırmızı, yeşil, mutasyon, diff, allowlist, client build gate, plan-audit ve consistency-audit çıktıları; SHA256 özeti.

## Out of scope

- Backend ölçek değişikliği, API şekli ve `VariancePercentage` tanımı.
- Diğer stok sütunları, kritik stok raporu ve ondalık biçimleme kuralları.
- Fark tablosunun yeniden tasarımı.

## Dependencies

- None

## Acceptance evidence

1. Kırmızı: yeni yüzde testi düzeltme öncesi başarısız (`evidence/V1-RMD-1241/red-client.txt`).
2. Yeşil: vitest, lint ve typecheck exit code 0 (`evidence/V1-RMD-1241/green-*.txt`).
3. Client build gate exit code 0 (`evidence/V1-RMD-1241/client-build-gate.txt`).
4. M1 ve M2 kırmızı; cp yedeği ve cmp ile geri alındı (`evidence/V1-RMD-1241/mutation-*.txt`).
5. Allowlist diff, `plan_audit_tool.py validate` ve `consistency_audit.py` temiz; `evidence/V1-RMD-1241/REVIEWS.md` içinde iki bağımsız salt okunur qa incelemesi (`qa-frontend`, `qa-backend`).

## Handoff

- None
