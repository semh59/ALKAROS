# V1-RMD-1282 - İade edilen tahsilat hesabın tahsilat tavanını kilitlememeli

- Task ID: V1-RMD-1282
- Status: Blocked
- Assignee: claude-code-session_019vXeYXaBqRzc452EPJbuxS
- Work type: implementation
- Surface state: Existing

## Goal

Tahsilat tavanı (`PostgresPaymentAllocationRepository.SumAllocatedAsync`) ve kasiyer ekranındaki kalan tutar (`DualScreenApplication.Payments.cs` GET tenders) hesabın bütün tahsisat satırlarını toplar; tamamen iade edilmiş (`Refunded`) bir ödemenin satırı da "tahsil edildi" sayılır. Sonuç: hesap 300, nakit 100 ve kart 100 onaylı; kart tamamen iade edilir; kasiyer 100 daha tahsil eder (kabul edilir), bir 100 daha tahsil etmek isteyince `OVER_ALLOCATION` ile reddedilir, hesap ise `NotFullyAllocated` olarak açık kalır ve iptal de para olduğu için reddedilir. Kapanış hesabı (`BillPaymentClosureCalculator`) yalnız `Approved` ve `PartiallyRefunded` ödemeleri sayar. Tek kural tanımlanır (`PaymentSettlementRules.CountsTowardSettlement`) ve tavan, kalan tutar ve kapanış onu kullanır; kopya yoktur. Kısmi iade edilmiş ödeme onaylanmış tutarıyla saymaya devam eder.

## Owned surface

- `plan/v1/remediation/V1-RMD-1282-refunded-tender-frees-allocation-ceiling.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1282/**`
- `src/Modules/Payments/Settlement/PaymentSettlementRules.cs` (yeni dizin; başka görevin sahipliğinde değil)
- Sınırlı ek — aşağıdaki yollar başka görevlerin sahipliğindedir; bu görev yalnız listelenen değişikliği yapar. Yeni test dosyaları, sahibi olan test dizinlerinin içinde olduğu için burada yazılır:

  - tests/Modules/Payments/Allocations/Persistence/PaymentRefundCeilingTests.cs (yeni dosya; dizin V13-ALC-001 sahipliğinde)
  - tests/Modules/Billing/PaymentClosure/PaymentSettlementRulesClosureTests.cs (yeni dosya; dizin V13-ALC-002 sahipliğinde)
  - src/Modules/Payments/Allocations/Persistence/PostgresPaymentAllocationRepository.cs (V1-RMD-298, V1-RMD-409 ve V13-CSH-003 sahipliğinde; yalnız `SumAllocatedAsync` tek kurala bağlanır)
  - src/Modules/Billing/PaymentClosure/BillPaymentClosureCalculator.cs (V1-RMD-298 ve V1-RMD-522 sahipliğinde; yalnız inline statü filtresi `PaymentSettlementRules` ile değişir)
  - src/Host/DualScreen/DualScreenApplication.Payments.cs (V1-RMD-258, V1-RMD-1179 ve V1-RMD-1199 sahipliğinde; yalnız GET tenders içinde `allocatedTotal` ve `remaining` hesabı)
  - tests/Modules/Payments/Allocations/Persistence/PaymentAllocationTests.cs (yalnız gerekirse mevcut testin yeni kuralla çelişen beklentisi düzeltilir)

## In scope

1. Kırmızı (kod değişmeden): hesap 300; nakit 100 onaylı tahsis; kart 100 onaylı tahsis; kart ödemesi `Refunded` yapılır; nakit 100 tahsis başarılı; ardından 100 tahsis `OverAllocationException` almalı (test başarısız olmalı).
2. Aynı sıra EFT ve kart için de: tahsisat yolu üç yöntemde ortaktır; test her yöntemi ayrı veri satırıyla kilitler.
3. Yeşil: kalan 200 hesapta tahsisat başarılı; üç tahsis sonunda `BillPaymentClosureCalculator` `NotFullyAllocated` blocker'ını düşürür ve kapanış `PaymentSatisfied` olur.
4. Kısmi iade (`PartiallyRefunded`) tavanda onaylı tutarıyla kalır.
5. Mutasyonlar: (a) repository'de statü filtresini kaldır, (b) `CountsTowardSettlement` kuralını ters çevir.

## Out of scope

- Hesap iptali ve kalem iadesi kuralları (`BillMoneyGuard.ReadCollectedAsync` dahil; onların para ölçümü ayrı).
- Kart uzlaştırma ve manuel kart onayı akışları.
- Yeni migration, yeni HTTP sözleşmesi, istemci (`src/Clients/**`) değişikliği.

## Dependencies

- None

## Blocker

- Kanıt: `evidence/V1-RMD-1282/red-allocation-repo.log` ve `evidence/V1-RMD-1282/blocked-proof-fixture-test.diff`. `PostgresPaymentAllocationRepositoryTests` yalnız migration 120/121/123 ve bağımlı tabloları kuran hafif fixture'da çalışır (`tests/Modules/Payments/Allocations/Persistence/Fixtures`); `V1-RMD-507/182-payment-reversals.up.sql` bu fixture'a girmediği için `Refunded`/`PartiallyRefunded` onaylı ödeme kalıcı yapılamaz (`ck_payments_status_approved_amount_pairing` ihlali). Defect repository seviyesinde kurulamadı; test yüzeyi (fixture ve HTTP test dizini) baştan eksik.
- Yedek: tam yüzeyli görev V1-RMD-1285 olarak planlandı; ancak aynı `src/Modules/Payments/Settlement/PaymentSettlementRules.cs` yolu iki göreve verildiği için plan doğrulaması (`SURFACE_DUPLICATE`) geçmedi ve 1285 commit'i geri alındı (`evidence/V1-RMD-1282/revert-1285.log`). Yedek görev yeniden planlanmalı.

## Acceptance evidence

- Kırmızı: yeni testler değişiklik öncesi başarısız; `evidence/V1-RMD-1282/red-*.log` exit code kayıtlı.
- Yeşil: `dotnet test` ile `ALKAROS.Payments.Allocations.Persistence.Tests`, `ALKAROS.Billing.PaymentClosure.Tests` ve `ALKAROS.Host.Experience.PaymentTender.Tests` exit 0; test sayıları kayda geçer.
- Mutasyonlar: (a) ve (b) hedefli testleri kırmızı yapar; her mutasyondan sonra `cp` ile geri alma ve `cmp` eşitliği kayda geçer.
- `evidence/V1-RMD-1282/RESULT.md` ve `REVIEWS.md`: `qa-backend` ve `qa-veritabani` bağımsız salt okunur incelemeleri, gerçek çıktıdan.
- `python tools/plan-audit/plan_audit_tool.py validate` çıktısı, "Validation errors" satırı dahil.
- Semih senaryosu: hesap 300; nakit 100 ve kartla 100 alınır; kart iade edilir; kalan 200 ekranda görünür; 100 daha alınır; kalan 100 ekranda görünür ve son 100 alınınca hesap kapanır.

## Handoff

- None
