# V1-RMD-1285 - İade edilmiş tahsilat tavanı: tam yüzeyli yedek görev (V1-RMD-1282 yerine)

- Task ID: V1-RMD-1285
- Status: Blocked
- Assignee: claude-code-session_019vXeYXaBqRzc452EPJbuxS
- Work type: implementation
- Surface state: Existing

## Goal

V1-RMD-1282 yüzey eksikliği nedeniyle Blocked kaldı: `PostgresPaymentAllocationRepositoryTests` yalnız migration 120/121/123 ile kurulan
hafif şemada çalışır ve iade edilmiş bir ödemeyi (`Refunded`/`PartiallyRefunded` + onaylı tutar) kalıcı yapamaz
(`ck_payments_status_approved_amount_pairing`). Bu görev hatayı tam migration şemasında, HTTP tender yolunda yeniden
kilitler ve düzeltir: hesap 200, EFT 100 + EFT 100 onaylı; ikinci EFT iade edilir (ödeme `Refunded`, reversal kaydı);
kalan tutar 200 görünmeli; EFT 100 daha kabul edilmeli; kalan 100 görünmeli. Tavan (`PostgresPaymentAllocationRepository`),
kalan tutar (`DualScreenApplication.Payments.cs` GET tenders) ve kapanış (`BillPaymentClosureCalculator`) tek kuralı
(`PaymentSettlementRules.CountsTowardSettlement`: yalnız `Approved` ve `PartiallyRefunded`) kullanır; kopya yoktur.

## Owned surface

- `plan/v1/remediation/V1-RMD-1285-refunded-tender-ceiling-full-surface-replacement.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1285/**`
- `src/Modules/Payments/SettlementRules/PaymentSettlementRules.cs` (yeni dosya; yeni dizin)
- Sınırlı ek — aşağıdaki yollar başka görevlerin sahipliğindedir; bu görev yalnız listelenen değişikliği yapar. Yeni test dosyası, sahibi olan `PaymentTender` test dizininin içinde olduğu için burada yazılır:

  - src/Modules/Payments/Allocations/Persistence/PostgresPaymentAllocationRepository.cs (V1-RMD-298, V1-RMD-409 ve V13-CSH-003 sahipliğinde; yalnız `SumAllocatedAsync` tek kurala bağlanır: payment statüsü join ile okunur, sayım `PaymentSettlementRules` ile yapılır)
  - src/Modules/Billing/PaymentClosure/BillPaymentClosureCalculator.cs (V1-RMD-298 ve V1-RMD-522 sahipliğinde; yalnız inline statü filtresi `PaymentSettlementRules.CountsTowardSettlement` ile değişir)
  - src/Host/DualScreen/DualScreenApplication.Payments.cs (V1-RMD-258, V1-RMD-1179 ve V1-RMD-1199 sahipliğinde; yalnız GET tenders içinde `allocatedTotal` ve `remaining` hesabı)
  - tests/Host/Experience/PaymentTender/RefundedTenderCeilingHttpTests.cs (yeni dosya; dizin V1-RMD-258 ve diğer PaymentTender görevleri sahipliğinde; `PaymentTenderHttpTests` partial sınıfının yardımcılarını kullanır)

## In scope

1. Kırmızı (kod değişmeden): EFT 100 + EFT 100 onaylanır; ikinci ödeme `ApplyRefund` ile `Refunded` yapılıp reversal kaydedilir; GET tenders kalanı 200 bekler (mevcut kod 100 döner); EFT 100 daha kabul bekler (mevcut kod 409 `OVER_ALLOCATION` döner). Test başarısız olmalı.
2. Yeşil: tavan ve kalan tutar yalnız onaylı/kısmi iade edilmiş ödemelerin tahsisatlarını sayar; son tahsilat sonrası hesap kapanır (`Paid`), ödeme özeti kalanı 0 gösterir.
3. Kısmi iade (`PartiallyRefunded`) onaylı tutarıyla sayılmaya devam eder (aynı testte ikinci senaryo).
4. Mutasyonlar: (a) repository'de statü filtresini kaldır, (b) `CountsTowardSettlement` içinde `PartiallyRefunded`'ı çıkar.

## Out of scope

- Nakit ve kart tahsilatının uçtan uca HTTP testi (nakit kasa oturumu, kart uzlaştırma); bunlar aynı `AllocateAsync` yolunu kullanır ve sonuçta yalnız bu yol değişir. Kapsam dışı kalan yöntemler RESULT.md'de açıkça yazılır.
- Hesap iptali, kalem iadesi, `BillMoneyGuard` ölçümü.
- Migration değişikliği, yeni HTTP sözleşmesi, `src/Clients/**`.

## Dependencies

- None

## Blocker

- Kanıt: `evidence/V1-RMD-1285/red-filtered` kırmızısı (`red-http-filtered.log`): `ARefundedEftTender…` remaining beklenen 200, gerçek 100. Yama denemesi (`partial-fix.diff`) sonrası kalan 200 görünüyor, ancak üçüncü EFT tahsilatı 409 Conflict dönüyor (`green-filtered.log`).
- Neden: `src/Modules/Cash/TenderHandler/CashTenderHandler.cs` (~126) ve `src/Modules/Payments/EftTender/EftTenderHandler.cs` (~133) tavanı brüt `Sum` ile ön-kontrol eder; bu iki dosya bu görevin yüzeyinde yok. Yüzey eksik.
- Yedek: V1-RMD-1286 tam yüzeyle planlanır (kanıt: `evidence/V1-RMD-1285/blocked-surface-proof.txt`).

## Acceptance evidence

- Kırmızı: yeni test değişiklik öncesi başarısız; `evidence/V1-RMD-1285/red-*.log` exit code kayıtlı.
- Yeşil: `dotnet test` ile `ALKAROS.Host.Experience.PaymentTender.Tests`, `ALKAROS.Billing.PaymentClosure.Tests` ve `ALKAROS.Payments.Allocations.Persistence.Tests` exit 0; test sayıları kayda geçer.
- Mutasyonlar: (a) ve (b) hedefli testleri kırmızı yapar; her mutasyondan sonra `cp` ile geri alma ve `cmp` eşitliği kayda geçer.
- `evidence/V1-RMD-1285/RESULT.md` ve `REVIEWS.md`: `qa-backend` ve `qa-veritabani` bağımsız salt okunur incelemeleri, gerçek çıktıdan.
- `python tools/plan-audit/plan_audit_tool.py validate` çıktısı, "Validation errors" satırı dahil.
- Semih senaryosu: hesap 300; EFT 100 ve EFT 100 alınır; ikinci EFT iade edilir; ekranda kalan 200 görünür; 200 daha alınır; hesap kapanır.

## Handoff

- None
