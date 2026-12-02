# V1-RMD-1226 bağımsız incelemeler

Her iki ajan salt okunur çalıştı; build/test koşmadı.

## qa-dokuman-bagimlilik (tur 1): PASS
- Belge satır 89 düzeltildi; docs/plan taramasında "₺ ? basar" iddiası kalmadı.
- Düşük, kapsam dışı bırakıldı: docs/operations/yazici-test-ortami.md:66 "₺ davranışı bilinen bir üründür" eski bir cümle; plan yalnız satır 89'un değişmesini istiyor.
- Düşük, kabul edilen sapma: plan gövdesi "hata metni Türkçe olur" diyor; kodda istisna metni İngilizce (AGENTS.md), istemciye giden metin ApiErrorCatalog üzerinden Türkçe. Plan gövdesi başladıktan sonra değiştirilemez.

## qa-test-kalitesi (tur 1): FAIL
- Adres istisna metni İngilizce (aynı sapma).
- Adres kuralını sınayan yeni test yok; plan kabulü Host adres testlerinin exit 0'ı (92/92).
- Tablo testi yalnız <= 42 kontrol ediyordu. Düzeltme: tam 42 (Be(LineWidth)). M1 bu hâlde de kırmızı.
- TL testi, ToPrintable ve hizalama mutasyonlarında kırmızı kalıyor (M1, M2).

## qa-test-kalitesi (tur 2): sonuç aşağıda
- Sonuç (tur 2): PASS. (a) tam 42 kontrolü kapandı; M1 ve M2 2'şer kırmızı; yeşil 88/88. (b) İstisna metni İngilizce kalır, istemciye Türkçe gider; plan metninden sapma kabul edildi ve kapanış raporunda belirtildi. (c) Loopback/ad kuralı için yeni test yok; plan kabulü Host testlerinin exit 0'ı (92/92) ile sağlandı, kalan risk olarak kaydedildi.
