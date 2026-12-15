# V1-RMD-1287 - Üst sınır ön kontrolleri iade edilmiş tahsilatı hâlâ sayıyor

- Task ID: V1-RMD-1287
- Status: Blocked
- Assignee: claude-code-session_019vXeYVDDDQFRXvswLw96dC
- Work type: implementation
- Surface state: Existing

## Goal

V1-RMD-1286 kalan tutarı ve nakit/EFT ön kontrollerini tek kurala (`PaymentSettlementRules.CountedAllocatedTotal`) bağladı. Aynı brüt toplamı kullanan üç üst sınır kontrolü kaldı: harici kart tahsilatı (`ExternalCardTender`), cari hesap tahsilatı (`AccountChargeHandler`) ve kart uzlaştırma (`CardSettlementOrchestrator`, "Unknown" öncesi). Tam iade edilmiş bir tahsilat bu kontrollerde hâlâ yer kaplıyor; hesap, ödeme alınmış olsa bile yeniden tahsilata kapanıyor. Bu görev yalnız bu üç gerçek üst sınır kontrolünü ortak kurala bağlar.

Doğrulama sonucu (kod okuma): `RecentSalesStore.cs` ve `BillMoneyGuard.ReadCollectedAsync` üst sınır kontrolü değil; birincisi kapanmış hesapların listesini gösterir, ikincisi zaten iadeleri düşerek tahsil edilmiş tutarı okur. Bu ikisi değiştirilmez.

## Owned surface

- `plan/v1/remediation/V1-RMD-1287-over-allocation-precheck-counts-refunded-tenders.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1287/**`
- Sınırlı ek — aşağıdaki yollar başka görevlerin sahipliğindedir; bu görev yalnız listelenen değişikliği yapar:

  - src/Host/Experience/Billing/ExternalCardTender.cs (V1-RMD-1287 öncesi harici kart yolu; `alreadyAllocated` ön kontrolü `PaymentSettlementRules.CountedAllocatedTotal` ile hesaplanır)
  - src/Modules/CustomerAccounts/BillCharges/AccountChargeHandler.cs (V14-ACC-003 sahipliğinde; `alreadyAllocated` ön kontrolü aynı kuralla hesaplanır; ödemeler zaten `_paymentRepository` ile okunabilir hale getirilir)
  - src/Modules/Payments/CardSettlement/CardSettlementOrchestrator.cs (V13-PAY-004 sahipliğinde; `allocated` hesabı aynı kuralla yapılır, mevcut `existingPayments` değişkeni kullanılır)
  - tests/Host/Experience/PaymentTender/ExternalCardTenderHttpTests.cs (yeni test ekleme; dizin PaymentTender görevleri sahipliğinde)
  - tests/Modules/CustomerAccounts/BillCharges/AccountChargeHandlerTests.cs (yeni test ekleme; V14-ACC-003 sahipliğinde)
  - tests/Modules/Payments/CardSettlement/CardSettlementOrchestratorTests.cs (yeni test ekleme; V13-PAY-004 sahipliğinde)

## In scope

1. Kırmızı (her üç kaynak için bir test, değişiklik öncesi): tam iade edilmiş bir tahsilattan sonra aynı hesaba yeni tahsilat kabul edilmeli; mevcut kod 409 `OVER_ALLOCATION` döner.
   - Harici kart: PaymentTender HTTP testi (iade edilmiş kart tahsilatı, sonra yeni harici kart tahsilatı 200).
   - Cari hesap: AccountChargeHandler testi (iade edilmiş ödeme, sonra cari yazma kabul).
   - Kart uzlaştırma: CardSettlementOrchestrator testi (iade edilmiş ödeme, sonra belirsiz (`Unknown`) tutar kabul).
2. Yeşil: üç ön kontrol `PaymentSettlementRules.CountedAllocatedTotal` ile hesaplanır; kısmi iade onaylı tutarla saymaya devam eder (V1-RMD-1286 testi korunur).
3. Regresyon: ilgili test projeleri (`ALKAROS.Host.Experience.PaymentTender.Tests` filtreli ve tam koşu bellek kuralına göre; `CustomerAccounts` ve `Payments` modül testleri) exit 0.
4. Mutasyonlar: (a) harici kart ön kontrolünü brüt `Sum`'a döndür, (b) cari hesap ön kontrolünü brüt `Sum`'a döndür; her biri hedef testi kırmızı yapar; `cp` ile geri alma ve `cmp` eşitliği.

## Out of scope

- `RecentSalesStore.cs` ve `BillMoneyGuard.ReadCollectedAsync` (üst sınır kontrolü değil; yukarıda doğrulandı).
- Migration, HTTP sözleşmesi, `src/Clients/**`.
- Kart tahsilatının gerçek sağlayıcı akışı (Token/QNB dış bağımlılık).

## Dependencies

- None

## Blocker

- Hesap ve mutabakat ceiling düzeltmeleri (AccountChargeHandler, CardSettlementOrchestrator) birim testleriyle kanıtlanamıyor: fixture projeleri identity şemasını içermiyor (42P01). Fixture projeleri bu görevin yüzeyinde değil; tam yüzeyli devir V1-RMD-1291. Bu görev, V1-RMD-1291 Done olduktan sonra ancak kapatılır.
## Acceptance evidence

- Kırmızı: üç yeni test değişiklik öncesi başarısız; `evidence/V1-RMD-1287/red-*.log` exit code ve beklenen/gerçek değerler kayıtlı.
- Yeşil: üç hedef test ve ilgili filtreli koşular exit 0; test sayıları kayda geçer.
- Mutasyonlar: (a) ve (b) hedefli testleri kırmızı yapar; `cp` ile geri alma ve `cmp` eşitliği kayda geçer.
- `evidence/V1-RMD-1287/RESULT.md` ve `REVIEWS.md`: `qa-backend` ve `qa-veritabani` bağımsız salt okunur incelemeleri.
- `python tools/plan-audit/plan_audit_tool.py validate` çıktısı, "Validation errors" satırı dahil.
- Semih senaryosu: hesap 200; kart ile 200 tahsil; iade; hesap yeniden açık; yeni tahsilat kabul edilir ve hesap kapanır.

## Handoff

- None
