# V1-RMD-1286 - İade edilmiş tahsilat tavanı: kasa ve EFT ön kontrolleri dahil tam yüzey

- Task ID: V1-RMD-1286
- Status: Done
- Assignee: claude-code-session_019vXeYXaBqRzc452EPJbuxS
- Work type: implementation
- Surface state: Existing

## Goal

V1-RMD-1285 yüzey eksikliğiyle Blocked kaldı: tavan iki yerde kopya hesaplanıyor. Repository (`SumAllocatedAsync`) ve GET tenders
yalnız kalan tutarı düzeltti; `CashTenderHandler` ve `EftTenderHandler` ön kontrolleri hâlâ tüm tahsisatların brüt toplamını alıyor,
bu yüzden iade edilmiş bir EFT'den sonra üçüncü tahsilat 409 Conflict ile reddediliyor. Bu görev tek kuralı
(`PaymentSettlementRules.CountsTowardSettlement`: yalnız `Approved` ve `PartiallyRefunded`) repository, kapanış, kalan tutar,
nakit ön kontrolü ve EFT ön kontrolü arasında paylaşır. Yeni kural dosyası `SettlementPolicy` dizininde yaşar (1285'in eski yolu
Blocked görevde kaldığı için çakışmaz).

## Owned surface

- `plan/v1/remediation/V1-RMD-1286-refunded-tender-ceiling-complete-surface.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1286/**`
- `src/Modules/Payments/SettlementPolicy/PaymentSettlementRules.cs` (yeni dosya; yeni dizin)
- Sınırlı ek — aşağıdaki yollar başka görevlerin sahipliğindedir; bu görev yalnız listelenen değişikliği yapar. Yeni test dosyası, sahibi olan `PaymentTender` test dizininin içinde olduğu için burada yazılır:

  - src/Modules/Payments/Allocations/Persistence/PostgresPaymentAllocationRepository.cs (V1-RMD-298, V1-RMD-409 ve V13-CSH-003 sahipliğinde; yalnız `SumAllocatedAsync` tek kurala bağlanır)
  - src/Modules/Billing/PaymentClosure/BillPaymentClosureCalculator.cs (V1-RMD-298 ve V1-RMD-522 sahipliğinde; yalnız inline statü filtresi değişir)
  - src/Host/DualScreen/DualScreenApplication.Payments.cs (V1-RMD-258, V1-RMD-1179 ve V1-RMD-1199 sahipliğinde; yalnız GET tenders içinde `allocatedTotal` hesabı)
  - src/Modules/Cash/TenderHandler/CashTenderHandler.cs (V13-CSH-003 ve V1-RMD-298 sahipliğinde; yalnız `alreadyAllocated` ön kontrolü kural üzerinden hesaplanır)
  - src/Modules/Payments/EftTender/EftTenderHandler.cs (V13-PAY ve V1-RMD-298 sahipliğinde; yalnız `alreadyAllocated` ön kontrolü kural üzerinden hesaplanır)
  - tests/Host/Experience/PaymentTender/RefundedTenderCeilingHttpTests.cs (yeni dosya; dizin PaymentTender görevleri sahipliğinde; `PaymentTenderHttpTests` partial sınıfının yardımcılarını kullanır; içerik `evidence/V1-RMD-1285/RefundedTenderCeilingHttpTests.cs.txt` ile aynıdır)

## In scope

1. Kırmızı: `ARefundedEftTender…` (EFT 100 + EFT 100; ikinci ödeme iade; kalan 200; EFT 100 kabul; kalan 100; EFT 100 kabul; kapanış) değişiklik öncesi başarısız (mevcut: remaining 100 beklenen 200).
2. Yeşil: iki test de geçer: `APartlyRefundedEftTender…` kısmi iade onaylı tutarla saymaya devam eder ve fazla tahsilat 409 döner.
3. Yeşil: nakit ve EFT ön kontrolleri aynı kuralla tavanı hesaplar; `PaymentSettlementRules` dışında statü listesi kalmaz.
4. Mutasyonlar: (a) EFT ön kontrolünü eski brüt toplama döndür, (b) `CountsTowardSettlement` içinde `PartiallyRefunded`'ı çıkar.

## Out of scope

- Nakit tahsilatının uçtan uca HTTP testi (kasa oturumu gerektirir); nakit yolu yalnız ön kontrol ve repository üzerinden doğrulanır, RESULT.md'de açıkça yazılır.
- Kart tahsilatı (onaylı kart yalnız manuel akışla oluşur), hesap iptali, `BillMoneyGuard`.
- Migration, HTTP sözleşmesi, `src/Clients/**`.

## Dependencies

- None

## Acceptance evidence

- Kırmızı: yeni test değişiklik öncesi başarısız; `evidence/V1-RMD-1286/red-*.log`.
- Yeşil: `dotnet build` ve PaymentTender testlerinde yeni testler `DisplayName~RefundedEftTender` filtresiyle geçer (filtre çalıştığı 1285 denemesinde doğrulandı); tam proje regresyonu tek seferde, bellek kontrolüyle.
- Mutasyonlar: (a) ve (b) hedefli testleri kırmızı yapar; her mutasyondan sonra `cp` ile geri alma ve `cmp` eşitliği.
- `evidence/V1-RMD-1286/RESULT.md` ve `REVIEWS.md`: `qa-backend` ve `qa-veritabani` bağımsız salt okunur incelemeleri.
- `python tools/plan-audit/plan_audit_tool.py validate` çıktısı, "Validation errors" satırı dahil.
- Semih senaryosu: hesap 300; EFT 100 ve EFT 100 alınır; ikinci EFT iade edilir; ekranda kalan 200 görünür; EFT 100 daha alınır; hesap kapanır.

## Handoff

- None

## Result

- Kanıt: `evidence/V1-RMD-1286/RESULT.md`, `REVIEWS.md`.
- Kırmızı ve yeşil: `ARefundedEftTender…` 0/2 → 2/2; PaymentTender tam koşu 129 geçti, 0 başarısız, OOM ile durdu; kalan testler ayrı koşuldu, geçti.
- Mutasyonlar: 2/2 öldü, dosyalar geri alındı ve `cmp` eşit.
- Açık takip: ExternalCardTender, AccountChargeHandler, CardSettlementOrchestrator ön kontrolleri ve RecentSalesStore/BillMoneyGuard ham toplamları yeni görevle ele alınmalı.
