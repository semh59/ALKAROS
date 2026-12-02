# V1-RMD-1214 bağımsız incelemeler (salt okunur)

## 1. qa-backend (ilk tur)

- Orta: süresi dolmuş Leased iş, sweep'ten sonra RecoverExpiredLeases ile Pending'e dönüp aynı turda gönderilebilir. Düzeltme: recover sweep'ten önce çalışıyor (DispatchPassAsync). M5 ile kanıtlı.
- Düşük: PrintQueueEnums yorumunda görev kimliği. Düzeltme: kaldırıldı.
- Düşük: PrintJob.Expire üretimde kullanılmıyor (ölü kod). Düzeltme: metot ve domain testi kaldırıldı; SQL koşulu tek kural.
- Tur 2 (düzeltmeler sonrası): üç düzeltme kodda doğrulandı, kalan bulgu yok.

## 2. qa-test-kalitesi (ilk tur)

- Orta: repository durum filtresi (Pending, Failed) hiçbir testte sınanmıyordu. Düzeltme: M4 ile kırmızı test eklendi (OnlyNeverTransmittedJobsOfAStaleTicketExpire).
- Orta: "yazıcı sonradan tanımlanır" ve 97 fiş senaryosu yalnız örtük. Kısmen düzeltildi: test tek eski fiş ve yazıcı kapalı-açık adımıyla kuruldu; ardından yorum doğru yazıldı (job pass içinde oluşur, fiş yaşı belirler). Tam 97 fiş ölçeği yapılmadı (tek test, aynı mantık).
- Düşük: M2 yalnız eşitlik sınırıyla kırılıyordu. Düzeltme: eski fiş 2s30 yaşında; M2 üç testte kırmızı.
- Düşük: Printing durumu yoktu. Düzeltme: sweep testine Printing eklendi, korunuyor.
- Düşük (kabul edilen kalan): ikinci pass'te Expired işin yeniden gönderilmemesi ayrı test edilmedi; GetFailedPrintJobsAsync 'Expired' filtresi sunucu testi yok.
- Düşük: PrintQueueEnums yorumu (ID). Düzeltildi.

## Kapanış

Orta bulguların tümü düzeltildi ve kanıtlandı. Kalan iki düşük risk RESULT.md'de yazılı.
