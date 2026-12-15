# V1-RMD-1293 bağımsız incelemeler (commit 40c9b7c62)

## qa-backend (salt okunur)
Yüksek/kritik bulgu yok. Kontrol yalnız nakit yolunda; `PaymentRefunds.cs:510-512` kontrol, `RecordAsync` ve `AppendAsync` öncesinde; rollback tam (istisna commit öncesi); idempotency anahtarı `refund-<RequestId>` ile çakışma yok; eşzamanlılıkta `FOR UPDATE` kilidi ikinci iadeyi birinciden sonra görür.
- Orta (iş kuralı, karar gerekiyor): beklenen nakit yalnız o oturumun toplamı. Önceki vardiyadan gelen nakit bugünkü oturumda yoksa iade 409 döner. Kasiyer önce kasaya nakit girişi yapmalı. Bilinçli mi, doğrulanamadı.
- Düşük: ödenek yolunda 409 tüm işlemi geri alır; talep kaydı oluşmaz (aşağıdaki uctan uca bulgu 3 ile aynı).

## qa-uctan-uca-akis (salt okunur)
Akış doğru: onay rotası -> `PayOutCashAsync` -> kontrol -> rollback; talep `Requested`, ödeme `Approved`, hesap iptal yok, kasa defterinde iade satırı yok. 409 eşlemesi `BillingSplitApplication.cs:926` ve `ApiErrorCatalog.cs:749`. Test `ACashRefundThatWouldOverdrawTheDrawerIsRefusedAndNothingIsWritten` senaryoyu doğrular.
- Orta (açık, ürün kararı): PosTerminal `src/Clients/PosTerminal/src/features/billing/refundApi.ts:88-97` `CASH_OUT_EXCEEDS_DRAWER` kodunu tanımıyor; kullanıcı genel "Hesap veya iade isteği değişmiş" mesajını görür. Bu görevin yüzeyi dışında; ayrı görev gerekir.
- Orta (açık, ürün kararı): ödenek yolunda kasa yetmezse talep oluşmaz ve kasiyer 409 alır; talebin `Requested` kalıp müdüre düşmesi istenirse ayrı karar ve görev gerekir.
- Düşük (açık): eski kasiyer ekranları (`split-payment.js:206`, `cash-session.js:128`) "Çıkış tutarı kasadaki nakdi aşıyor." metnini gösteriyor; iade bağlamı yok.

Açık bulgular bu görevin kabul koşullarını karşılamıyor; yeni görevler olarak kaydedilir.
