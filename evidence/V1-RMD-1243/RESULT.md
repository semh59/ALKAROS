# V1-RMD-1243 sonuç

Doğrulama: tek iş günü kuralı 06:00 Europe/Istanbul (`BusinessDayWindow`, `format.ts`). Kanal, fatura, marj ve mutfak raporları bu kuralı kullanıyor (V1-RMD-827). Stok fark raporu isteği (`stockApi.ts` `getVariance`) UTC takvim günü gönderiyordu: başta önceki iş gününün son üç saati dahil, sonda iş gününün son üç saati dışarıda. Karar gerektirmeyen bir hata; F0140 yolu uygulanmadı.

Düzeltme (`src/Clients/PosTerminal/src/features/management-stock/stockApi.ts`):
- `from` = gün 06:00 +03:00, `to` = son günün ertesi gün 06:00 +03:00 (ISO UTC metni).
- `getVariance` `async` oldu: boş tarih senkron `RangeError` yerine reddedilen promise döner, panel hata durumunu gösterir (önceki düzeltmede ekran düşebiliyordu).
- Sunucu sözleşmesi ve `format.ts` değişmedi.

Kanıt (gerçek exit code):
- `red.log`: UTC URL testi kırmızı (`2026-12-01T00:00:00Z` beklenen `...T03:00:00.000Z`).
- `red-empty-date.txt`: boş tarih testi kırmızı (`RangeError: Invalid time value`).
- `green-vitest.txt`: `src/features/management-stock` 19/19, exit 0.
- `green-lint.txt`: oxlint `--max-warnings=0`, exit 0. `green-typecheck.txt`: tsc, exit 0.
- `client-build-gate.txt`: `clientBuildGate.js --base f4fe1abf7`, exit 0.
- `mutation-m1.txt`: UTC pencere geri alındı -> 2 test kırmızı; cp ile geri yüklendi, cmp aynı.
- `mutation-m2.txt`: bitiş bir iş günü kısa -> 1 test kırmızı; cp ile geri yüklendi, cmp aynı.
- `task-scope.txt`: OK, exit 0. `plan-audit.txt`, `consistency-audit.txt`: temiz.
- `diff.patch`, `sha256.txt`.

Kalan sınırlar (bu göreve ait değil):
- Sunucu SQL'i `(from, to]` kullanıyor; `BusinessDayWindow` `[start, end)`. Fark yalnız tam 06:00:00,000000 anındaki hareketlerde.
- Teorik tüketim `GROUP BY stock_item_id` ile iki lokasyonlu kalemde iki satıra da tam tutar yazıyor (`PostgresMenuInventoryReportingService.cs` ~549-550). Ayrı bir hata; görev açılmadı.
- Açılış sayımı `counted_at <= from`, diğer kalemler tüm pencere; kapanış ve açılış sayımı dönem sınırına göre karışabiliyor (`~508,514`). Ayrı hata; görev açılmadı.
- Tarih formu yalnız başarılı panelde görünüyor; boş tarih hata panelinde kullanıcı tarih düzeltemiyor (önceden de vardı).
- `06:00 +03:00` sabiti `format.ts` ile ayrı kopya.
