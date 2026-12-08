# V1-RMD-1277 bağımsız salt okunur incelemeler

Her iki inceleme ayrı agent'a verildi (qa-frontend, qa-api-uclar), dosya değiştirmedi, test çalıştırmadı.

## qa-api-uclar (API sözleşmesi)

Sonuç: engelleyici bulgu yok.

- Düşük: `features/management/http.ts:40-52` ve `features/catalog/catalogApi.ts:41-53` aynı sayfalama döngüsünü iki kez taşıyor. `catalogApi.ts` bu görevin yüzeyinde değil; ortak yardımcıya bağlama ayrı iş.
- Düşük: `http.ts:46` `Array.isArray` dalı. Sunucu her zaman `CatalogPageV1` döndürür. Dal, `StockSection.test.tsx` içindeki düz dizi sahte yanıtını (`"[]"`) korumak için duruyor; bu dosya yüzey dışında. Kaldırma, o test fixture'ının ayrı bir görevde değiştirilmesini gerektirir.
- Kontrol edilenler: `limit`/`cursor` adları ve `items`/`nextCursor` alanları sunucuyla eşleşiyor (`CatalogManagementEndpoints.cs:91-96, 148-153`, `CatalogManagementContracts.cs:7`); `limit=100` ≤ `MaximumPageSize=100`; `nextCursor` yalnız daha fazla kayıt varsa dolu; cursor encode/decode doğru; 100 istek üst sınırı ve Türkçe `LIST_TOO_LARGE` hatası.

## qa-frontend (istemci davranışı)

Sonuç: kritik bulgu yok; iki orta, iki düşük.

- Orta (kapsam dışı, önceki durum): `features/management-menus-recipe-cost/MenusSection.tsx:31,48` yükleme hatasını göstermiyor; sayfa hatasında liste sessizce boş kalır. Ayrı görev gerekir.
- Orta (kapsam dışı, önceki durum): `features/management-stock/StockSection.tsx:218-221` "Ek" listesi kalıcı hata verirse ürün seçimine dönülemez. Ayrı görev gerekir.
- Düşük: `http.ts:46` `Array.isArray` dalı (yukarıdaki API incelemesiyle aynı; görev "In scope" 3. maddesi bu dalın kaldırılmasını istiyor, yüzey buna izin vermiyor).
- Düşük, giderildi: üst sınır testi yalnız `code` alanına bakıyordu. `management-recipes/api.test.ts` içinde mesaj ve 100 çağrı sayısı doğrulanacak şekilde güçlendirildi; hedefli 8 dosya/70 test yeniden geçti (`green-vitest-final.txt`).
- Kontrol edilenler: üç çağrı yeri doğru yardımcıyı ve `/api/v1/management` önekini kullanıyor; reçete ve stok ekranları Türkçe hata ve "tekrar dene" gösteriyor; yeni hata metninde İngilizce veya HTTP kodu yok.
