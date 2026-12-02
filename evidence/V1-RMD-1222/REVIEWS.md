# V1-RMD-1222 bağımsız incelemeler (salt okunur)

## qa-dokuman-bagimlilik
Kritik/yüksek yok. Düzeltildi: Docker'da `127.0.0.1` konteynerin kendisi (`host.docker.internal` yazılmalı); "127.x.x.x" ifadesi; `localhost` istisnası; ad biçimi kuralları; sınama aracının adres kuralını denetlemediği. Açık bırakıldı: `KitchenOperationsStore.cs:409,414` yorum ve hata metni (yüzey dışı, sonraki görev); istemci ayarları ekranı (`isPrinterAddress`) yalnız sözdizimi kontrol eder, sunucu reddi değişmedi.

## qa-guvenlik-yetki
Kritik/yüksek yok. Düzeltildi: belgeye loopback kabulünün sınırı eklendi (sunucunun kendi portları ve yerel ağdaki cihazlara ham bayt gönderilebilir; canlıda 127.0.0.1/localhost kullanılmamalı). Açık: 127.x aralığı ve localhost kabulü koordinatör kararı (1219'dan beri).

## Doğrulanamayan
- `host.docker.internal`'ın IPv6 (AAAA) kaydı döndürmesi durumunda kod adresi reddeder; ortamda denenmedi.
