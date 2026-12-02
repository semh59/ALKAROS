# V1-RMD-1210 bağımsız QA incelemeleri (salt okunur)

## 1. qa-test-kalitesi: KABUL, bulgu yok

- Testler iade sınırını kilitliyor; hata kodları ve durum kodları assert ediliyor.
- Kuruş beklentisi (kart 33,34) ürün tasarımına uygun (`PaymentRefunds.cs` kuruş carry yorumu).
- Düşük notlar (uygulanmadı, davranışa etkisi yok):
  - `RoundedItemSharesOfASplitBillNeverRefundMoreThanThePaymentsHold` adı kuruş taşımasını tam anlatmıyor.
  - `AnItemRefundAboveWhatTheCashPaymentStillHoldsIsRefusedWithoutARequest` adındaki "still holds" ifadesi yanıltıcı.
  - Ikinci kart testinde ikinci istek sayısı assert edilmiyor (yalnız reversal toplamı).
  - Kuruş senaryosundaki yorum dilbilgisi hatalı; seed bloğu `SeedSoupAndBurgerBillAsync` ile tekrar ediyor.
- Neden uygulanmadı: değişiklik kodu değiştirir, yeşil/mutasyon kanıtı yeniden üretilmesi gerekir. Kozmetik olduğu için kapsam dışı bırakıldı.
- M2 (`amount <= 0` ikinci guard) eşdeğer mutant olarak kabul edildi.

## 2. qa-backend: KABUL, bulgu yok

- Hata kodları (409, `REFUND_AMOUNT_EXCEEDS_PAYMENT`, `REFUND_ALREADY_REQUESTED`, `PAYMENT_NOT_REFUNDABLE`) `BillingSplitApplication.cs:950,951,957` ve `PaymentRefunds.cs` ile uyumlu.
- Unique indeks `uq_refund_requests_open_per_payment` (`183-refund-requests.up.sql:30-32`) 2a beklentisini destekliyor; 2b Refunded durumunda `PAYMENT_NOT_REFUNDABLE` çıkıyor.
- Kuruş senaryosu ürün hatası değil; carry 0,01 ikinci kalem iadesine taşınıyor, toplam 100,00.
- Düşük: test yorum dilbilgisi (davranış etkisi yok).
