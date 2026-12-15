# V1-RMD-1284 - Nakit iade kasadaki nakdi aşamamalı

- Task ID: V1-RMD-1284
- Status: Blocked
- Assignee: claude-code-session_019vXeYVDDDQFRXvswLw96dC
- Work type: implementation
- Surface state: Existing

## Goal

Nakit iade (`PaymentRefundStore.PayOutCashAsync`, hem kasiyer ödenek yolu hem yönetici yolu) kasa çıkışı yazar ama kasadaki beklenen nakdi kontrol etmez; kasa çıkışı (`CashMovementStore`) ise kontrol eder. Sonuç: açılış 0, nakit satış 100, nakit çıkış 100 (eşik altı), sonra bu satışın nakit iadesi → beklenen nakit -100 olur. Görev: nakit iade, açık oturumdaki beklenen nakit iade tutarından küçükse, kasa çıkışıyla aynı kontrol (`CashOutExceedsDrawerException`, `LockOpenSessionAndReadExpectedCashAsync`) ile reddedilir; BillingSplit HTTP eşlemesi bu hatayı 409 Türkçe mesajla döndürür; hesap, iade kaydı ve kasa defteri değişmez. Kart ve EFT iadeleri etkilenmez.

## Owned surface

- `plan/v1/remediation/V1-RMD-1284-cash-refund-cannot-overdraw-drawer.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1284/**`
- Sınırlı ek — aşağıdaki yollar başka görevlerin sahipliğindedir; bu görev yalnız listelenen değişikliği yapar. Yeni test dosyası, sahibi olan `Billing` test dizininin içinde olduğu için burada yazılır:

  - src/Host/Experience/Billing/PaymentRefunds.cs (V1-RMD-508, V1-RMD-1045, V1-RMD-1175, V1-RMD-1179 ve V1-RMD-1201 sahipliğinde; yalnız `PayOutCashAsync` içine kasa kontrolü eklenir)
  - tests/Host/Experience/Billing/CashRefundDrawerHttpTests.cs (yeni dosya; dizin V1-RMD-040 sahipliğinde)
  - src/Host/Experience/Billing/BillingSplitApplication.cs (V1-IAM-024, V1-RMD-054, V1-RMD-103 ve V1-RMD-1035 sahipliğinde; yalnız `Map` içine `CashOutExceedsDrawerException` 409 eşlemesi eklenir)
  - tests/Host/Experience/Billing/PaymentRefundHttpTests.cs (yalnız mevcut bir nakit iade testi kasa yetersizliğiyle çelişirse seed düzeltilir)
  - tests/Host/Experience/Billing/RefundMethodHttpTests.cs (yalnız mevcut bir nakit iade testi kasa yetersizliğiyle çelişirse seed düzeltilir)
  - tests/Host/Experience/Billing/RefundTerminalSessionHttpTests.cs (yalnız mevcut bir nakit iade testi kasa yetersizliğiyle çelişirse seed düzeltilir)

## In scope

1. Kırmızı (kod değişmeden): açılış 0; nakit satış 100; nakit çıkış 100 (eşik altı, doğrudan kayıt); bu satışın nakit iadesi istenir ve onaylanır; mevcut kod 200 döner ve beklenen nakit -100 olur (test başarısız olmalı).
2. Yeşil: nakit iade `CashOutExceedsDrawerException` ile 409 `CASH_OUT_EXCEEDS_DRAWER` döner; iade kaydı `Completed` olmaz, hesap kapanmaz, kasa defterine satır yazılmaz.
3. Yeşil: kasada yeterli nakit varsa (satış 100, iade 100) iade başarılı kalır.
4. Yeşil: kart ve EFT iadesi bu kontrolden etkilenmez (kasa defterine dokunmaz).
5. Mutasyonlar: (a) `PayOutCashAsync` içindeki kontrolü kaldır, (b) karşılaştırmayı ters çevir.

## Out of scope

- Kasa çıkışının (`CashMovementStore`) kendisi ve eşik onay akışı.
- Kart ve EFT iade akışları, manuel iade onayı.
- Kasa kapanışı ve mutabakat.
- İstemci (`src/Clients/**`) değişikliği.

## Dependencies

- None

## Blocker

- Ortak nakit satış seed'i (`PaymentRefundHttpTests` partial) ve öz-onay ile son satış testleri (`RefundSelfApprovalHttpTests.cs`, `RecentSalesHttpTests.cs`) bu görevin yüzeyinde değil; tam yüzeyli devir V1-RMD-1289. Bu görev, V1-RMD-1289 Done olduktan sonra ancak kapatılır.

## Acceptance evidence

- Kırmızı: yeni test değişiklik öncesi başarısız; `evidence/V1-RMD-1284/red-*.log` exit code kayıtlı.
- Yeşil: `dotnet test` ile `ALKAROS.Host.Experience.Billing.Tests` exit 0; test sayıları kayda geçer.
- Mutasyonlar: (a) ve (b) hedefli testleri kırmızı yapar; her mutasyondan sonra `cp` ile geri alma ve `cmp` eşitliği kayda geçer.
- `evidence/V1-RMD-1284/RESULT.md` ve `REVIEWS.md`: `qa-backend` ve `qa-uctan-uca-akis` bağımsız salt okunur incelemeleri, gerçek çıktıdan.
- `python tools/plan-audit/plan_audit_tool.py validate` çıktısı, "Validation errors" satırı dahil.
- Semih senaryosu: kasa açılır; 100 nakit satış yapılır; 100 nakit kasadan çıkarılır; sonra bu satışın nakit iadesi istenir; ekran "kasadaki nakdi aşıyor" der ve kasa 0'da kalır.

## Handoff

- None
