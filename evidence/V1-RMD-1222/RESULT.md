# V1-RMD-1222 sonuç

- Değişen dosya: `docs/operations/yazici-test-ortami.md` (yalnız bu dosya; `docs/qa/device-browser-test-plan.md` adres kuralı içermediği için değiştirilmedi).
- Değişiklik: §2.4 adım 2 ve "Adres biçimi" notu yeni kuralla hizalandı (ad bağlantı anında özel IPv4'e çözülmeli; loopback/halka açık çözüm reddedilir; `localhost` istisnası; IP için özel IPv4 veya 127.x.x.x; halka açık ve 169.254.x.x reddedilir; ad biçimi kuralları; IPv6 reddi). Ek düzeltmeler: Docker içinde `127.0.0.1` konteynerin kendisidir (`host.docker.internal` yazılmalı); `printer-check` adres politikasını uygulamaz (sorun giderme maddesi).
- Kanıt: `diff.patch` (yapısal diff), `grep-rules-after.txt` ve `grep-docs-all.txt` (kural cümleleri), `before.md` (önceki hali).
- Kod eşleştirmesi (kural → kod): `TcpEscPosPrinterTransport.cs` `PrinterEndpointGuard`, `CashDrawerSettings.cs` `IsValidPrinterHost` (V1-RMD-1219 ve V1-RMD-1221 testleri).
- İncelemeler: `REVIEWS.md`.
- Doğrulanmayanlar: `host.docker.internal` adının hedef kurulumda yalnız özel IPv4'e çözüldüğü çalıştırılarak denenmedi; istemci ayarları ekranının (`isPrinterAddress`, yalnız sözdizimi) sunucu mesajını gösterdiği denenmedi.
