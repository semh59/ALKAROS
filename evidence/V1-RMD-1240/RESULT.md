# V1-RMD-1240 sonucu

- Görev: "18 yaş sınırlı" yardım metni, NFC siparişinin mutfağa onaydan önce iletildiğini ve onaylanmazsa ayarlanan süre sonunda otomatik reddedildiğini söyleyecek şekilde değişti. Süre sayı olarak yazılmadı.
- Plan commit: `b4b1b8a8c` (1240 ve 1241 birlikte). InProgress baseline: `5737dd4e4`.

## Doğrulanan davranış (kod)

- Mutfağa önce iletim: `src/Host/Experience/NfcOrdering/NfcOrderingStore.cs` ~300-309 (yaş bayrağına bakmadan `SubmitOrderCommand`).
- Otomatik red: `src/Host/Experience/Orders/PendingOrderConfirmation/QrOrderExpiryHostedService.cs` ~150-158; süre `src/Modules/Settings/QrOrderExpiry/QrOrderExpirySetting.cs` ile ayarlanır (varsayılan 5 dakika), metinde sayı yok.

## Değişiklik

- `CatalogWorkspace.tsx`: yalnız yardım metni değişti; `id` ve `aria-describedby` aynen.
- `CatalogWorkspace.age-restricted.test.tsx`: metin testi yeni tam metni bekliyor.

## Sonuçlar

- Kırmızı: `red-client.txt`, 1 başarısız, 4 başarılı (metin testi).
- Yeşil: `green-client-catalog.txt` 61/61; `green-lint.txt` ve `green-typecheck.txt` exit 0.
- Client build gate (`--base 5737dd4e4`): exit 0.
- Mutasyon: M1 (eski metin) 1 başarısız, cmp eşit geri alındı; M2 (`aria-describedby` yok) 1 başarısız, cmp eşit geri alındı.
- İncelemeler: qa-frontend ve qa-ux-tasarim, kapanışı engelleyen bulgu yok. Ayrıntı `REVIEWS.md`.

## Artık kalanlar (yeni görev gerektirir)

- Ayar adı "QR siparişi onay bekleme süresi" NFC'yi de kapsıyor; ayar adı başka modülde.
- Metin donmuş plan gövdesinde: red mutfak kalemlerini iptal ettiği ve rezervasyonun süresi cümlesi sonunda belirsiz; "mutfak biletinde" ile "mutfak fişi" terimi sözlükte yok.
