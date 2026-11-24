# V1-RMD-1202 - Müşteri ekranı ödenmiş hesabın iadesinde "İade tamamlandı" yazar ve iade anında güncellenir

- Task ID: V1-RMD-1202
- Status: InProgress
- Assignee: claude-code-session_019vXeYZLNSUCBpqVmhFZUQZ
- Work type: implementation
- Surface state: Existing

## Goal

Kasiyer denemesi 19 (bulgu 2): sipariş ödenip sonra iade ile kapanınca müşteri ekranı "Teşekkür ederiz" ekranında 12 sn aynı kalır, "İade tamamlandı. X iade edildi." hiç görünmez. Üç kök neden: (1) ödenmiş sipariş ekranda `Completed` durumundadır ve `CustomerDisplayPaymentProgress.Apply` yalnız `Active` durumda iade metnine geçer (V1-RMD-1198 bu yüzden gerçek akışta görünmedi); (2) müşteri ekranı istemcisi boş ekranı (`Idle`) hep sabit "HOŞ GELDİNİZ" kartı olarak çizer, `snapshot.message` hiç gösterilmez (1198/1199 metni `Active` yolda bile görünmezdi); iptal/ret edilmiş siparişin boş ekranda taşıdığı "Siparişiniz işleniyor." metni de yanlıştır; (3) iade isteği, onayı ve elle tamamlanması müşteri ekranına yayın göndermez, ekran en geç 5 sn'lik yoklamayı bekler.

1. Bütün hesapları iptal olmuş, iade edilmiş `Completed` sipariş de `Active` gibi boş ekrana ve "İade tamamlandı. X iade edildi." iletisine döner; iadesiz iptalde ve masa siparişinin kasiyer okumasında davranış değişmez. İptal/ret edilmiş siparişin boş ekran iletisi "Sipariş iptal edildi." olur.
2. Müşteri ekranı, siparişi olan (`orderId` dolu) boş ekranda iletiyi 7 sn gösterir ("SİPARİŞ SONUCU"), sonra karşılama ekranına döner; siparişi olmayan boş ekran ve ekran yeniden yüklenince değişen ileti davranışı aynı kalır. İleti değişince 7 sn sayacı yeniden başlar (ödemeden 7 sn sonra gelen iade de görünür).
3. İade isteği (ödenek içinde tamamlanırsa), onayı ve elle tamamlanması ödeme gibi `PaymentChanged` yayınını gönderir (en iyi çabayla; başarısız yayın iadeyi bozmaz).

## Owned surface

- `evidence/V1-RMD-1202/**`
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - tests/Host/Experience/Billing/RefundDisplayPushHttpTests.cs
  - src/Host/DualScreen/CustomerDisplayPaymentProgress.cs
  - src/Host/DualScreen/DualScreenStore.Display.cs
  - src/Host/Experience/Billing/BillingSplitApplication.cs
  - src/Clients/PosTerminal/src/routes/CustomerDisplay.tsx
  - src/Clients/PosTerminal/src/routes/CustomerDisplay.test.tsx
  - tests/Host/MigrationComposition/DualScreen/CustomerDisplayStatementTests.cs
  - tests/Host/MigrationComposition/DualScreen/DualScreenStoreTests.cs
- Bu görev, başka bir task'ın owned surface alanını değiştiremez.

## In scope

1. Kırmızı test (Completed + iade ile iptal: boş ekran ve iade iletisi; iptal edilmiş siparişin iletisi; istemci: siparişli boş ekranda ileti 7 sn görünür, ödemeden 7 sn sonra gelen iade görünür, siparişsiz boş ekran karşılama kalır; iade isteği/onay/tamamlama yayını), düzeltme, mutasyon (`cp` + `cmp`)
2. İki bağımsız qa incelemesi
3. İlgili Host ve PosTerminal testleri, build ve istemci üretim derlemesi

## Out of scope

- Kasiyer ekranı; ekran yeniden yüklenince eski siparişin iletisini 7 sn göstermesi (siparişin tamamlanma zamanı müşteri ekranı sözleşmesinde yok)

## Dependencies

- V1-RMD-1199

## Acceptance evidence

1. Kırmızı, yeşil ve mutant çıktıları; sonuç gerekçesi
2. client-build-gate çıktısı exit code 0
3. İki ardışık bağımsız qa-* incelemesi

## Handoff

- None
