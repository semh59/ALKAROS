# V1-RMD-1243 - Stok fark raporu iş günü yerine UTC takvim gününü kullanıyor

- Task ID: V1-RMD-1243
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

Tek iş günü kuralı sunucuda `BusinessDayWindow` (06:00 Europe/Istanbul - ertesi gün 06:00) ve istemcide
`format.ts` içindedir; V1-RMD-827 bu kuralı kanal, fatura, marj, mutfak ve varsayılan tarih ekranlarına uyguladı.
Stok bölümünün fark raporu isteği (`stockApi.ts` `getVariance`) iş günü aralığını `T00:00:00Z` - `T23:59:59Z` UTC takvim
günü olarak gönderiyor. Sonuç: pencere başında önceki iş gününün son üç saati (İstanbul 03:00-06:00) dahil oluyor, sonunda
ise iş gününün son üç saati (İstanbul 03:00-06:00 ertesi gün, yani 23:59:59Z-03:00Z) dışarıda kalıyor. Düzeltme: istemci
tarih aralığını İstanbul 06:00 sınırlarına çevirir (`from` = gün 06:00 +03:00, `to` = son günün ertesi gün 06:00 +03:00).
Sunucu sözleşmesi (`from`/`to` DateTimeOffset) değişmez; sunucu `(from, to]` yarı açık pencere kullandığı için ardışık iş
günleri birbirini kapsamadan ve boşluk bırakmadan bölünür.

Kanıt (bu görev açılmadan okundu): `src/Clients/PosTerminal/src/features/management-stock/stockApi.ts:61`;
`src/Modules/Reporting/BusinessDayTotals/BusinessDayWindow.cs` (06:00 Istanbul); `src/Clients/PosTerminal/src/format.ts:30-46`
(`businessDayStartHour = 6`, sabit +03:00); `src/Modules/Reporting/MenuInventory/PostgresMenuInventoryReportingService.cs:482-540`
(`>from AND <=to` yarı açık pencere, aralık sınırları eşlenir).

## Owned surface

- `plan/v1/remediation/V1-RMD-1243-stock-variance-business-day-window.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1243/**`
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/Clients/PosTerminal/src/features/management-stock/stockApi.ts (V1-RMD-446 sahipliğinde; yalnız `getVariance`)
  - src/Clients/PosTerminal/src/features/management-stock/stockApi.test.ts (yeni dosya; V1-RMD-446 klasör sahipliğinde; yalnız `getVariance` URL testi)

Tüketici taraması: `getVariance` yalnız `StockSection.tsx` tarafından çağrılır (`StockSection.test.tsx` onu mock'lar). Sunucu,
migration, csproj, lock dosyası ve `format.ts` değişmez.

## In scope

1. Kırmızı test (düzeltme öncesi başarısız): `getVariance("2026-12-01", "2026-12-03")` istek URL'sindeki `from` değeri
   `2026-12-01T03:00:00.000Z` (İstanbul 06:00), `to` değeri `2026-12-04T03:00:00.000Z` (İstanbul 06:00, son iş gününün
   ertesi gün sınırı) olmalı; bugünkü kod `T00:00:00Z`/`T23:59:59Z` gönderir.
2. Düzeltme: `stockApi.ts` içinde iş günü sınırları İstanbul 06:00 instant'ına çevrilir (`Date.parse` + `toISOString`).
3. Yeşil: `src/features/management-stock` vitest dosyaları, `oxlint --max-warnings=0`, `tsc --noEmit`.
4. Client build gate: `node tools/client-build-gate/clientBuildGate.js --base <görev başlangıç commit'i>` exit 0.
5. Mutasyon (cp yedeği, geri alma, cmp; en az 2):
   - M1: eski UTC takvim gününe dönülür → kırmızı URL testi kırmızı kalır.
   - M2: `to` sınırı bir gün eksik (son iş gününün 06:00'ı) → kırmızı URL testi kırmızı kalır.
6. Kanıt: `evidence/V1-RMD-1243/` altında kırmızı, yeşil, mutasyon, diff, allowlist, client build gate, plan-audit ve
   consistency-audit çıktıları.

## Out of scope

- Sunucu `actual-vs-theoretical` endpoint'inin sözleşmesi, sorgu pencere semantiği (`> from`, `<= to`) ve test verisi.
- `businessDateRange`, `businessDayStart` ve diğer raporların davranışı.
- Stok bölümünün tarih seçici tasarımı.

## Dependencies

- V1-RMD-827

## Acceptance evidence

1. Kırmızı: URL testi düzeltme öncesi başarısız (`evidence/V1-RMD-1243/red.log`).
2. Yeşil: vitest, lint ve typecheck exit 0 (`evidence/V1-RMD-1243/green-*.txt`).
3. Client build gate exit 0 (`evidence/V1-RMD-1243/client-build-gate.txt`).
4. M1 ve M2 kırmızı; cp yedeği ve cmp ile geri alındı (`evidence/V1-RMD-1243/mutation-*.txt`).
5. Allowlist diff, `plan_audit_tool.py validate` ve `consistency_audit.py` temiz; `evidence/V1-RMD-1243/REVIEWS.md` içinde iki bağımsız salt okunur qa incelemesi (`qa-frontend`, `qa-uctan-uca-akis`).

## Handoff

- None
