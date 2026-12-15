# V1-RMD-1290 - Mutfağa gönderilmiş kalem iptali: sonuçlanmamış ödeme varken reddedilmeli

- Task ID: V1-RMD-1290
- Status: InProgress
- Assignee: claude-code-session_019vXeYVDDDQFRXvswLw96dC
- Work type: implementation
- Surface state: Existing

## Goal

V1-RMD-1288 incelemesinde (qa-backend B1, qa-uctan-uca-akis) açık kalan bulgu: ikram yolu (`/comp`) hesapta Pending, Unknown veya ReconciliationRequired bir ödeme varken reddeder (`CompWhilePaymentInFlightException`), mutfağa gönderilmiş kalem iptali ise bunu kontrol etmez. Ödeme sonradan onaylanırsa tahsilat, iptal sonrası düşen tutarın üstüne çıkabilir. Bu görev iptal yolunda aynı kontrolü ekler; mesaj, ikram dışında da anlamlı olacak şekilde nötr yapılır, kod değişmez (`COMP_PAYMENT_IN_FLIGHT`).

## Owned surface

- `plan/v1/remediation/V1-RMD-1290-sent-item-void-refuses-while-payment-in-flight.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1290/**`
- Sınırlı ek — aşağıdaki yollar başka görevlerin sahipliğindedir; bu görev yalnız listelenen değişikliği yapar:

  - src/Host/Experience/Orders/SentItemVoid/SentItemVoidStore.cs (V1-IAM-027, V1-RMD-101, V1-RMD-143 ve V1-RMD-318 sahipliğinde; `EnsureKeepsMoneyAsync` içine sonuçlanmamış ödeme kontrolü eklenir)
  - src/Host/Experience/Billing/BillMoneyGuard.cs (V1-RMD-801, V1-RMD-845, V1-RMD-906 ve V1-RMD-911 sahipliğinde; yalnız `BillHasPaymentInFlightAsync` kullanımı, yeni kod yok)
  - src/Host/Experience/Orders/OrderManagementEndpoints.cs (V1-BIL-005, V1-IAM-024 ve V1-IAM-027 sahipliğinde; yalnız `CompWhilePaymentInFlightException` mesajı nötr hale gelir)
  - tests/Host/Experience/Orders/VoidSent/SentItemVoidMoneyHttpTests.cs (yeni test dosyası; dizin V1-IAM-027 sahipliğinde; V1-RMD-1288'de eklenmiş dosya)

## In scope

1. Kırmızı (kod değişmeden): hesapta Pending ödeme varken mutfağa gönderilmiş kalemin iptali 409 `COMP_PAYMENT_IN_FLIGHT` beklenir; mevcut kod 200 döner. Kalem Active kalır, hesap satırı Sale kalır.
2. Yeşil: iptal kontrolü, tahsilat ve indirim kontrollerinden sonra aynı işlemde çalışır; ödeme yoksa iptal 200.
3. Yeşil: ikram testleri (`ALKAROS.Host.Experience.Orders.Comp.Tests`, `COMP_PAYMENT_IN_FLIGHT` kodu) geçmeye devam eder.
4. Mutasyon: (a) iptal yolundaki sonuçlanmamış ödeme kontrolünü kaldır; hedef test kırmızı olmalı; `cp` ile geri alma ve `cmp` eşitliği.

## Out of scope

- Grant tüketimi (onaylı grant reddedilen iptalde Granted kalır; ayrı bulgu).
- Kart ve EFT iade akışları.
- İstemci (`src/Clients/**`) değişikliği.

## Dependencies

- None

## Acceptance evidence

- Kırmızı: yeni test değişiklik öncesi başarısız; `evidence/V1-RMD-1290/red-*.log` exit code kayıtlı.
- Yeşil: `ALKAROS.Host.Experience.Orders.VoidSent.Tests` ve `ALKAROS.Host.Experience.Orders.Comp.Tests` filtreli koşular exit 0; test sayıları kayda geçer.
- Mutasyon: hedefli test kırmızı olur; `cp` ve `cmp` kayda geçer.
- `evidence/V1-RMD-1290/RESULT.md` ve `REVIEWS.md`: `qa-backend` ve `qa-uctan-uca-akis` bağımsız salt okunur incelemeleri.
- `python tools/plan-audit/plan_audit_tool.py validate` çıktısı, "Validation errors" satırı dahil.

## Handoff

- None
