# V1-RMD-1272 - Onaysız siparişten adisyon açılamaması: satır bazında kapanış teyidi (F0057)

- Task ID: V1-RMD-1272
- Status: Planned
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: validation
- Surface state: Existing

## Goal

V1-RMD-739 bulgusu F0057: garson onayı bekleyen (`PendingConfirmation`) bir siparişten adisyon
açılabiliyordu. Yeniden doğrulama (2026-12-08): V1-RMD-1230 (Done) bu açığı kapatmıştır.
`src/Host/Experience/Billing/BillingSplitStore.cs` içinde `CreateBillFromOrderAsync`
hem kilit öncesi hem kilit sonrası kontrolde `PendingConfirmation` durumunu reddeder
(satır 544 ve 568), ve `tests/Host/Experience/Billing/BillingSplitHttpTests.cs` içinde
`AnOrderAwaitingWaiterConfirmationGetsNoBill` testi bu yolu kapsar. Ancak kapanış kaydı
(`evidence/V1-RMD-739/classification/ANA_KAYITLAR.json`, F0057) hâlâ
`satir-bazli-kapanis-teyidi-gerekli` durumundadır. Bu görev yalnız satır bazında teyidi
yapar; kod değiştirmez.

## Owned surface

- `plan/v1/remediation/V1-RMD-1272-bill-from-unconfirmed-order-closure-confirmation.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1272/**`

## In scope

1. Kapanış kaydındaki her iki kontrol satırını (BillingSplitStore.cs 544 ve 568) ve testi
   (BillingSplitHttpTests.cs) satır numaralarıyla kanıtlamak.
2. Teyit için `ALKAROS.Host.Experience.Billing.Tests` projesinde mevcut
   `AnOrderAwaitingWaiterConfirmationGetsNoBill` testinin çalıştığını gerçek exit code ile kaydetmek.
3. Kapanış kaydının satır bazlı teyit durumunu `evidence/V1-RMD-1272/CLOSURE.md` içinde yazmak
   (kapanış kanıtı; kayıt dosyası değiştirilmez).

## Out of scope

- Kod ve test değişikliği yoktur; F0057 için yeni düzeltme planlanmaz.
- `Draft`, `Cancelled` ve `Rejected` davranışının yeniden tasarımı yoktur.
- Bu görev `evidence/V1-RMD-739` kayıtlarını değiştirmez.

## Dependencies

- V1-RMD-1230

## Acceptance evidence

- Satır numaralı kanıt listesi ve test çıktısı `evidence/V1-RMD-1272/` altında.
- Test projesi exit code 0 ve `AnOrderAwaitingWaiterConfirmationGetsNoBill` geçiyor.
- Kapanış teyit durumu kayıtlı; teyit başarısızsa yeni bir düzeltme görevi açılması için not düşülür.

## Handoff

- None
