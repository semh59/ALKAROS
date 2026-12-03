# V1-RMD-1236 bağımsız read-only incelemeler

Her iki inceleme de ilk sürümde (13 test, düzeltme yapılmış) yapıldı. Sonra testler güçlendirildi (4 yeni test, `NotEqual(NotFound)`), `path-scan.txt` yenilendi ve son yeşil koşu 34/34 alındı.

## 1. qa-guvenlik-yetki: VERDICT: Onay

- Kapsam: tüm `src/Host` yol karşılaştırmaları tarandı; `ApiErrorHandling`, `Screensaver`, `BusinessIdentityLogoEndpoints`, hız sınırı ve Cache-Control zaten duyarsızdı. Kalan `/nfc` (satır 719) herkese açık statik kabuk; bilerek bırakıldı.
- Meşru istek: `/API/V1/QR` ve `/API/V1/NFC` NFC origin'inde izinli kaldı (test ile kilitlendi).
- Readiness probe (484): HTTPS muafiyeti yalnız loopback için; büyük/küçük harf farkı yalnız aynı uç noktayı kapsıyor.
- Chunked gövde sınırı büyük harfte çalışıyor (M2 kırmızı, yeşil 34/34).
- Düşük bulgu 1 (`/nfc` Ordinal): kabul edildi, bilerek bırakıldı (herkese açık kabuk, güvenlik kapısı değil).
- Düşük bulgu 2 (readiness probe için test yok): giderildi, `TheUppercaseReadinessProbeGetsTheSameLoopbackExemptionAsLowercase`.
- Kalan risk (kapsam dışı): NFC origin kapısı yalnız `/api` ve `/hubs` yollarını kısıtlar; `/health/*` gibi yollar bu kapıdan geçer. Bu görevin değişikliğinden bağımsız.

## 2. qa-sinir-mimari: VERDICT: Onay

- Kapsam: 3 kod/test dosyası; sahiplik listesi ve diff uyumlu. Modül sınırına dokunulmadı.
- Testler gerçek HTTP davranışını kanıtlıyor: orijinal kodda 11/17 kırmızı (M3), M1 ve M2 hedefli kırmızı.
- Düşük bulgu 1 (`DoesNotContain` tek başına zayıf): giderildi, `NotEqual(NotFound)` eklendi.
- Düşük bulgu 2 (ana origin'den büyük harfli NFC/QR, ekran hub'ı, readiness probe için test yok): giderildi, üç yeni test sınıfı eklendi (`AnUppercaseNfcOrQrPathFromAMainOriginPeerIsRefusedByTheOriginGate`, `/HUBS/CUSTOMER-DISPLAY` Theory satırı, readiness parity testi).
- Düşük bulgu 3 (`path-scan.txt` eski ve eksik): giderildi, tarama düzeltme sonrası durumla yenilendi (`evidence/V1-RMD-1236/path-scan.txt`).
- Caddy: display vhost `/api/*` büyük harfli isteği api'ye iletiyor; Host kapısı tek savunma ve düzeltildi. NFC vhost'ta büyük harfli staff yolu catch-all 404 ile duruyor. Caddy değiştirilmedi.
- Kalan risk: `/api/v1/nfc` için gövde sınırı yok (plan gereği kapsam dışı, 1233'te raporlandı).
