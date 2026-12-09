# V1-RMD-1279 sonuç kanıtı

Başlangıç commit'i (`--base`): 19c94a003 (InProgress baseline). Kod commit'i: f1312c04f.

## Değişiklik

- `src/Modules/Invoicing/Generation/OrderInvoices/SellerProfile.cs`: `Problems()` içinde VKN için `CustomerTaxIdentity.IsValidVkn(TaxIdNumber ?? "")` kontrolü eklendi. Geçersizse `TaxIdNumber` sorunu döner. Hash: `sellerprofile-sha256.txt`.
- `tests/Modules/Invoicing/Generation/SellerProfileTests.cs`: veri satırı `1234567891` (geçersiz sağlama basamağı).
- `tests/Host/Experience/QnbCredentialSettings/SellerProfileSettingsHttpTests.cs`: geçersiz VKN için 400 `VALIDATION_FAILED`, Türkçe mesaj ve `taxIdNumber` alanı testi.

## Kırmızı, yeşil, mutasyon

| Kontrol | Sonuç | Kanıt |
|---|---|---|
| Kırmızı: birim (kod öncesi) | exit 1, 1 başarısız / 14 | `red-invoicing-unit.log` |
| Kırmızı: HTTP (kod öncesi) | exit 1, 1 başarısız / 4 | `red-http.log` |
| Yeşil: Invoicing Generation tam test | exit 0, 46/46 | `green-invoicing-unit.log` |
| Yeşil: QNB settings HTTP tam test | exit 0, 18/18 | `green-http.log` |
| M1 sağlama kaldırıldı (`&& false`) | exit 1, 1 başarısız / 14; cp geri alma + cmp eşit | `mutation-1-checksum-removed.log` |
| M2 kontrol ters çevrildi | exit 1, 9 başarısız / 14; cp geri alma + cmp eşit | `mutation-2-check-inverted.log` |

Build: iki test projesi `-m:1 -p:UseSharedCompilation=false` ile exit 0 (uyarı 0, hata 0). Ardından `dotnet clean` ve `dotnet build-server shutdown`.

## Kabul

- Idempotency kodu (V1-RMD-478) değişmedi.
- Takip (bu görev kapsamı dışı): satıcı TCKN'sinde sağlama basamağı kontrolü yok.
