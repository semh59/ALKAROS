# V1-RMD-1211 sonuç

- Görev: Cari hesap, vade ve saklama para mesajlarında TL biçimini "₺40,00" yap
- Değişen ürün dosyaları:
  - `src/Modules/CustomerAccounts/CreditTerms/CreditTermsCreditPolicy.cs` (vade ve kredi limiti mesajları)
  - `src/Modules/CustomerAccounts/Retention/OutstandingBalanceRetentionGuard.cs` (borç ve alacak mesajı)
  - `src/Host/Experience/CustomerAccounts/DualScreenApplication.CustomerAccounts.cs` (tahsilat fazlası mesajı, `FormatLira` kullanır; kullanılmayan `System.Globalization` using kaldırıldı)
- Değişen test dosyaları: `AccountChargeHandlerTests.cs`, `OutstandingBalanceRetentionGuardTests.cs`, `CustomerAccountsHttpTests.cs`

## Ortak yardımcı kararı

- `FormatLira` (Host) modül koduna erişemez; modül sınırı (Host'a referans yasağı) bunu engeller. BuildingBlocks'ta para yardımcısı yok.
- Modüller kendi içinde `₺` + `N2` (tr-TR) biçimini kullanır. Host `FormatLira` kullanır.
- Risk: üç ayrı biçimlendirici kaldı (Host `FormatLira`, CreditTerms `Money`, Retention inline). Tek kaynak için ortak çekirdek gerekir; bu görev kapsamı dışında.

## Kırmızı ve yeşil

- Kırmızı: `evidence/V1-RMD-1211/red-module.log`, `red-host.log` (`exit.txt`: MODULE_TEST=1, HOST_TEST=1).
- Yeşil: `green-module.log` 24/24, `green-host.log` 40/40 (`exit-green.txt`: tüm exit 0).
- Son temizlik: `final-host-build.log` exit 0 (kullanılmayan using kaldırıldıktan sonra).

## Mimari testi

- `arch-build.log` ve `arch-test.log` (`ModuleBoundaries` filtresi): `mutants-1211-summary.txt` içinde `ARCH_BUILD=0 ARCH_TEST=0`.

## Mutasyon (`mutants-1211-summary.txt`)

| Mutant | Değişiklik | Sonuç |
|---|---|---|
| M1 vade-without-lira-prefix | vade mesajında `₺` kaldırıldı, `TL` sonekine çevrildi | öldü: 1 test kırmızı (23/24 geçti) |
| M2 retention-credit-tl-suffix | saklama alacak mesajında `₺` kaldırıldı, `TL` sonekine çevrildi | öldü: 1 test kırmızı (23/24 geçti) |

- Öldürülen: 2/2. Her mutantta `cp` yedeği + `sed` + `cmp` ile geri alma (`RESTORED`), son `FINAL_RESTORE_OK`.
- Kredi limiti ve Host tahsilat fazlası mesajları için ayrı mutant koşulmadı; ilgili testler kırmızı-yeşil döngüsünde doğrulandı.

## Ürün hatası

- Yok. Kırmızı testler yalnız beklenen metin farkını gösterdi.

## Açık riskler

- Kredi limiti (`CreditTermsCreditPolicy`) ve Host tahsilat mesajı için mutant kanıtı yok.
- Cashier JS aria-label "Kredi limiti (TL)" bu görevin kapsamı dışında bırakıldı.
- Üç ayrı para biçimlendirici (yukarıda).
