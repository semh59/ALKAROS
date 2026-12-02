# V1-RMD-1230 - Onay bekleyen (PendingConfirmation) siparişten adisyon açılmasının engellenmesi

- Task ID: V1-RMD-1230
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

`BillingSplitStore.CreateBillFromOrderAsync`, garson onayı bekleyen bir QR siparişinden (`PendingConfirmation`) adisyon açabilmektedir; bulgu F0057. Kod ve dokümanlar bunun kasıtlı olduğunu göstermez: `PendingConfirmation` yalnız QR kanalının onay durumudur (`src/Modules/Orders/OrderAggregate/OrderEnums.cs`, `OrderSource.Nfc` ve diğer kanallar buradan geçmez), onay bekleyen sipariş garson onayına düşer (`docs/design/modules/qr-nfc-ordering.md`), ve `Draft`/`Cancelled`/`Rejected` zaten adisyon dışı tutulur. Düzeltme: iki durum kontrolüne (kilit öncesi ve kilit sonrası) `PendingConfirmation` eklenir; istek `UNSUPPORTED_ORDER_STATE` (409) ile reddedilir ve adisyon oluşmaz. Onaylanmış sipariş (`Accepted` ve sonrası) davranışı değişmez.

## Owned surface

- `evidence/V1-RMD-1230/**`
- `plan/v1/remediation/V1-RMD-1230-bill-from-pending-confirmation-order-blocked.md` (yalnız Status ve Assignee satırları)
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/Host/Experience/Billing/BillingSplitStore.cs (V1-RMD-057 sahipliğinde; yalnız `CreateBillFromOrderAsync` içindeki iki durum kontrolü)
  - tests/Host/Experience/Billing/BillingSplitHttpTests.cs (V1-RMD-040 sahipliğinde; yalnız yeni bir test metodu, mevcut testler değişmez)

## In scope

1. Kırmızı (düzeltme öncesi) test: `PendingConfirmation` durumundaki bir sipariş için `POST .../billing/bills/from-order/{orderId}` çağrısı 409 ve `UNSUPPORTED_ORDER_STATE` döndürmeli, `BillCountForOrderAsync` sıfır olmalıdır. Düzeltme öncesi 200 döner, test kırmızıdır.
2. Düzeltme: `CreateBillFromOrderAsync` içinde kilit öncesi ve kilit sonrası iki kontrol `OrderState.PendingConfirmation` değerini de içerir (mevcut `Cancelled or Rejected or Draft` listesine eklenir).
3. Yeşil: `ALKAROS.Host.Experience.Billing.Tests` projesinin tamamı exit code 0 (BillingSplit, BillCancellation, KitchenlessAdd, BillTerminalAccess dahil).
4. Mutasyon (cp yedeği, geri alma, cmp; en az 2):
   - M1: `PendingConfirmation` her iki kontrolden kaldırılır → yeni test kırmızı.
   - M2: yalnız kilit öncesi kontrolden kaldırılır → sonuç kaydedilir (yeni test kırmızı olmalıdır; değilse bu bir test boşluğu olarak RESULT.md'de raporlanır).
5. Kanıt: `evidence/V1-RMD-1230/` altında kırmızı, yeşil, mutasyon, diff, allowlist, plan-audit ve consistency-audit çıktıları; SHA256 özeti.

## Out of scope

- `Submitted` durumundan adisyon açılması (F0057 metninde geçer; kodda ve testlerde `Submitted` siparişler adisyon helper'larında kullanılır ve kasıtlı görünür; bu görevde değişmez, ayrı karar gerektirir).
- `Accepted`, `Preparing`, `Ready`, `Served` için adisyon kuralı; bunlar onaylanmış siparişlerdir.
- QR onay akışı (`QrOrderSubmittedConsumer`), onay ekranları, zaman aşımı ve masa durumu.
- Host hata eşlemesi ve istemci metinleri (mevcut `UNSUPPORTED_ORDER_STATE` yolu kullanılır).
- Veritabanı şeması ve migration.

## Dependencies

- None

## Acceptance evidence

1. Kırmızı: yeni test düzeltme öncesi başarısız (`evidence/V1-RMD-1230/red-*.txt`).
2. Yeşil: `ALKAROS.Host.Experience.Billing.Tests` exit code 0 (`evidence/V1-RMD-1230/green-*.txt`).
3. Mutasyon M1 ve M2 kaydedildi, cp yedeği ve cmp ile geri alındı (`evidence/V1-RMD-1230/mutation-*.txt`).
4. Allowlist diff, `plan_audit_tool.py validate` ve `consistency_audit.py` temiz; iki bağımsız qa incelemesi (`qa-backend`, `qa-test-kalitesi`) `evidence/V1-RMD-1230/REVIEWS.md` içinde.
5. Semih senaryosu: QR'dan sipariş gelir ve garson onaylamadan masa ekranından adisyon açılmaya çalışılır; adisyon oluşmaz, hata yanıtı döner; garson onayladıktan sonra adisyon açılabilir.

## Handoff

- None
