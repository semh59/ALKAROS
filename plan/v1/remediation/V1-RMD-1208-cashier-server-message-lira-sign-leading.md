# V1-RMD-1208 - Kasiyer ekranı sunucu hata metinlerinde tutar "₺40,00" biçiminde yazılır (₺ önde)

- Task ID: V1-RMD-1208
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

Kasiyer ekranına giden sunucu hata metinlerindeki tutar `40,00 ₺` yerine proje standardındaki `₺40,00` biçiminde yazılır (`docs/CASHIER_UI_RULES.md` §6; V1-RMD-1206 ile müşteri ekranı aynı biçime geçti). Örnek sonuç: `Tutar kalan ₺40,00'yi aşıyor.` Tek ortak yardımcı `DualScreenApplication.FormatLira` olarak kalır; değişiklik yalnız onda yapılır ve `CustomerDisplayPaymentProgress.BillRefundedMessage` bu yardımcıyı kullanacak şekilde sadeleştirilir (1206'da eklenen satır içi biçim kaldırılır). Sonuç: tüm `FormatLira` çağrı noktaları (`TENDER_OVER_ALLOCATION` ve benzeri) ve müşteri iade iletisi tek kuraldan `₺` önde yazar.

## Owned surface

- `evidence/V1-RMD-1208/**`
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/Host/DualScreen/DualScreenApplication.Payments.cs
  - src/Host/DualScreen/CustomerDisplayPaymentProgress.cs
  - tests/Host/Experience/PaymentTender/PaymentTenderHttpTests.cs
  - tests/Clients/StaticApps/split-payment-failures.test.js
- Bu görev, başka bir task'ın owned surface alanını değiştiremez.

## In scope

1. Kırmızı test önce: `PaymentTenderHttpTests` içinde `TENDER_OVER_ALLOCATION` mesajı `₺40,00` bekler; `split-payment-failures.test.js` sunucu metnini `Tutar kalan ₺40,00'yi aşıyor.` olarak besler ve bekler.
2. Düzeltme: `FormatLira` çıktısı `₺` + `N2` (tr-TR) olur; `BillRefundedMessage` `FormatLira` kullanır.
3. Mutasyon (`cp` + `cmp`): eski sonda-₺ biçimi ve `InvariantCulture` (ondalık nokta) mutantları öldürülür.
4. İki bağımsız qa incelemesi.

## Out of scope

- `TL` son ekli cari hesap mesajları (`CustomerAccounts`, `CreditTerms`, `OutstandingBalanceRetentionGuard`; ör. `40,00 TL borcunu aşıyor`). Bunlar `₺` sonda değil, `TL` yazar; ayrı bir biçim kararı gerektirir ve bu görevde değişmez.
- Fiş (yazıcı) tutar biçimi; istemci tarafı `formatMoney` çizimleri; iade hesabı.
- Cümle eki (`'yi`) değişmez; yalnız simge konumu değişir.

## Dependencies

- V1-RMD-1206

## Acceptance evidence

1. Kırmızı, yeşil ve mutant çıktıları (`evidence/V1-RMD-1208/`); her mutant için kırılan test adları.
2. `PaymentTenderHttpTests` ve `CustomerDisplayStatementTests` (1206 iade iletisi) yeşil; `split-payment-failures.test.js` yeşil.
3. İki bağımsız qa-* incelemesi.
4. Elle senaryo: kasiyer ekranında 40 TL fazla tahsilat denenir; hata metni `Tutar kalan ₺40,00'yi aşıyor.` biçiminde görünür.

## Handoff

- None
