# V1-RMD-1286 bağımsız incelemeler (salt okunur)

## qa-backend (kod okuma; testler çalıştırılmadı)

- Kural çekirdeği doğru: `PaymentSettlementRules.CountsTowardSettlement` yalnız Approved ve PartiallyRefunded sayıyor; kısmi iade onaylı tutarla sayılmaya devam ediyor (test: RefundedTenderCeilingHttpTests.cs:36).
- SQL ve şema: bulgu yok (payments.payments, payment_id, status gerçek; Enum.Parse uyumlu).
- Statü semantiği: bulgu yok.
- Nakit yolu: açık risk yok; gerçek koruma AllocateAsync'te, aynı kuralla.
- Tutarlılık boşlukları (bu görevin yüzeyi dışında, eski davranış, bu değişiklikle kötüleşmedi):
  - src/Host/Experience/Billing/ExternalCardTender.cs:93 ön kontrol gross Sum; tam iade edilmiş tahsilat yüzünden haksız OverAllocation.
  - src/Modules/CustomerAccounts/BillCharges/AccountChargeHandler.cs:115 aynı gross Sum.
  - src/Modules/Payments/CardSettlement/CardSettlementOrchestrator.cs:141 Unknown öncesi kalan tutar gross Sum.
  - src/Host/Experience/Billing/RecentSalesStore.cs:30 ve BillMoneyGuard.cs:78 ham SUM; BillMoneyGuard iadeleri düşüyor, anlam farklı, karar gerekiyor.
- Nakit ve EFT için ayrı birim testi yok; nakit yolu HTTP testiyle doğrulanmadı.
- Karar: bu dört yer V1-RMD-1286 yüzeyinde değil; ayrı bir görev olarak planlanmalı. Bu görevde değiştirilmedi.

## qa-veritabani (kod okuma; testler çalıştırılmadı)

- Tablo ve sütunlar doğru: payments.payment_allocations (123-payment-allocations.up.sql:19), payments.payments payment_id ve status (120-payments.up.sql:4,6).
- Status değer kümesi PaymentEnums.cs ile birebir; Enum.Parse güvenli.
- INNER JOIN satır düşürmez: payment_id NOT NULL ve FK var.
- Transaction ve kilit: SumAllocatedAsync, bill advisory lock altında ve aynı transaction içinde.
- ck_payments_status_approved_amount_pairing (182-payment-reversals.up.sql:47-50) etkilenmez; değişiklik yalnız okuma.
- Gözlem: allocation'ın payment'tan önce oluşması durumunda sayılmaz. Doğrulama: tüm AllocateAsync çağrı yerleri Approve çağrısından sonra (CashTenderHandler 139→152, EftTenderHandler 138→142, CardSettlementOrchestrator 108→111, ExternalCardTender 100→102, ManualCardConfirmationService 139→142, AccountChargeHandler 124→138). Gözlem geçersiz.

## qa-backend ek düzeltme (tamamlanan arama, sonradan geldi)

- Kuralın doğrudan birim testi yok; `CountsTowardSettlement` ve `CountedAllocatedTotal` yalnız HTTP testleriyle dolaylı kapsanıyor.
- Nakit ön kontrol yolunu çalıştıran HTTP testi yok: RefundedTenderCeilingHttpTests.cs oturum açıyor ama tahsilat EFT ile yapılıyor. Nakit yolu açık kalan bir kapsam boşluğu.
