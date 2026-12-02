# V1-RMD-1227 bağımsız incelemeler

Her ajan salt okunur çalıştı; build/test koşmadı, kod ve kanıt dosyalarını okudu.

## Tur 1
- qa-guvenlik-yetki: PASS. Transport süzgeci saklanan payload'a uygulanıyor; komut baytları ayrı. Formatter ve banner tek satır kuralı doğru. Başka ham bayt yolu yok (TcpCashDrawerKicker sabit bayt). Kapsam dışı notlar: ardışık boşluk ve sekme görsel sarma riski (satır kesimi kapsam dışı); `EscPosTicketFormatter.cs` yorumu "her bayt yolu" diyor, `FormatToEscPosBytes` doğrudan kullanmıyor; kitchen-chef neden alanı riski değişmedi (RESULT.md'de kalan risk).
- qa-test-kalitesi: FAIL. Bulgu: kayıtlı payload testinde GS yerine NUL (`\u0000`) kullanılmıştı; kesme baytı süzme testi kapsamıyordu. Düzeltme: `\u001DV`. Ayrıca banner testi ortam profiline bağlıydı; `PrinterProfile.Epson` sabitlendi. Kırmızı, yeşil ve mutasyon kanıtları bu test sürümüyle yeniden üretildi; `mutation-cmp-log.txt` cp/cmp adımlarını kaydeder.

## Tur 2
- qa-test-kalitesi: PASS. GS (`\u001DV`) artık süzme testinde; Epson profili sabit; kırmızı 2/2, yeşil 90/90, M1 ve M2 her biri 1 başarısız ve cmp OK. Açık not: `ReprintTicketBannerFormatter.cs:31` operatör satırı için ayrı test/mutasyon yok (düşük, kapsam kararı).
