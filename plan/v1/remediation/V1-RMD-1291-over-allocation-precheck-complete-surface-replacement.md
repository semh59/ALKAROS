# V1-RMD-1291 - Üst sınır ön kontrolleri iade edilmiş tahsilatı saymasın: tam yüzeyli devir (V1-RMD-1287 yerine)

- Task ID: V1-RMD-1291
- Status: InProgress
- Assignee: claude-code-session_019vXeYVDDDQFRXvswLw96dC
- Work type: implementation
- Surface state: Existing

## Goal

V1-RMD-1287 yüzey eksikliğiyle Blocked kaldı: hesap ve mutabakat ceiling kontrollerinin birim testleri, fixture projelerinde identity şeması olmadığı için (42P01) kırmızı üretilemiyor. Bu görev üç ceiling kontrolünü de kapsar. Yalnız gerçek ceiling kontrolleri değişir ve hepsi `PaymentSettlementRules.CountedAllocatedTotal` kullanır (iade edilmiş/kısmi iade edilmiş tahsilat sayılmaz).

Kanıtlanmış durum (`evidence/V1-RMD-1287/partial-fix.diff`): dış kart sitesinde kırmızı (Conflict, beklenen OK), yeşil, 7/7 dış kart, 2/2 1286 regresyonu, iki mutasyon (brute Sum; +0.01m) kırmızı ve geri alma `cmp` ile doğrulandı. Bu değişiklik bu görevde yeniden uygulanır.

Kapsam dışı (doğrulandı, değişmez): `RecentSalesStore.cs` (görüntüleme listesi), `BillMoneyGuard.ReadCollectedAsync` (tahsilat ölçümü, ceiling değil).

## Owned surface

- `plan/v1/remediation/V1-RMD-1291-over-allocation-precheck-complete-surface-replacement.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1291/**`
- Sınırlı ek — aşağıdaki yollar başka görevlerin sahipliğindedir; bu görev yalnız listelenen değişikliği yapar:

  - src/Host/Experience/Billing/ExternalCardTender.cs (yalnız ceiling satırı `CountedAllocatedTotal` ile; `using ALKAROS.Payments.SettlementPolicy;`)
  - src/Modules/CustomerAccounts/BillCharges/AccountChargeHandler.cs (yalnız ceiling satırı; mevcut `existingPayments` değişkeni kullanılır, ikinci tanım yok)
  - src/Modules/Payments/CardSettlement/CardSettlementOrchestrator.cs (yalnız `allocated` satırı; mevcut `existingPayments` kullanılır)
  - tests/Host/Experience/PaymentTender/ExternalCardTenderHttpTests.cs (yeni test: iade edilmiş dış kart tahsilatı tavanı serbest bırakır)
  - tests/Modules/CustomerAccounts/BillCharges/AccountChargeHandlerTests.cs (yeni test ve `AppendReversalAsync` yardımcısı)
  - tests/Modules/Payments/CardSettlement/CardSettlementOrchestratorTests.cs (yeni test ve `AppendReversalAsync` yardımcısı)
  - tests/Modules/CustomerAccounts/BillCharges/Fixtures/AccountChargeTestDatabase.cs (identity şeması/migration kaydı: yalnız users tablosunu oluşturan migration'lar)
  - tests/Modules/Payments/CardSettlement/Fixtures/CardSettlementTestDatabase.cs (aynı: identity migration kaydı)
  - tests/Modules/CustomerAccounts/BillCharges/ALKAROS.CustomerAccounts.BillCharges.Tests.csproj (yalnız identity migration'larını içeren EmbeddedResource/Compile girdileri)
  - tests/Modules/Payments/CardSettlement/ALKAROS.Payments.CardSettlement.Tests.csproj (aynı)

## In scope

1. Dış kart sitesi: iade edilmiş tahsilat sonrası ikinci 100 tahsilatı kabul edilir; kırmızı (brute Sum ile Conflict) ve yeşil; mutasyonlar (brute Sum; +0.01m) kırmızı ve `cmp` ile geri alma.
2. Hesap sitesi: iade edilmiş hesap tahsilatı tavanı serbest bırakır; kırmızı (brute Sum) ve yeşil; mutasyon (brute Sum) kırmızı.
3. Mutabakat sitesi: iade edilmiş kart tahsilatı, mutabakat gerektiren deneme için tavanı serbest bırakır; kırmızı ve yeşil; mutasyon (brute Sum) kırmızı.
4. Regresyon, ilgili sınıflar filtreli: PaymentTender (ExternalCard, RefundedEft), ALKAROS.CustomerAccounts.BillCharges.Tests, ALKAROS.Payments.CardSettlement.Tests. Her proje tek koşu, bellek 3.5 GB üstündeyken.

## Out of scope

- `RecentSalesStore.cs` ve `BillMoneyGuard.ReadCollectedAsync`: ceiling değil, değişmez.
- Kart/EFT iade akışları, iade onay akışı.
- Fixture dışı migration veya şema değişikliği.

## Dependencies

- None

## Acceptance evidence

- Kırmızı: her üç yeni test (dış kart, hesap, mutabakat) değişiklik öncesi başarısız; `evidence/V1-RMD-1291/red-*.log` exit code kayıtlı.
- Yeşil: üç yeni test ve ilgili sınıf koşuları exit 0; test sayıları kayda geçer.
- Mutasyonlar: üç site için birer mutasyon hedefli testi kırmızı yapar; her biri için `cp` geri alma ve `cmp` eşitliği kayda geçer.
- `evidence/V1-RMD-1291/RESULT.md` ve `REVIEWS.md`: `qa-backend` ve `qa-veritabani` bağımsız salt okunur incelemeleri, gerçek çıktıdan.
- `python tools/plan-audit/plan_audit_tool.py validate` çıktısı, "Validation errors" satırı dahil.

## Handoff

- None
