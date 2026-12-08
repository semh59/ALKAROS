# V1-RMD-1277 sonuç kanıtı

Başlangıç commit'i (`--base`): 92e23f1a2fd47fdfe9110505b4e3ae089539cbe0 (InProgress baseline)

## Kabul kontrolleri

| Kontrol | Komut | Sonuç |
|---|---|---|
| Kırmızı testler (düzeltme öncesi) | `node node_modules/vitest/vitest.mjs run` (3 api testi, fix öncesi) | exit 1; 5 başarısız, 9 geçen (`red-vitest.txt`) |
| Yeşil hedefli testler | aynı, management-recipes, management-stock, management-menus-recipe-cost, management/http.test.ts | exit 0; 8 dosya, 70 test geçti (`green-vitest.txt`) |
| Tam PosTerminal testi | `node node_modules/vitest/vitest.mjs run` | exit 0; 136 dosya, 1673 test geçti (`full-vitest.txt`) |
| Tip denetimi | `node node_modules/typescript/bin/tsc --noEmit` | exit 0 (`typecheck.txt`) |
| İstemci üretim derlemesi | `node tools/client-build-gate/clientBuildGate.js --base 92e23f1a2fd47fdfe9110505b4e3ae089539cbe0` | exit 0 (`client-build-gate.txt`) |

Not: `pnpm` bu makinede PATH'te yok; aynı komutlar `node_modules/.bin` altındaki yerel sürümlerle (vitest, tsc)
çalıştırıldı. Build gate kendi lint/tip/build adımlarını çalıştırdı ve exit 0 verdi.

## Mutasyon (cp geri alma + cmp)

Hedef: `src/Clients/PosTerminal/src/features/management/http.ts` (`listAllPages`).

- M1 (cursor takibi kaldırıldı: `if (!result.nextCursor || page >= 0) return items;`): 3 api testinde 5 başarısız (`mutation-1-cursor-ignored-vitest.txt`). Geri alma sonrası `cmp` eşit.
- M2 (cursor parametre adı `cursor` yerine `after`): 4 başarısız, 10 geçen (`mutation-2-cursor-param-renamed-vitest.txt`). Geri alma sonrası `cmp` eşit.

## Durum

Kod, testler, tip denetimi, build gate, mutasyonlar ve iki bağımsız inceleme tamam. Görev `Done` yapılmadı: inceleme
bulgusu olan `Array.isArray` dalı (`features/management/http.ts:46`) görev kapsamında kaldırılması gerekiyor, fakat
dalı gerektiren `features/management-stock/StockSection.test.tsx` düz dizi fixture'ı yüzey dışında. Kaldırmak için
ayrı bir plan commit'i ile bu test dosyasının sahiplenilmesi gerekir. Ayrıca yüzey dışı iki orta bulgu (MenusSection
ve StockSection hata durumları) ve `catalogApi.ts` ile yardımcının tekrarlı döngüsü açık kalıyor (REVIEWS.md).

## Kapsam

- Değişen dosyalar: `features/management/http.ts` (Sınırlı ek, V1-RMD-459), `management-recipes/api.ts` ve `api.test.ts` (V1-RMD-500), `management-stock/stockApi.ts` ve `stockApi.test.ts` (V1-RMD-446), `management-menus-recipe-cost/api.ts` ve `api.test.ts` (V1-RMD-448).
- Değişmeyen: `catalogApi.ts`, `api.ts` (terminal katalog, kendi döngüleri çalışıyor), `StockSection.test.tsx` (bare-array fixture'ı için yardımcı dizi dalını koruyor; yüzey dışı).
- Sunucu sözleşmesi kaynak doğrulaması: `CatalogManagementEndpoints.cs:91-96`, `:148-153` (`limit`, `cursor`), `CatalogManagementContracts.cs:7` (`CatalogPageV1<T>(Items, NextCursor)`), `MaximumPageSize = 100`.
- Cursor'a bakmayan diğer PosTerminal çağrıları: yalnız bu üçü (catalog products/modifiers). Cursor'sız uçlar (`reconciliation/cases?limit=50`, `operations/backups/recent?limit=20`) takip edilecek cursor üretmiyor; kapsam dışı.
