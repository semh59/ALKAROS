# V1-RMD-1295 - Mutfağa gönderilmiş kalem iptali: Unknown ve ReconciliationRequired ödemeleri de test edilsin

- Task ID: V1-RMD-1295
- Status: Planned
- Assignee: claude-code-session_019vXeYVDDDQFRXvswLw96dC
- Work type: implementation
- Surface state: Existing

## Goal

V1-RMD-1290 incelemesinde (qa-uctan-uca-akis, orta): iptal yolundaki sonuçlanmamış ödeme kontrolü (`BillMoneyGuard.BillHasPaymentInFlightAsync`) üç durumu da kapsar (Pending, Unknown, ReconciliationRequired), ama test yalnız Pending'i sınar. Bu görev Unknown ve ReconciliationRequired için aynı 409 davranışını testle kanıtlar. Kod değişmez; görev bir kapsam (test) görevidir.

Kırmızı adımı yerine mutasyon kullanılır: kontrol kaldırıldığında üç durumun da testi kırmızı olmalıdır.

## Owned surface

- `plan/v1/remediation/V1-RMD-1295-void-in-flight-test-covers-unknown-and-reconciliation.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1295/**`
- Sınırlı ek — aşağıdaki yol başka bir görevin sahipliğindedir; bu görev yalnız listelenen değişikliği yapar:

  - tests/Host/Experience/Orders/VoidSent/SentItemVoidMoneyHttpTests.cs (yalnız in-flight testine Unknown ve ReconciliationRequired durumları için InlineData; mevcut Pending testi korunur)

## In scope

1. Baseline: mevcut kod ile Unknown ve ReconciliationRequired durumlarında 409 COMP_PAYMENT_IN_FLIGHT testleri yeşil geçer.
2. Mutasyon: `SentItemVoidStore.cs` içindeki in-flight kontrolü devre dışı bırakılır; üç durumun testi de kırmızı olur; `cp` geri alma ve `cmp` eşitliği.
3. Regresyon: VoidSent tüm proje exit 0.

## Out of scope

- Kod değişikliği (`SentItemVoidStore.cs`, `BillMoneyGuard.cs`).
- Onay anahtarı davranışı (ayrı bulgu).
- Mesaj metni değişikliği.

## Dependencies

- V1-RMD-1290

## Acceptance evidence

- Baseline: üç durum için testler yeşil; `evidence/V1-RMD-1295/baseline-*.log` exit 0.
- Mutasyon: üç durumun testleri kırmızı; `cp` ve `cmp` kayda geçer.
- Regresyon: VoidSent tüm proje exit 0; test sayıları kayda geçer.
- `evidence/V1-RMD-1295/RESULT.md` ve `REVIEWS.md`: `qa-test-kalitesi` ve `qa-backend` bağımsız salt okunur incelemeleri.
- `python tools/plan-audit/plan_audit_tool.py validate` çıktısı, "Validation errors" satırı dahil.

## Handoff

- None
