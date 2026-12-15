# V1-RMD-1289 - Nakit iade kasadaki nakdi aşamamalı: tam yüzeyli devir (V1-RMD-1284 yerine)

- Task ID: V1-RMD-1289
- Status: Blocked
- Assignee: claude-code-session_019vXeYVDDDQFRXvswLw96dC
- Work type: implementation
- Surface state: Existing

## Goal

V1-RMD-1284 yüzey eksikliğiyle Blocked kaldı: ortak nakit satış seed'i ve öz-onay ile son satış testleri, kasa kontrolü devreye girince kendi yüzeylerinde değil. Bu görev aynı hedefi tam yüzeyle yürütür: nakit iade (`PaymentRefunds.PayOutCashAsync`), açık kasadaki beklenen nakdi, kasa çıkışıyla aynı kontrolle (`LockOpenSessionAndReadExpectedCashAsync`) okur; yetersizse `CashOutExceedsDrawerException` ile 409 `CASH_OUT_EXCEEDS_DRAWER` döner, iade kaydı, hesap ve kasa defteri değişmez. Test seed'leri nakit satışı, iadenin çekileceği açık kasaya yazar.

Denemede kanıt (`evidence/V1-RMD-1284/partial-fix.diff`, `regression-refund-filtered2.log`): kırmızı test gerçek davranış farkı, kontrol eklenince 40 başarısızlık 9'a düştü; kalan dokuz test seed ve oturum sırası düzeltmesi ister.

## Owned surface

- `plan/v1/remediation/V1-RMD-1289-cash-refund-drawer-complete-surface-replacement.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1289/**`
- Sınırlı ek — aşağıdaki yollar başka görevlerin sahipliğindedir; bu görev yalnız listelenen değişikliği yapar. Yeni test dosyası, sahibi olan `Billing` test dizininin içinde olduğu için burada yazılır:

  - src/Host/Experience/Billing/PaymentRefunds.cs (V1-RMD-508, V1-RMD-1045, V1-RMD-1175, V1-RMD-1179 ve V1-RMD-1201 sahipliğinde; yalnız `PayOutCashAsync` içine kasa kontrolü eklenir)
  - src/Host/Experience/Billing/BillingSplitApplication.cs (V1-IAM-024, V1-RMD-054, V1-RMD-103 ve V1-RMD-1035 sahipliğinde; yalnız `Map` içine `CashOutExceedsDrawerException` 409 eşlemesi ve `ALKAROS.Cash.TransactionLedger` kullanımı eklenir)
  - tests/Host/Experience/Billing/PaymentRefundHttpTests.cs (V1-RMD-040 sahipliğinde; yalnız `CashPaymentAsync` varsayılan satış kasası ve `OpenSessionAsync` aynı kasiyerin açık kasasını yeniden kullanır; öz-onay ve kapalı-satış beklenen testlerde açık sıralama)
  - tests/Host/Experience/Billing/RefundTerminalSessionHttpTests.cs (yalnız kasa sırası düzeltilir: satış, istendiği kasada yapılır)
  - tests/Host/Experience/Billing/RefundSelfApprovalHttpTests.cs (yalnız öz-onay testlerinde satış, talep edenin açık kasasında yapılır)
  - tests/Host/Experience/Billing/RecentSalesHttpTests.cs (yalnız `RecentSalesIsEmpty...` testinde satış kapalı kasaya yazılır)
  - tests/Host/Experience/Billing/RefundMethodHttpTests.cs (yalnız mevcut bir nakit iade testi kasa yetersizliğiyle çelişirse seed düzeltilir)
  - tests/Host/Experience/Billing/CashRefundDrawerHttpTests.cs (yeni dosya; `PaymentRefundHttpTests` partial sınıfına eklenir; dizin Billing sahipliğinde)

## In scope

1. Kırmızı (kod değişmeden): açık kasada satış 100, kasadan çıkış 100, bu satışın nakit iadesi onaylanır; 409 `CASH_OUT_EXCEEDS_DRAWER` beklenir, mevcut kod 200 döner. İade kaydı `Requested` kalır, bağlı ödeme `Approved` kalır, iade kasa satırı yazılmaz.
2. Yeşil: kasa kontrolü ve BillingSplit eşlemesi; kasada yeterli nakit varsa iade `Completed`.
3. Yeşil: seed düzeltmeleri; 134 Billing iade testi (PaymentRefundHttpTests, RefundMethodHttpTests, RefundTerminalSessionHttpTests, RefundSelfApprovalHttpTests, RecentSalesHttpTests) filtreli koşuda geçer; kapalı-satış ve kasa-yok beklentisi olan testler kendi anlamını korur.
4. Kart ve EFT iadesi etkilenmez (kasa defterine dokunmaz).
5. Mutasyonlar: (a) `PayOutCashAsync` içindeki kontrolü kaldır, (b) karşılaştırmayı ters çevir (`request.Amount < expectedCash`).

## Out of scope

- Kasa çıkışının (`CashMovementStore`) kendisi ve eşik onay akışı.
- Kart ve EFT iade akışları, manuel iade onayı.
- Kasa kapanışı ve mutabakat.
- İstemci (`src/Clients/**`) değişikliği.

## Dependencies

- None

## Blocker

- Sınırlı ek, `PaymentRefundHttpTests` partial ailesinin 14 dosyasını eksik listeledi (kasa seed'i değişince hepsi etkilenir); yüzey tam değil. Tam yüzeyli devir V1-RMD-1293. Bu görev, V1-RMD-1293 Done olduktan sonra ancak kapatılır.

## Acceptance evidence

- Kırmızı: yeni test değişiklik öncesi başarısız; `evidence/V1-RMD-1289/red-*.log` exit code kayıtlı.
- Yeşil: `dotnet test` ile `ALKAROS.Host.Experience.Billing.Tests` iade sınıfları filtreli koşuda exit 0; test sayıları kayda geçer.
- Mutasyonlar: (a) ve (b) hedefli testleri kırmızı yapar; her mutasyondan sonra `cp` ile geri alma ve `cmp` eşitliği kayda geçer.
- `evidence/V1-RMD-1289/RESULT.md` ve `REVIEWS.md`: `qa-backend` ve `qa-uctan-uca-akis` bağımsız salt okunur incelemeleri, gerçek çıktıdan.
- `python tools/plan-audit/plan_audit_tool.py validate` çıktısı, "Validation errors" satırı dahil.
- Semih senaryosu: kasa açılır; 100 nakit satış yapılır; 100 nakit kasadan çıkarılır; sonra bu satışın nakit iadesi istenir; ekran "kasadaki nakdi aşıyor" der ve kasa 0'da kalır.

## Handoff

- None
