# V1-RMD-1265 sonuç

Kapsam: lokasyonsuz stok kalemi çevrim içi müsaitliği 0 yayınlatmaz (A). Günlük menü sayacı (B) bu görevde yok; V1-RMD-1264 karar bekliyor.

## Kırmızı / yeşil

| Koşu | Sonuç | Dosya |
|---|---|---|
| Kırmızı (düzeltme öncesi, 2 yeni test) | 2 başarısız, 14 başarılı | red-availability-test.log |
| Düzeltme sonrası (17 test) | 17/17 | green2-availability-test.log, final-availability-test.log |
| Tüketici smoke: Host OnlineOrdering | 203/203 | smoke-host-onlineordering-test.log |

## Mutasyon

- M1 (lokasyon filtresi kaldırıldı): kırmızı, 2 test başarısız (red-availability-test.log).
- M2 (filtre bakiye satırına çevrildi): ilk koşuda 17/17 geçti, yani test boşluğu bulundu; `ALocatedIngredientWithNoStockStillLimitsTheProductToZero` eklendi, M2 ile 1 başarısız (mutation-M2-balance-filter-test.log). Düzeltme geri konuldu, son koşu 17/17.

## Bağımsız incelemeler

- İnceleme 1: PASS. SQL doğru; lokasyonlu bakiye satırı yok ise 0 kalır; yalnız lokasyonsuz ürün yayına girmez. Yönetici uyarısı zaten V1-RMD-1263 uyarı listesinde (gap ucu); bu görevde yeni uyarı eklenmedi.
- İnceleme 2: FAIL (kalıntı risk, düzeltilmedi). Ürünün tüm lokasyonlu kalemleri kalkarsa, önceki yayın değeri `availability_states` içinde kalır ve kanal bu değeri satmaya devam edebilir. Ürün yolu bunu üretemez: lokasyonlu ve eşlenmiş kalemin lokasyonunu temizleme V1-RMD-1263 ile reddedilir. Yalnız doğrudan SQL veya kural öncesi veri bu duruma girer. Kanala "geri çekme" göndermek yeni bir yayın sözleşmesi gerektirir; bu görev uydurmuyor.

## Kalıntılar

- B: günlük menü sayacı lokasyonsuz kalem satışı (V1-RMD-1264, karar).
- Kalıntı risk: lokasyonlu kalemi kalmayan ürünün eski yayın değeri (yukarıda).
- `src/Host/DualScreen/DualScreenStore.cs:244` aynı MIN desenini kullanır (müşteri ekranı kalan adedi); yayın değil, değişmedi.
