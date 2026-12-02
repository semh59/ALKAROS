# V1-RMD-1219 bağımsız incelemeler (salt okunur)

Girdi: `evidence/V1-RMD-1219/diff-src.patch`. İki ajan ayrı çalıştı; dosya yazmadılar.

## 1. qa-guvenlik-yetki

| Önem | Bulgu | Karar |
|---|---|---|
| Orta | Loopback literal (127/8, ::1) kabulü: yönetici girişi ham ESC/POS baytını sunucu makinesindeki bir porta gönderebilir. | Koordinatör kararı (tehdit modeli, RESULT.md). Kalan risk olarak kaydedildi; port izin listesi ve yalnız-geliştirme kapısı sonraki görev adayı. |
| Düşük | Resolver'dan gelen `ArgumentException` (ör. çok uzun ad) transport'tan ham çıkıyordu. | Düzeltildi: `PrinterUnreachableException`'a çevrildi; test `AResolverArgumentErrorBecomesPrinterUnreachable`. |
| Düşük | Hata mesajlarında ana bilgisayar adı ve `ex.Message` yer alıyor. | Kabul: istemciye genel Türkçe metin gidiyor (`KitchenOperationsEndpoints.cs:663`), yönetici verisi. |
| Düşük | Kicker hata kodu (`ConnectionRefused`, `TimedOut`, "address not private") ayrımı iç ağ keşfine yardım edebilir. | Kabul: yalnız özel ağ aralığı ve yalnız yönetici girişi. |
| Düşük | Yayın ve ağ adresleri (10.0.0.0, 192.168.255.255) özel aralıkta geçiyor. | Kabul: yayın adresine TCP bağlantısı kurulamaz. |

Temiz kontroller: çift çözümleme yok (bağlantı çözümlenen `IPAddress` ile); ad soketi adsız; çoklu adres `All` ile; alternatif IPv4 yazımları `TryParse` sonrası denetlenen değere bağlanıyor; IPv4-eşlemeli IPv6 reddediliyor; zaman sınırı çözümlemeyi kapsıyor.

## 2. qa-test-kalitesi

| Önem | Bulgu | Karar |
|---|---|---|
| Orta | Varsayılan transport ret yönü test edilmiyordu. | Düzeltildi: `TheDefaultTransportRefusesAPublicAddressWithoutConnecting`. |
| Orta | RFC 1918 sınırları test edilmiyordu (172.15/172.32, 192.169, 11.x). | Düzeltildi: kabul ve ret Theory'leri (172.16, 172.31, 192.168.0.0, 192.168.255.255; 172.15, 172.32, 192.169, 11.0.0.1). |
| Düşük | Çekmece ret yolu yalnız literal 8.8.8.8 ile sınanıyor; ad üzerinden yol yok. | Kabul: ad ret yolu transport testinde ve guard testlerinde sınanıyor. |
| Düşük | `192.0.2.1` zaman aşımı testi ağ ortamına bağlı. | Kabul: 5 sn üst sınırıyla sınırlı; ağ "unreachable" dönerse de geçer. Sonraki iyileştirme adayı. |
| Düşük | `NotBeEmpty` zayıf; `IsLoopback` hangi loopback olduğunu doğrulamıyor. | Kabul: davranış testleri zaten adresi ve yanıtı doğruluyor. |
| Düşük | IPv4-eşlemeli IPv6 ve büyük harf `LOCALHOST` testi yok. | Kabul: karar belgelendi (RESULT.md); sonraki iyileştirme adayı. |

## Sonuç

Yüksek bulgu yok. Orta bulguların düzeltilenleri (ArgumentException eşlemesi, ret yönü ve sınır testleri) eklendi ve testler koşuldu. Loopback literal kararı koordinatörün açık kararı olarak kaldı.
