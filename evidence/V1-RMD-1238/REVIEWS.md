# V1-RMD-1238 incelemeleri

Bağımsız salt okunur iki inceleme (qa-frontend, qa-ux-tasarim).

## qa-frontend: düzeltme gerekli (Orta 1), artık kalan olarak kaydedildi

- Orta 1 (doğrulandı): metin "NFC siparişi otomatik kabul edilmez: sipariş garson onayını bekler" diyor, ama NFC siparişi onaydan önce mutfağa iletiliyor (`NfcOrderingStore.cs:294-303`, "doğrudan mutfağa iletildi"). Sipariş durumu cümlesi doğru; mutfağın hazırlığa başladığı bilgisi eksik. Karar: düzeltme metni plan gövdesini (kabul koşulu ve test beklentisi) değiştirir; baseline sonrası gövde donmuştur. Bu bir kapsam değişikliğidir, yeni plan gerektirir. Artık kalan olarak kaydedildi.
- Düşük 2 (doğrulanmadı, ama kod okuması tutarlı): onaylanmayan NFC siparişi, mutfak kalemine başlanmadıysa 5 dakika (varsayılan, ayarlanabilir) sonra otomatik reddedilir (`QrOrderExpiryHostedService.cs:150-158`). Metin bunu söylemiyor. Aynı artık kalan grubunda.
- Düşük 3 ("bu durumda" fazlalığı): plan gövdesi donmuş; metinde değişmedi.
- Temiz: otomatik kabul ve rezervasyon, yazıcı etkisi, aria-describedby eşleşmesi, test gücü, Türkçe.

## qa-ux-tasarim: onay (kritik/yüksek/orta yok)

- Düşük 1 (mutfağa gidiş) ve Düşük 1 gerekçesi qa-frontend Orta 1 ile aynı konu; artık kalan.
- Düşük 2 ("bu durumda"), Düşük 3 ("mutfak biletinde" / "mutfak fişi" terimi): donmuş gövde; artık kalan.
- Düşük 4 (çıktıda "18" yazmaması, "YAS KONTROLU GEREKLI" ifadesi): metnin kapsamı dışında; artık kalan.
- Düşük 5 (yarım porsiyon kutusunda aria-describedby eksik): V1-RMD-803 kapsamı; artık kalan.
