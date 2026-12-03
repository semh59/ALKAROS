# V1-RMD-1236 sonucu

- Görev: DualScreenApplication origin kapıları ve QR gövde sınırı büyük/küçük harf duyarlı yol karşılaştırması kullanıyordu (Ordinal). ASP.NET yönlendirmesi büyük/küçük harf duyarsız.
- Baseline: `d0bdfc8f3` (V1-RMD-1236: InProgress baseline). Plan commit: `a7e62ae3a`.

## Bypass kanıtı (kırmızı)

`red-origin-and-body.txt`: 13 test, 7 başarısız, 6 başarılı.

- NFC/QR origin, `/API/V1/AUTH/SESSION/CURRENT`, `/Api/v1/auth/session/current`, `/API/V1/TERMINALS/{id}/CATALOG`, `/HUBS/customer-display`: beklenen 404, gerçek 401 veya 400. Origin kapısı atlanıp staff route'una ulaşılıyor.
- Müşteri ekranı origin'i (`X-Alkaros-Origin: display`), `/API/V1/AUTH/SESSION/CURRENT`: beklenen 404, gerçek 401. Atlanıyor.
- Ana origin, `/API/V1/CUSTOMER-DISPLAYS/...`: beklenen 404, gerçek route'a ulaşıyor. Atlanıyor.
- Büyük harfli chunked `/API/V1/QR/TEST-ECHO`, 8 KB + 1 bayt: beklenen 413, gerçek 200 (gövde tamamen okunuyor).
- Kontrol (geçen): NFC origin'inden `/API/V1/QR/MENU` ve `/API/V1/NFC/...` kapıdan geçiyor; küçük harf testleri geçiyor.

## Düzeltme

- `src/Host/DualScreen/DualScreenApplication.cs`: müşteri ekranı kapısı (isApi, isDisplayApi, isDisplayHub), NFC/QR kapısı (isApi, isNfcApi), `/api/v1/qr` gövde sınırı ve loopback readiness probe karşılaştırmaları `OrdinalIgnoreCase`.
- `/nfc` statik kabuk fallback'i (satır ~719) bilerek Ordinal bırakıldı: güvenlik kapısı değil, herkese açık kabuğu sunar.
- Header değeri karşılaştırmaları (`display`, `nfc`) değiştirilmedi.

## Yeşil (düzeltme sonrası, exit 0)

- `final-green-origin-body-access.txt`: PathCaseOriginGateTests (12) + RelayRequestBodyLimitTests (5) + AccessHardeningTests, 34/34. Bu son koşu, inceleme sonrası eklenen testlerle yapıldı.
- `green-dualscreen-host-options.txt`: DualScreenHostTests + DualScreenOptionsTests, 30/30.
- `green-tunnel-isolation.txt`: ALKAROS.Host.Experience.Composition.Tests, TunnelRouteIsolationTests, 12/12.

## Mutasyon (cp yedeği, geri alma, cmp)

- M3 (orijinal HEAD kodu, tüm kapılar Ordinal): 17 testten 11'i başarısız; inceleme sonrası eklenen testlerin tamamı dahil (`mutation-m3-head-original-17tests.txt`). Geri alma `cmp` eşit (`mutation-m3-restore-cmp.txt`).

- M1 (NFC/QR kapısı Ordinal'a geri alındı): 4 başarısız (NFC büyük harf), `mutation-m1-nfc-ordinal.txt`.
- M2 (`/api/v1/qr` gövde sınırı Ordinal'a geri alındı): 1 başarısız (büyük harfli 413), `mutation-m2-qr-body-ordinal.txt`.
- Geri alma sonrası `cmp` eşit: `mutation-restore-cmp.txt`. Son yeşil koşu geri alınmış kaynakla yapıldı.

## Caddy ve deploy (`deploy/docker/Caddyfile`)

- Caddy `path` matcher'ı büyük/küçük harf duyarsızdır (Caddy docs, context7 `/websites/caddyserver_caddyfile`). Display vhost `handle /api/*` büyük harfli `/API/...` isteklerini de `X-Alkaros-Origin: display` ile api'ye iletir. Yani proxy katmanı bu açığı kapatmaz; Host kapısı tek savunmadır ve bu düzeltmeyle kapatıldı.
- NFC vhost'ta büyük harfli `/API/V1/AUTH/...` Caddy catch-all `respond 404` ile durur. Caddy dosyası değiştirilmedi.
- Tünel (Cloudflare) loopback yolu Caddy'den geçmez; kapı yalnız Host'tadır.

## Açık kalan / not

- Caddyfile değişmedi (rapor edildi).
- `/nfc` statik fallback büyük harf davranışı (herkese açık kabuk) bilerek bırakıldı.
- Sahiplik: `DualScreenApplication.cs` V1-IAM-024 ve V12-CWB-001 yüzeyinde; bu görev yalnız path karşılaştırmalarını değiştirdi (plan sınırlı ek).
