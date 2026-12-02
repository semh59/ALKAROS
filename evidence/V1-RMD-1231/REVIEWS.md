# V1-RMD-1231 bağımsız incelemeler

Her ajan salt okunur çalıştı; build/test koşmadı, dosya yazmadı.

## Tur 1 (ilk sürüm: son satır kalanı yöntemi)
- qa-backend: FAIL. Bulgular: (1) Son satır kalanı, bedelsiz (0 tutarlı) son satırda ve yuvarlama taşmasında negatif net veya satır netinin artmasına yol açıyor; geçerli fatura reddediliyor (ör. 10, 10, 10, 0 ve indirim 1,00) ya da 0,01 maliyet yazılıyor. Giderildi: kümülatif yuvarlama. (2) Çarpma bölmeden önce yapıldığı için büyük tutarlarda taşma riski. Giderildi: oran önce hesaplanır. (3) Yorum ve plan metni eski yöntemi anlatıyor. Yorum düzeltildi; plan gövdesi değiştirilemediği için sapma RESULT.md'de kayıtlı. (4) Kalan riskler: masraf dışlaması, çift indirim doğrulaması, eski taslaklar, QNB atlama davranışı (kapsam dışı, RESULT.md'de).
- qa-test-kalitesi: FAIL. Bulgular: (1) Aynı son satır hatası (10, 10, 10, 0). Giderildi, yeni test eklendi. (2) Birim fiyat testi yoktu (miktar 1). Giderildi: UnitPriceFollowsTheAllocatedNetAndTheQuantity. (3) Satır içi indirimin belge indirimine karışmaması kilitli değildi. Giderildi: ALineLevelAllowanceIsNotCountedAsADocumentDiscount. (4) CreditNote yolu testsizdi. Giderildi. (5) ChargeIndicator "0"/"1" ve geçersiz değer, negatif ve iki ondalık üstü tutarlar test edilmiyordu. Giderildi. (6) Toplama ve sınır mutantları hayatta kalıyordu; yeni testlerle M1 (12 kırmızı) ve M2 (3 kırmızı) öldürüldü. (7) Plan örneği ile red kuralı çelişiyordu; RESULT.md'de kayıtlı.

## Tur 2 (son sürüm, aynı ajanlar)
- qa-backend: PASS. Önceki üç kod bulgusu kapandı (son satır, taşma, yorum). Kalan riskler kabul edilebilir residual: masraf, çift indirim doğrulaması, eski taslaklar, üç+ ondalıklı satırlarda uç durum.
- qa-test-kalitesi: PASS. Önceki bulgular kapandı; test boşlukları kapatıldı. Kalan not: kuruş altı satır netleriyle birleşen indirim reddedilebilir (uç durum, kabul edilebilir residual).
