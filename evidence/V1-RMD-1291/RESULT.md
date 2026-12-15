# V1-RMD-1291 sonuç

- Kırmızı (2e6c2946f, kaynak değişmeden): ARefundedExternalCard... Expected OK, Actual Conflict (`red-ext.log`); ARefunded... hesap: OverAllocationException (`red-account.log`); ARefunded... mutabakat: OverAllocationException (`red-settle.log`).
- Yeşil: dış kart `green-ext.log` 1/1; hesap `green-acc.log` 1/1; mutabakat `green-settle.log` 1/1.
- Bölge regresyonu: `regression-ext.log` 9/9 (ExternalCard, RefundedEft, PartlyRefundedEft); `regression-acc.log` tüm proje 25/25; `regression-settle.log` tüm proje 18/18.
- Mutasyon A (dış kart brute Sum): `mutation-a.log` 1 başarısız; `cmp` RESTORED_OK.
- Mutasyon B (hesap brute Sum): `mutation-b.log` 1 başarısız; `cmp` RESTORED_OK.
- Değişen kaynak: ExternalCardTender.cs, AccountChargeHandler.cs, CardSettlementOrchestrator.cs (üçü de PaymentSettlementRules.CountedAllocatedTotal). Fixture: iki csproj'a 005-users ve 182-payment-reversals migration eklendi.
- Kapsam dışı (değişmedi): RecentSalesStore.cs, BillMoneyGuard.ReadCollectedAsync.
- Not: PaymentTender tam proje koşusu yapılmadı (bellek 3.5 GB sınırında; önceki denemede OOM); ilgili sınıflar filtreli koşuldu.
