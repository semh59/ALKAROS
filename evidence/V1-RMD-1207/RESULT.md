# V1-RMD-1207 sonuc
Kok neden: Yok — ürün hatası çıkmadı. Bölünmüş ödeme senaryosu (Çorba 60 + Hamburger 165 = 225; nakit 112,50 + kart 112,50 fişli) mevcut kodla beklendiği gibi çalışır: Çorba nakitten 60 iade; kart tam iadesi 112,50 (fişle Completed); kart üstünde kalem iadesi PAYMENT_NOT_REFUNDABLE (409); kalan Hamburger nakitten 52,50 ile sınırlanır ve fatura 225 ile kapanır.
Degisiklik: yalnız test. tests/Host/Experience/Billing/RefundAfterWholePaymentRefundHttpTests.cs — iki yeni test (ASplitBillRefunded..., AFullyRefundedCashPayment...) ve seed (SeedSoupAndBurgerBillAsync). Ürün kodu değişmedi.
Kanit: green.log (4/4 yeşil, son tekrar), mut-N1/N2/N3 (her biri 2 kırmızı: yeni senaryo testi + mevcut 1201 testi; ürün dosyası cp+cmp ile geri alındı), mutations.txt, diff.patch, REVIEWS.md.
Acik risk: Kalan tutarı aşan kalem isteğinin reddi ve kart üstüne çift tam iade bu senaryoda sınanmıyor (ayrı test gerekir). Elle gerçek kasiyer denemesi yapılmadı.
