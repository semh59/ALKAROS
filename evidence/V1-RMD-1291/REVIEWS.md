# V1-RMD-1291 bağımsız incelemeler (commit fd87c9f8a)

## qa-backend (salt okunur)
Yüksek/orta bulgu yok. Ham toplam kalmadı; ceiling ön kontrolleri (ExternalCardTender, AccountChargeHandler, CardSettlementOrchestrator, CashTenderHandler, EftTenderHandler, DualScreenApplication.Payments) CountedAllocatedTotal kullanıyor. Asıl kilit SumAllocatedAsync ile aynı kural. PaymentSettlementRules doğru (Approved ve PartiallyRefunded sayılır; Refunded ve diğer durumlar sayılmaz). RecentSalesStore ve BillMoneyGuard.ReadCollectedAsync değişmedi, ceiling değil.
- Düşük (açık): payments ve allocations okuma penceresi tek anlık değil; ön kontrol bu aralıkta onaylanan ödemeyi kaçırabilir. AllocateAsync kilit altında aynı kuralla yeniden kontrol eder, yani sınırlı. Tam kapatma için tek sorgu (JOIN) gerekir; ayrı görev.
- Düşük (açık): CardSettlementOrchestrator Unknown dalı allocation yazmadan kaydediyor ve kilit kontrolüne girmiyor; tavanı aşan Unknown kaydı dar bir yarışta mümkün. Ayrı görev.

## qa-veritabani (salt okunur)
Bulgu yok. Fixture migration sırası doğru (005-users önce, 182 payments.payments FK'si için 120/121'den sonra); iki csproj'da her dosya bir kez. 131'in yokluğu sonucu etkilemez. AppendReversalAsync identity.users satırını kısıtlara uygun ekliyor. Durum geçişi (Refunded/PartiallyRefunded) gerçek kurala ve 182 CHECK/trigger'larına uygun.
- Düşük gözlem: GetByIdAsync transaction dışı okuma; satır kilidi altında yarış riski yok.

Açık düşük bulgular ayrı görev olarak kaydedilir; bu görevin kabul koşulları karşılanıyor.
