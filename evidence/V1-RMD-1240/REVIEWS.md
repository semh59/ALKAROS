# V1-RMD-1240 incelemeleri

Bağımsız salt okunur iki inceleme (qa-frontend, qa-ux-tasarim). Build ve test çalıştırılmadı.

## qa-frontend: kritik, yüksek, orta yok

- Düşük 1 (artık kalan): "ayarlanan süre" adı yalnız "QR" içeriyor (`management-settings-history/models.ts:20`), ama süre NFC siparişine de uygulanıyor. Ayar adı başka modülün yüzeyinde; bu görevde değişmez.
- Düşük 2 (artık kalan): dört cümle, biraz uzun. Metin donmuş plan gövdesinde tanımlı; değişmedi.
- Doğrulanan: mutfağa önce iletim (`NfcOrderingStore.cs` ~300-309), otomatik kabul edilmeme (~321), otomatik red koşulu (`QrOrderExpiryHostedService.cs` ~150-158), boş masa rezervi (~137, ~218-233), sabit sayı yok, Türkçe, `aria-describedby` eşleşmesi.

## qa-ux-tasarim: engelleyici bulgu yok

- Orta 1 (artık kalan): "ayarlanan süre" ayarının adı ("QR siparişi onay bekleme süresi") NFC'yi de kapsadığını göstermiyor. Ayar adı bu görevin kapsamı dışında.
- Düşük 2 (artık kalan): "onaylamazsa" ve "mutfak siparişin" ifadesi karışık okunabilir. Donmuş gövde; değişmedi.
- Düşük 3 (artık kalan): red mutfak kalemlerini de iptal eder; metin bunu söylemiyor. Metin yanlış değil, eksik. Donmuş gövde.
- Düşük 4 (artık kalan): rezervasyonun ne zaman başlayıp bittiği cümle sonunda belirsiz. Donmuş gövde.
- Düşük 5 (artık kalan): "mutfak biletinde" ve "mutfak yazıcısı çıktısı" terimleri aynı kavram için iki kez kullanılıyor; sözlükte yok. Önceki tutarsızlık, bu değişiklikten önce vardı.
- Temiz: davranış doğruluğu, "otomatik reddedilir" kapsamı, İngilizce sızıntı (§4), "Rezerve" terimi, yazım.

## Karar

Frontend ve UX incelemelerinde kapanışı engelleyen bulgu yok. Donmuş plan gövdesini değiştiren veya başka modülü etkileyen maddeler artık kalan olarak kaydedildi; yeni görev gerektirir.
