# V1-RMD-1278 sonuç kanıtı

Başlangıç commit'i (`--base`): c681c6951 (InProgress baseline). Ön koşul kod: 3a18e17c1 (V1-RMD-1277).

## Değişiklik

- `features/management/http.ts`: `listAllPages` içindeki `Array.isArray` dalı ve `T[]` seçeneği kaldırıldı; yardımcı yalnız `{ items, nextCursor }` işler. `grep` kanıtı: `array-branch-grep.txt` (eşleşme yok).
- `features/management-stock/StockSection.test.tsx`: `listTargets` sahte yanıtı `/catalog/` yolunda `{ items: [], nextCursor: null }`; diğer yollar `"[]"` olarak kaldı.
- `features/catalog/catalogApi.ts`: değiştirilmedi. Gerekçe: sayfalama döngüsü aynı iş, ama `CatalogApiError` fırlatır (`routes/workspace.tsx` `instanceof CatalogApiError` ile okur), 401'de `notifySessionExpired` çağırır ve kendi zaman aşımı/hata metinlerini kullanır. `listAllPages` `ManagementApiError` fırlattığı için bağlamak hata sınıfını ve oturum davranışını değiştirir.

## Kırmızı, yeşil, mutasyon

| Kontrol | Sonuç | Kanıt |
|---|---|---|
| Kırmızı: dal kaldırıldı, eski `"[]"` fixture | exit 1, 1 başarısız / 18 geçen (`listTargets` testi) | `red-stock-fixture-vitest.txt` |
| Yeşil: hedefli feature klasörleri | exit 0, 34 dosya, 418 test | `green-targeted-vitest.txt` |
| Tam PosTerminal testi | exit 0, 136 dosya, 1673 test | `full-vitest.txt` |
| `tsc --noEmit` | exit 0 | `typecheck.txt` |
| Client build gate `--base c681c6951` | exit 0 | `client-build-gate.txt` |
| M1 cursor takibi kaldırıldı | exit 1, 5 başarısız; cp geri alma + cmp eşit | `mutation-1-cursor-ignored-vitest.txt` |
| M2 cursor parametre adı `after` | exit 1, 4 başarısız; cp geri alma + cmp eşit | `mutation-2-cursor-param-renamed-vitest.txt` |

Not: `pnpm` PATH'te yok; yerel `node_modules` vitest/tsc kullanıldı.
