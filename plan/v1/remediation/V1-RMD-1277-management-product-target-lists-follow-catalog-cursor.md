# V1-RMD-1277 - Reçete, stok eşleme ve menü maliyet ekranları ürün/modifier listesinin yalnız ilk sayfasını alır

- Task ID: V1-RMD-1277
- Status: Blocked
- Assignee: claude-code-session_019vXeYXaBqRzc452EPJbuxS
- Work type: remediation
- Surface state: Existing

## Goal

Yönetim ekranları ürün ve modifier listesini `GET /api/v1/management/catalog/products|modifiers?limit=100` ile çekiyor,
sunucunun döndürdüğü `nextCursor` değerini yok sayıyor. Reçete ekranı (`management-recipes/api.ts:46`), stok eşleme
ekranı (`management-stock/stockApi.ts:58`, ürün ve modifier) ve menü maliyet ekranı
(`management-menus-recipe-cost/api.ts:51`) 100'den fazla kaydı olan işletmede sonraki kayıtları seçtiremez. Düzeltme:
`features/management/http.ts` içinde tek bir `listAllPages` yardımcısı, `nextCursor` bitene kadar `cursor` ile sayfaları
toplar; üç çağrı yeri bunu kullanır.

Sunucu sözleşmesi (kaynaktan doğrulandı): `src/Host/Experience/Catalog/CatalogManagementEndpoints.cs:91-96` ve `:148-153`
`limit` (1-100, `MaximumPageSize = 100`) ve `cursor` query parametrelerini alır;
`src/Host/Experience/Catalog/CatalogManagementContracts.cs:7` `CatalogPageV1<T>(Items, NextCursor)` döndürür; JSON
alanları `items` ve `nextCursor`. Aynı sözleşmeyi `features/catalog/catalogApi.ts:40-52` zaten okuyor.

## Owned surface

- `plan/v1/remediation/V1-RMD-1277-management-product-target-lists-follow-catalog-cursor.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1277/**`
- Sınırlı ek — aşağıdaki yollar başka görevlerin sahipliğindedir; bu görev yalnız listelenen değişikliği yapar (geri-tik olmadan):

  - src/Clients/PosTerminal/src/features/management/http.ts (V1-RMD-459 sahipliğinde; yalnız yeni `listAllPages` dışa aktarımı; `createRequester` davranışı değişmez)
  - src/Clients/PosTerminal/src/features/management-recipes/api.ts (V1-RMD-500 sahipliğinde; yalnız `listProducts`)
  - src/Clients/PosTerminal/src/features/management-recipes/api.test.ts (V1-RMD-500 sahipliğinde; yalnız `listProducts` sayfalama testi)
  - src/Clients/PosTerminal/src/features/management-stock/stockApi.ts (V1-RMD-446 sahipliğinde; yalnız `listTargets`)
  - src/Clients/PosTerminal/src/features/management-stock/stockApi.test.ts (V1-RMD-446 klasör sahipliğinde; yalnız `listTargets` sayfalama testi)
  - src/Clients/PosTerminal/src/features/management-menus-recipe-cost/api.ts (V1-RMD-448 sahipliğinde; yalnız `listProducts`)
  - src/Clients/PosTerminal/src/features/management-menus-recipe-cost/api.test.ts (V1-RMD-448 sahipliğinde; yalnız `listProducts` sayfalama testi)

## In scope

1. Kırmızı testler (düzeltme öncesi), her tüketici için ayrı: sahte fetch ilk istekte 100 kayıt ve `nextCursor` döndürür,
   ikinci istekte 1 kayıt (101. kayıt) döndürür. Beklenen: ilk istek `.../catalog/products?limit=100`, ikinci istek
   `.../catalog/products?limit=100&cursor=<encoded>`; dönen listede 101 kayıt bulunur. Stok eşleme için ürün ve modifier
   tek parametreli testte çalışır. Düzeltme öncesi bu testler başarısız olmalıdır.
2. `listAllPages<T>(call, path)` (`features/management/http.ts`): `nextCursor` boş olana kadar izler; ilk sayfa URL'i
   `path?limit=100` aynen kalır; 100 sayfa üst sınırı aşılırsa `ManagementApiError` (kod `LIST_TOO_LARGE`, Türkçe mesaj)
   fırlatır; sessiz kesme yoktur.
3. Üç çağrı yeri (`listProducts` reçete ve menü maliyet; `listTargets` stok) `listAllPages` kullanır; sunucu her zaman
   sayfa nesnesi döndürdüğü için `Array.isArray` dalı kaldırılır.

## Out of scope

- `features/catalog/catalogApi.ts` ve `api.ts` (terminal katalog, `X-Next-Cursor` başlığı) değişmez; kendi döngüleri zaten
  sayfaları takip eder.
- Sunucu sözleşmesi, `limit` üst sınırı, yeni endpoint değişmez.
- Cursor'sız, sabit üst sınırlı listeler (`/reconciliation/cases?limit=50`, `/operations/backups/recent?limit=20`,
  ödeme mutabakat listesi) bu görevin kapsamında değildir; rapora yazılır.
- Yeni UI metni eklenmez; Türkçe hata mesajı yalnız yardımcıda tanımlanır.

## Dependencies

- V1-RMD-446
- V1-RMD-448
- V1-RMD-459
- V1-RMD-500

## Blocker

- Kod `3a18e17c1` commit'inde uygulandı ve yeşil; kanıt `evidence/V1-RMD-1277/`. Ancak `features/management/http.ts`
  içindeki `Array.isArray` dalı yalnız `features/management-stock/StockSection.test.tsx` düz dizi sahte yanıtı yüzünden
  duruyor; bu dosya bu görevin yüzeyinde değil. Dal kaldırılmadan görev `Done` olamaz.
- Kapanış yolu: V1-RMD-1278 (aynı plan commit'inde Planned) dalı kaldırır, test fixture'ını gerçek sayfa biçimine çevirir
  ve tam yüzeyi kapsar. 1277 ancak 1278 Done olduğunda kapanmış sayılır; ayrı bir açılış yapılmaz.

## Acceptance evidence

- Kırmızı: üç tüketici ve stok modifier için 101 kayıtlı iki sayfa testleri düzeltme öncesi çalıştırılır; başarısız çıktı
  `evidence/V1-RMD-1277/red-*.txt` altında, exit code kayıtlı.
- Yeşil: `pnpm exec vitest run` (yalnız bu görevin beş test dosyası ve `features/management/http.ts` ilgili testleri),
  `pnpm run typecheck`, `pnpm test` ve `node tools/client-build-gate/clientBuildGate.js --base <görev başlangıç commit'i>`
  exit code 0; çıktılar `evidence/V1-RMD-1277/` altında.
- Mutasyon: (a) `listAllPages` içinde `cursor` takibi kaldırılır, (b) `cursor` parametre adı değiştirilir; her mutasyonda
  `cp` ile geri alma ve `cmp` doğrulaması; mutasyonda ilgili testler kırmızı olmalıdır.
- `evidence/V1-RMD-1277/RESULT.md` ve `evidence/V1-RMD-1277/REVIEWS.md`: `qa-frontend` ve `qa-api-uclar` bağımsız salt
  okunur incelemeleri; gerçek çıktıdan alınır, uydurulmaz.
- `python tools/plan-audit/plan_audit_tool.py validate` çıktısı, "Validation errors" satırı dahil.

## Handoff

- None
