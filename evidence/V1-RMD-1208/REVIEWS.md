# V1-RMD-1208 bağımsız incelemeler

1. qa-backend: bulgu yok. FormatLira yalnız 4 TENDER_OVER_ALLOCATION mesajında ve BillRefundedMessage'da kullanılıyor; diff 4 dosyada, kapsam taşması yok. Not (kapsam dışı): CustomerAccounts ve CreditTerms `TL` son ekli mesajları değişmedi (bilinen, karar bekliyor).
2. qa-test-kalitesi: kritik/yüksek bulgu yok. Düşük notlar, kabul edildi:
   - split-payment-failures testi sunucu metnini fikstür olarak besler; biçimi kilitleyen asıl test PaymentTenderHttpTests.cs:435.
   - Yalnız bir uç nokta (EFT eşzamanlı test) biçimi assert ediyor; diğer 3 çağrı noktası yalnız hata kodunu assert ediyor. Aynı yardımcı kullanıldığı için risk düşük.
   - Mutantlar tek testle (PaymentTender dll) koşuldu; CustomerDisplayStatementTests karşısında ayrıca mutant koşulmadı (27/27 yeşil).
   - PaymentTenderHttpTests:435 yalnız "₺40,00" içeriğini kontrol eder, tam cümleyi değil.
