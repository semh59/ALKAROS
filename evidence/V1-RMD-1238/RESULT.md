# V1-RMD-1238 sonucu

- Görev: "18 yaş sınırlı" kutusunun yardım metni, kodda doğrulanan iki etkiyi (mutfak bileti/yazıcı uyarısı, NFC garson onayı ve boş masanın rezervi) söyleyecek şekilde değişti; kutu `aria-describedby` ile yardım metnine bağlandı.
- Plan commit: `b1c20dd8e` (1238 ve 1239 birlikte). Baseline: `010cf35d0`.

## Doğrulanan davranış (kod)

- Mutfak bileti: `KitchenOrderSubmissionDispatcher.cs:147,182` bilet kalemini işaretler; `EscPosTicketFormatter.cs:100` "YAS KONTROLU GEREKLI" basar; üretimde `KitchenPrintDispatchHostedService.cs:188` üzerinden çağrılır.
- NFC: `NfcOrderingStore.cs:310-321` bayraklı sepette otomatik kabulü yapmaz; sipariş `PendingConfirmation` (garson onayı) kalır.
- Masa: `NfcOrderingStore.cs:137,218-233` masa boşken (`selfCheckIn`) bayraklı sepette `Reserved` yazar; masa doluysa değişmez.

## Değişiklik

- `CatalogWorkspace.tsx`: kutuya `aria-describedby="catalog-age-restricted-hint"`; yardım metni (small, `id="catalog-age-restricted-hint"`) yeni cümleye değişti.
- `CatalogWorkspace.age-restricted.test.tsx`: 2 yeni test (aria bağlantısı; metnin tam değeri).

## Sonuçlar

- Kırmızı (düzeltme öncesi): `red-client.txt`: 2 başarısız, 3 başarılı.
- İncelemeler: qa-frontend düzeltme gerekli (artık kalan, aşağıda), qa-ux-tasarim onay. Ayrıntı `REVIEWS.md`.
- Yeşil: `green-client-catalog.txt`: `src/features/catalog` 4 dosya, 61/61 test; `green-lint.txt` exit 0; `green-typecheck.txt` exit 0.
- Client build gate (`--base 010cf35d0`): exit 0 (`client-build-gate.txt`).
- Mutasyon: M1 (aria-describedby kaldırıldı) 1 başarısız, cmp eşit geri alındı; M2 (eski metin) 1 başarısız, cmp eşit geri alındı (`mutation-m1*.txt`, `mutation-m2*.txt`).
- Allowlist: değişen yollar iki izinli dosya ve `evidence/V1-RMD-1238/` (`changed-files.txt`).

## F0235 notu (menu sayacı sıralaması)

- Üretilemedi. `DailyMenuCounterEventConsumer.cs` her durum olayında önce Reserved, sonra terminal uygular; Reserved insert idempotent. Mevcut `ADeliveryThatArrivesTwiceOrOutOfOrderChangesTheCountersOnce` testi 3/3 eşleşen testle yeşil koştu (düzeltme yok).
- Artık kalan: projektörün doğrudan çağrısı sıra duyarlı (üretimde çağıran yok); rebuild'in eşzamanlı Apply ile yarışı (rebuild kilitsiz) doğrulanmadı.

## Artık kalanlar

- Açık (qa-frontend Orta 1, doğrulandı): NFC onayını "garson onayını bekler" diyen metin, siparişin onaydan önce mutfağa iletildiğini ve onaysız siparişin 5 dakika sonra otomatik reddedildiğini söylemez. Düzeltme donmuş plan gövdesini değiştirir; yeni plan gerektirir.
- Yarım porsiyon kutusu aynı `aria-describedby` eksiğini taşır; V1-RMD-803 kapsamında, değişmedi.
