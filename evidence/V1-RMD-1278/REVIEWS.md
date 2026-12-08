# V1-RMD-1278 bağımsız salt okunur incelemeler

İki ayrı agent (qa-frontend, qa-api-uclar) dosya değiştirmeden, commit atmadan ve test çalıştırmadan inceledi.

## qa-api-uclar (API sözleşmesi)

Sonuç: bulgu yok.

- Katalogdaki 7 liste GET'i (`CatalogManagementEndpoints.cs:61-185`) `CatalogPageV1<T>` döndürür; düz dizi dönen liste ucu yok. `effective-price` liste ucu değil.
- `listAllPages` üç çağıranı da (recipes, stock, menus-recipe-cost) yalnız katalog ürün/modifier uçlarına gidiyor.
- `limit=100` sunucu üst sınırıyla (`MaximumPageSize = 100`) uyumlu; JSON alanları camelCase `items` ve `nextCursor`.

## qa-frontend (istemci)

Sonuç: engelleyici ve orta bulgu yok; üç düşük not.

1. Düşük, kabul edildi (değiştirilmedi): `features/catalog/catalogApi.ts:61` aynı ulaşılamaz `Array.isArray` dalını taşıyor. Bu görevin yüzeyinde değişiklik karar olarak yapılmadı (hata sınıfı ve 401 davranışı farklı). Dal kaldırılmadı; `RESULT.md` ve bu not ile açık borç olarak kayıtlı. Ayrı bir görev gerekir.
2. Düşük, kabul edildi (plan metni değiştirilmedi): görev Goal'ündeki "kendi zaman aşımı/hata metinlerini" ifadesinde zaman aşımı iki tarafta da 8000 ms; fark yalnız hata metni, hata sınıfı ve 401 bildirimi. Karar gerekçesi bu farkla geçerli.
3. Düşük, kapsam dışı (önceden vardı): `management/http.ts` `createRequester` 401'de `notifySessionExpired` çağırmıyor; catalogApi çağırıyor. Bu görevin değişikliğinden bağımsız.

Kontrol edilenler: kaldırılan dal sunucu yanıtı için ulaşılamaz; StockSection fixture değişikliği yalnız `/catalog/` yolunu etkiliyor; `workspace.tsx` ve `CatalogWorkspace.tsx` `instanceof CatalogApiError` kullanıyor; yeni metin değişikliği yok, Türkçe yedek metin korunuyor.
