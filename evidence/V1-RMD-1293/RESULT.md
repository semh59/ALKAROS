# V1-RMD-1293 sonuç

- Kırmızı: `red-filtered.log` (filtre DisplayName~ACashRefund): ACashRefundThatWouldOverdrawTheDrawerIsRefusedAndNothingIsWritten Expected Conflict, Actual OK. 1 başarısız, 2 başarılı.
- Yeşil: `regression-billing3.log` tam Billing test projesi: 425 toplam, 425 başarılı, 0 başarısız (exit 0). İçinde iki ACashRefund testi.
- Ara koşular: `regression-billing.log` (424/425, son başarısız CashApprovalWithoutAnOpenSession... seed düzeltildi), `regression-billing2.log` (6 başarısız seed sonrası; düzeltildi).
- Mutasyon 1 (kasa kontrolü kaldırıldı, `if (false && ...)`): `mutation1.log` 1 başarısız, 2 başarılı; `PaymentRefunds.cs` geri alındı, `cmp` RESTORED_OK.
- Mutasyon 2 (karşılaştırma ters: `request.Amount < expectedCash`): `mutation2.log` 1 başarısız, 2 başarılı; geri alındı, `cmp` RESTORED_OK.
- Değişen dosyalar: PaymentRefunds.cs (kasa kontrolü), BillingSplitApplication.cs (409 CASH_OUT_EXCEEDS_DRAWER eşlemesi), PaymentRefundHttpTests.cs, RecentSalesHttpTests.cs, RefundSelfApprovalHttpTests.cs, RefundTerminalSessionHttpTests.cs (seed), CashRefundDrawerHttpTests.cs (yeni).
- Değişmeyen aile dosyaları (kasa kontrolünden etkilenmedi, tam koşuda geçti): CollectedNetting, ItemRefundRounding, PaymentRefundCancelApproved, PaymentRefundOpenRequestClosure, RefundAfterDiscount, RefundAfterWholePaymentRefund, RefundDisplayPush, RefundHalfPortion, RefundThenDiscount, RefundMethod, BillingSplitHttpTests, BillTerminalAccessHttpTests.
