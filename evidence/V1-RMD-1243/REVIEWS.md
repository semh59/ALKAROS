# V1-RMD-1243 incelemeler (salt okunur qa-* denetçileri)

## qa-frontend (kod: f4fe1abf7 + ilk düzeltme)

1. Orta, düzeltildi: boş tarihte `getVariance` senkron `RangeError` fırlatıyor, `StockSection` yükleme effect'inde yakalanmadan ekranı düşürebiliyordu. Karar: `getVariance` `async` yapıldı, test eklendi (önce kırmızı `red-empty-date.txt`, sonra yeşil).
2. Düşük, düzeltildi: `mappingBase =(` boşluk bozulması. Diff'te görevle ilgisiz satır temizlendi.
3. Düşük, kabul: `06:00 +03:00` sabiti `format.ts` sabitleriyle ayrı kopya. `format.ts` sabitleri dışa açılmadığı için bu görevde değiştirilmedi.
4. Temiz: 06:00 +03:00 = 03:00Z; pencere `BusinessDayWindow.Of` ile aynı; yeni UI metni yok.

## qa-uctan-uca-akis (son düzeltme sonrası kod)

- Temiz: ardışık iş günleri `(D 06:00, D+1 06:00]` ile boşluksuz ve çakışmasız bölünüyor; `getVariance` yalnız `StockSection` tarafından çağrılıyor; sunucu, mutfak, kanal ve gün sonu akışları değişmedi.
- Kapanış eksikleri giderildi: `diff.patch`, `sha256.txt` ve kanıtlar son koda göre yenilendi.
- Kapsam dışı (önceden var, bu görevde düzeltilmedi, residual): (a) teorik tüketim iki lokasyonlu kalemde iki satıra tam yazılıyor (`PostgresMenuInventoryReportingService.cs` ~549-550); (b) açılış sayımı `counted_at <= from` ile diğer kalemler pencere toplamı arasında tutarsızlık (`~508,514`); (c) tarih formu yalnız başarılı panelde görünüyor. (a) ve (b) ayrı görev konusu; Semih'e ayrıca bildirilmeli.
- Düşük, kabul: sunucu `(from, to]`, `BusinessDayWindow` `[start, end)`; fark yalnız tam 06:00:00,000000 anında.
