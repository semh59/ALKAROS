# V1-RMD-1293 - Nakit iade kasadaki nakdi aşamamalı: tüm tüketicileri kapsayan yüzey (V1-RMD-1289 yerine)

- Task ID: V1-RMD-1293
- Status: InProgress
- Assignee: claude-code-session_019vXeYVDDDQFRXvswLw96dC
- Work type: implementation
- Surface state: Existing

## Goal

V1-RMD-1289 ikinci kez yüzey eksikliğiyle Blocked kaldı: `PaymentRefundHttpTests` partial ailesinin 14 dosyası ve iade isteği endpoint'ini çağıran iki başka Billing testi aynı nakit seed'lerini paylaşır. Bu görev, `refund-requests` endpoint'ini çağıran tüm dosyaları kapsar.

Hedef: nakit iade (`PaymentRefunds.PayOutCashAsync`), açık kasadaki beklenen nakdi kasa çıkışıyla aynı kontrolle (`LockOpenSessionAndReadExpectedCashAsync`) okur; yetersizse `CashOutExceedsDrawerException` ile 409 `CASH_OUT_EXCEEDS_DRAWER` döner; iade kaydı, hesap ve kasa defteri değişmez. Test seed'leri nakit satışı, iadenin çekileceği açık kasaya yazar.

Kanıt (`evidence/V1-RMD-1284/partial-fix.diff`, `regression-refund-filtered2.log`): kırmızı gerçek davranış farkı; kontrol eklenince 40 başarısızlık 9'a düştü, kalan dokuz test seed ve oturum sırası düzeltmesi ister.

Tüketici taraması: `refund-requests` çağıran Billing test dosyaları listede; `ClientLimitLockTests` yalnız istemci kaynak metnini tarar, etkilenmez.

## Owned surface

- `plan/v1/remediation/V1-RMD-1293-cash-refund-drawer-full-consumer-surface.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1293/**`
- Sınırlı ek — aşağıdaki yollar başka görevlerin sahipliğindedir; bu görev yalnız listelenen değişikliği yapar:

  - src/Host/Experience/Billing/PaymentRefunds.cs (yalnız `PayOutCashAsync` içine kasa kontrolü)
  - src/Host/Experience/Billing/BillingSplitApplication.cs (yalnız `Map` içine `CashOutExceedsDrawerException` 409 eşlemesi ve `ALKAROS.Cash.TransactionLedger` kullanımı)
  - tests/Host/Experience/Billing/CashRefundDrawerHttpTests.cs (yeni dosya; `PaymentRefundHttpTests` partial sınıfına eklenir)
  - tests/Host/Experience/Billing/PaymentRefundHttpTests.cs (yalnız `CashPaymentAsync` varsayılan satış kasası ve `OpenSessionAsync` aynı kasiyerin açık kasasını yeniden kullanır)
  - tests/Host/Experience/Billing/RefundTerminalSessionHttpTests.cs (yalnız kasa sırası: satış istendiği kasada yapılır)
  - tests/Host/Experience/Billing/RefundSelfApprovalHttpTests.cs (yalnız öz-onay testlerinde satış talep edenin açık kasasında yapılır)
  - tests/Host/Experience/Billing/RecentSalesHttpTests.cs (yalnız `RecentSalesIsEmpty...` testinde satış kapalı kasaya yazılır)
  - tests/Host/Experience/Billing/RefundMethodHttpTests.cs (yalnız kasa yetersizliğiyle çelişen seed)
  - tests/Host/Experience/Billing/CollectedNettingHttpTests.cs
  - tests/Host/Experience/Billing/ItemRefundRoundingHttpTests.cs
  - tests/Host/Experience/Billing/PaymentRefundCancelApprovedHttpTests.cs
  - tests/Host/Experience/Billing/PaymentRefundOpenRequestClosureHttpTests.cs
  - tests/Host/Experience/Billing/RefundAfterDiscountHttpTests.cs
  - tests/Host/Experience/Billing/RefundAfterWholePaymentRefundHttpTests.cs
  - tests/Host/Experience/Billing/RefundDisplayPushHttpTests.cs
  - tests/Host/Experience/Billing/RefundHalfPortionHttpTests.cs
  - tests/Host/Experience/Billing/RefundThenDiscountHttpTests.cs
  - tests/Host/Experience/Billing/BillingSplitHttpTests.cs (iade isteği çağırır; yalnız gerekiyorsa seed)
  - tests/Host/Experience/Billing/BillTerminalAccessHttpTests.cs (iade isteği çağırır; yalnız gerekiyorsa seed)

## In scope

1. Kırmızı (kod değişmeden): açık kasada satış 100, kasadan çıkış 100, bu satışın nakit iadesi onaylanır; 409 `CASH_OUT_EXCEEDS_DRAWER` beklenir, mevcut kod 200 döner. İade kaydı `Requested` kalır, bağlı ödeme `Approved` kalır, iade kasa satırı yazılmaz.
2. Yeşil: kasa kontrolü ve BillingSplit eşlemesi; kasada yeterli nakit varsa iade `Completed`.
3. Yeşil: seed düzeltmeleri; tüm Billing iade sınıfları (yukarıdaki liste) filtreli koşuda geçer; kapalı-satış ve kasa-yok beklentisi olan testler kendi anlamını korur.
4. Kart ve EFT iadesi etkilenmez.
5. Tam Billing test projesi regresyonu: bellek 3.5 GB üstündeyken tek koşu.
6. Mutasyonlar: (a) `PayOutCashAsync` içindeki kontrolü kaldır, (b) karşılaştırmayı ters çevir (`request.Amount < expectedCash`).

## Out of scope

- Kasa çıkışının (`CashMovementStore`) kendisi ve eşik onay akışı.
- Kart ve EFT iade akışları, manuel iade onayı.
- Kasa kapanışı ve mutabakat.
- İstemci (`src/Clients/**`) değişikliği.

## Dependencies

- None

## Acceptance evidence

- Kırmızı: yeni test değişiklik öncesi başarısız; `evidence/V1-RMD-1293/red-*.log` exit code kayıtlı.
- Yeşil: iade sınıfları ve tam Billing projesi koşuları exit 0; test sayıları kayda geçer.
- Mutasyonlar: (a) ve (b) hedefli testleri kırmızı yapar; her biri için `cp` geri alma ve `cmp` eşitliği kayda geçer.
- `evidence/V1-RMD-1293/RESULT.md` ve `REVIEWS.md`: `qa-backend` ve `qa-uctan-uca-akis` bağımsız salt okunur incelemeleri, gerçek çıktıdan.
- `python tools/plan-audit/plan_audit_tool.py validate` çıktısı, "Validation errors" satırı dahil.

## Handoff

- None
