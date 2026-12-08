# V1-RMD-1267 sonuç

Kanıt testi: lokasyonsuz tek eşlemeli ürün müşteri kataloğunda kalır, kalan adedi NULL (sınırsız) döner. Koşu: probe-dualscreen-test.log (DualScreenStoreTests, 65/65 yeşil).

Sonuç: kırmızı çıkmadı; kural mevcut kodda sağlanıyor (bakiye satırı yok, MIN NULL yok sayar). Kaynak değişikliği yok; test koruma olarak kalır. Aynı MIN deseninde ayrı bir sorun var: lokasyonlu kalemin bakiye satırı yoksa (0 stok) ürün yine sınırsız görünür; mevcut testler (V1-RMD-233 bölümü) bunu bilerek sınırsız sayar, bu görevde değiştirilmedi.
