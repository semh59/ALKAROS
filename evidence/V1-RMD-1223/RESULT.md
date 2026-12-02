# V1-RMD-1223 sonuç

## Durum: KAPATILDI

- Değişiklik (test-only): `CashDrawerHttpTests.APrinterThatNeverAnswersHoldsTheCashPaymentForAboutASecondAtMost` adresi `192.0.2.1:9100` (halka açık) → `10.255.255.1:9100` (özel, yanıtsız varsayılır); gerekçe yorumu eklendi. Üretim kodu değişmedi (`git diff --name-only -- src` boş).
- Kırmızı: `red-cash-drawer-tests.txt` (V1-RMD-1221 sonunda aynı kod, eski adres): 34/35, kırmızı test bu.
- Yeşil: `green-cash-drawer-tests.txt`: CashDrawerHttpTests 35/35 (0 başarısız, süre 4 dk 48 sn). Yorum eklenmesinden sonra tek test yeniden koşuldu: `final-single-test.txt` 1/1 (derleme `final-build.txt` 0).
- Mutasyon (cp yedeği + cmp geri alma, tek test filtresi):
  - M1: `CashDrawerKick.cs` varsayılan zaman sınırı 1 sn → 3 sn: test kırmızı, süre 3,06 sn > 1,7 sn tavanı (`mut-M1-time-limit-3s-test.txt`). Dosya geri alındı.
  - M2: test adresi `8.8.8.8:9100`: test kırmızı, `drawerOpened` null (`mut-M2-public-address-test.txt`). Dosya geri alındı; son derleme `final-rebuild.txt` 0.
- Bağımsız incelemeler: `REVIEWS.md`.

## Kalan riskler (açıkça)

- 10.255.255.1 bazı yerel ağlarda gerçek bir cihaza ait olabilir. O durumda test kırmızı olur ve (9100 dinleniyorsa) 5 baytlık bir çekmece darbesi gider. Veri sızmaz. CI ağında bu adresin davranışı doğrulanmadı.
- Adres hemen "ulaşılamaz" dönerse zaman aşımı yolu sınanmaz, test yine yeşil geçer. Bu, planın "NeverAnswers" varsayımının doğal sınırıdır.
