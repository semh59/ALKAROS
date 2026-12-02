# V1-RMD-1208 sonuç

Kök neden: Kasiyer sunucu hata metinleri (`FormatLira`) tutarı `40,00 ₺` (sonda ₺) yazıyordu; proje standardı `₺40,00` (önde).

Değişiklik:
- `FormatLira` tek ortak yardımcı: `"₺" + N2 (tr-TR)`. Kullanım noktaları: TENDER_OVER_ALLOCATION ve benzeri sunucu hata metinleri.
- `CustomerDisplayPaymentProgress.BillRefundedMessage` satır içi biçimi kaldırıldı, `FormatLira` kullanıyor (1206 davranışı korunur).
- Testler: `PaymentTenderHttpTests` (`₺40,00` beklenir), `split-payment-failures.test.js` (fikstür metni `₺40,00'yi`).

Kanıt:
- Kırmızı: `red.log`, 1/1 başarısız (eski biçim).
- Yeşil: `green-dotnet.log` PaymentTenderHttpTests 101/101; `green-dotnet-mc.log` CustomerDisplayStatementTests 27/27; `green-vitest.log` split-payment-failures 17/17.
- Mutant: 3/3 öldürüldü (`mutants.txt`): M1 sonda ₺, M2 InvariantCulture, M3 ₺ yok. Her biri `cp` ile geri alındı, `cmp` ile doğrulandı.
- Diff: `diff.patch`.

Ürün hatası: yok.
Kapsam dışı (bildirildi): `TL` son ekli cari hesap mesajları (`CustomerAccounts`, `CreditTerms`, `OutstandingBalanceRetentionGuard`) değişmedi.
Not: split-payment-failures testi sunucu metnini fikstür olarak besler; ürün biçimini kanıtlamaz, biçimi kilitleyen asıl test PaymentTenderHttpTests'tir.
