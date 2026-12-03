# V1-RMD-1233 bağımsız incelemeler

Her iki inceleme salt okunur çalıştı (build/test yok). Ajanlar dosya değiştirmedi.

## 1. qa-guvenlik-yetki (ilk tur): PASS
- Bulgu 1 (orta, ön-var, bu diff'in regresyonu değil): ASP.NET rota eşleşmesi büyük/küçük harf duyarsızsa `/API/V1/QR/...` 8 KB sınırını ve origin kapısını atlayabilir. Doğrulanmadı; ayrı görev ile test edilmeli.
- Bulgu 2 (düşük): ReadAsync'e RequestAborted geçilmiyor.
- Bulgu 3 (düşük): GET gövdesiz isteklerde de 1 KB tampon ayrılıyor; sınır plan metninden küçük sapma (MaxPayloadBytes + bir parça).
- Bulgu 5-7 (ön-var, kapsam dışı): null modifier, NFC 50 ekstra sınırı yok, idempotency çakışması.
- Verdict: PASS.

## 2. qa-test-kalitesi (ilk tur): FAIL
- Bulgu 1 (orta): chunked küçük gövde testi "404 değil" assert ediyordu; probe yolu gerçek bir handler değildi, gövdenin geri konması ölçülmüyordu.
- Bulgu 2 (orta): Content-Length için tam sınır (8192) testi yoktu.
- Bulgu 3 (düşük): NFC 1000 reddinde sipariş oluşmadığı assert edilmiyordu.
- Bulgu 4 (düşük): yarım green-host-dualscreen.txt kanıtı.

## 3. Düzeltmeler
- Test-owned echo endpoint (`/api/v1/qr/test-echo`) ile gövdenin handler'a tam ulaştığı assert ediliyor; 8192 chunked ve 8192 Content-Length testleri 200 + "8192" bekliyor. M3 mutasyonu bunu yakalıyor.
- NFC 1000 testine OrderCountAsync eşitliği eklendi.
- Yarım kanıt dosyası silindi.

## 4. qa-test-kalitesi (yeniden kontrol, aynı ajan): PASS
- Dört bulgunun üçü tamamen kapandı; dördüncüsü (yarım kanıt) silindi, kalan kanıt işleri (RESULT.md, hash, allowlist, audit) bu kayıtla kapatıldı.
- Verdict: PASS.
