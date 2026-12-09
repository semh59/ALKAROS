# V1-RMD-1286 sonuç

Baz: c5e14f390 (InProgress). Değişen yollar: src/Modules/Payments/SettlementPolicy/PaymentSettlementRules.cs (yeni), PostgresPaymentAllocationRepository.cs (SumAllocatedAsync), BillPaymentClosureCalculator.cs, DualScreenApplication.Payments.cs (GET tenders), CashTenderHandler.cs ve EftTenderHandler.cs (ön kontrol), tests/Host/Experience/PaymentTender/RefundedTenderCeilingHttpTests.cs (yeni).

## Kırmızı
- red-filtered.log: ARefundedEftTender… başarısız, remaining beklenen 200, gerçek 100. APartlyRefundedEftTender… geçti (davranış zaten doğru, korunmalı).

## Yeşil
- green-filtered.log: 2/2 geçti (Başarılı: 2, Başarısız: 0).
- regression-paymenttender.log: tam PaymentTender projesi, Başarılı 129, Başarısız 0, sonra "Test ana işlemi kilitlendi: Out of memory" ile iptal (önceki çalıştırmalarla aynı). OOM sonrası kalan testler ayrı çalıştırıldı:
  - regression-cancel-tip-alone.log: ACancelATipOrATender… 4/4 geçti.
  - regression-remaining-alone.log: ATipAndATenderThatPaysTheBill… ve TheCustomerDisplayStatement… 2/2 geçti.
  - Tam projenin tek seferde bitmediği kayıtlı; OOM kök nedeni bu görevin değişikliği değil (önceki koşularda da aynı).

## Mutasyonlar (cp ile yedek, değişiklik, test, cp geri alma, cmp)
- Mutasyon 1 (EftTenderHandler ön kontrolü brüt Sum'a döndü): mutation1-test.log, 1 başarısız (öldü). cmp: RESTORED_OK.
- Mutasyon 2 (PaymentSettlementRules'tan PartiallyRefunded çıkarıldı): mutation2-test.log, 1 başarısız (öldü). cmp: RESTORED_OK.

## Açık sınırlar
- Nakit tahsilatı uçtan uca HTTP ile test edilmedi (kasa oturumu gerektirir). Nakit yolu yalnız ön kontrol ve repository kuralı üzerinden kapsanır.
- Kart iadesi kapsam dışı.
- Açık takip (bu görev yüzeyi dışında, REVIEWS.md'de): ExternalCardTender.cs:93, AccountChargeHandler.cs:115, CardSettlementOrchestrator.cs:141 ön kontrolleri hâlâ brüt toplam; RecentSalesStore.cs:30 ve BillMoneyGuard.cs:78 ham SUM. Bu görev bunları değiştirmedi; ayrı görev gerekir.
