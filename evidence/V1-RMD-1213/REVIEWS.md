# V1-RMD-1213 bağımsız incelemeler

## qa-dokuman-bagimlilik (salt okunur, 8 bulgu)
- Kod karşılığı doğrulananlar: profil ortam değişkeni, kod sayfası komutları, ₺ davranışı, adres kuralı, ayar metinleri, bağlantılar, owned surface.
- Düzeltildi: profil ilişkisi (mutfak yazıcı profili), Ascii karşılığı küçük harfle, "Rezervasyon" cümlesi silindi, IPv6 ve ana bilgisayar adı kuralı yazıldı, 5 sn/1 sn zaman farkı yazıldı, "Dört adımın" → "Yapılan adımların", n=2 yanıtsız durumu yazıldı.
- Kabul: REVIEWS.md bu dosya (plan koşulu 7).

## qa-entegrasyon-cihaz (salt okunur, 12 bulgu)
- Düzeltildi: ₺ satırı kaldırıldı; durum bit doğrulaması (0x93 maskesi) eklendi; n=2 yanıtsızsa "temiz" denmiyor; tüm ham değerler (n=1..4) yazılıyor; destroy → end; son satır 42 sütuna sığdırıldı; belgeye 58 mm ve tek bağlantı notu.
- Düzeltildi: test eksikliği; geçersiz bayt ve n=2 yanıtsız senaryoları testlendi (12/12).
- Kabul edilen (RESULT.md): yalnız Epson kod sayfası sınanır (Bixolon/Star belgede sınır olarak yazıldı); n=3/4 yorumsuz; yanıtsız yazıcı KALDI (karar, belgede açıklandı); tek bağlantı ve RST davranışı cihazda doğrulanacak; kalın/çift boyut ürün tarafından kullanılmıyor (belgede).
