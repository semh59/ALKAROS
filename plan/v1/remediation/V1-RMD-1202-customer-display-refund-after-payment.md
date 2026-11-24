# V1-RMD-1202 - Müşteri ekranı ödenmiş hesabın iadesinde "İade tamamlandı" yazar ve iade anında güncellenir

- Task ID: V1-RMD-1202
- Status: Planned
- Assignee: Unassigned
- Work type: implementation
- Surface state: Existing

## Goal

Kasiyer denemesi 19 (bulgu 2): sipariş ödenip sonra iade ile kapanınca müşteri ekranı "Teşekkür ederiz" ekranında 12 sn aynı kalır, "İade tamamlandı. X iade edildi." hiç görünmez. İki kök neden: (1) ödenmiş sipariş ekranda `Completed` durumundadır ve `CustomerDisplayPaymentProgress.Apply` yalnız `Active` durumda iade metnine geçer (V1-RMD-1198 bu yüzden gerçek akışta görünmedi); (2) iade isteği, onayı ve elle tamamlanması müşteri ekranına yayın göndermez, ekran en geç 5 sn'lik yoklamayı bekler.

1. Bütün hesapları iptal olmuş, iade edilmiş `Completed` sipariş: ekranın iletisi "İade tamamlandı. X iade edildi." olur ve ödenen toplam gizlenir; iadesiz iptalde ve masa siparişinin kasiyer okumasında davranış değişmez.
2. İade isteği (ödenek içinde tamamlanırsa), onayı ve elle tamamlanması ödeme gibi `PaymentChanged` yayınını gönderir (en iyi çabayla; başarısız yayın iadeyi bozmaz).

## Owned surface

- `evidence/V1-RMD-1202/**`
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - tests/Host/Experience/Billing/RefundDisplayPushHttpTests.cs
  - src/Host/DualScreen/CustomerDisplayPaymentProgress.cs
  - src/Host/Experience/Billing/BillingSplitApplication.cs
  - tests/Host/MigrationComposition/DualScreen/CustomerDisplayStatementTests.cs
- Bu görev, başka bir task'ın owned surface alanını değiştiremez.

## In scope

1. Kırmızı test (Completed + iade ile iptal: iade iletisi ve gizli ödenen toplam; iade isteği/onay/tamamlama yayını), düzeltme, mutasyon (`cp` + `cmp`)
2. İki bağımsız qa incelemesi
3. İlgili Host testleri ve build exit code 0

## Out of scope

- Müşteri ekranı istemcisi (`CustomerDisplay.tsx`); Idle ekranında ileti gösterimi; kasiyer ekranı

## Dependencies

- V1-RMD-1199

## Acceptance evidence

1. Kırmızı, yeşil ve mutant çıktıları; sonuç gerekçesi
2. İki ardışık bağımsız qa-* incelemesi

## Handoff

- None
