# V1-RMD-1278 - Yönetim liste yardımcısından düz dizi dalının kaldırılması ve stok fixture'ının sunucu biçimine çevrilmesi

- Task ID: V1-RMD-1278
- Status: InProgress
- Assignee: claude-code-session_019vXeYXaBqRzc452EPJbuxS
- Work type: remediation
- Surface state: Existing

## Goal

V1-RMD-1277 ile eklenen `listAllPages` (`features/management/http.ts`) sunucunun gerçek yanıtı olan
`{ items, nextCursor }` biçimini işler; düz dizi dalı (`Array.isArray`) sunucuda hiç üretilmez ve yalnız
`features/management-stock/StockSection.test.tsx` içindeki düz dizi sahte yanıtını (`"[]"`) korumak için duruyor. Bu görev
dalı kaldırır, stok testinin sahte yanıtını gerçek sayfa biçimine çevirir ve `features/catalog/catalogApi.ts` içindeki
özdeş sayfalama döngüsünün ortak yardımcıya bağlanıp bağlanamayacağını karara bağlar. Ön koşul kod: commit
`3a18e17c1` (V1-RMD-1277 kodu, yeşil).

Karar (catalogApi.ts): döngü aynı sayfalama işini yapar ama hata ve oturum davranışı farklıdır: `CatalogApiError`
fırlatır (`routes/workspace.tsx` `instanceof CatalogApiError` ile okur), 401'de `notifySessionExpired` çağırır ve kendi
zaman aşımı/hata metinlerini kullanır. Ortak `listAllPages` `ManagementApiError` fırlattığı için yardımcıya bağlamak
hata sınıfını ve 401 davranışını değiştirir; bu yüzden `catalogApi.ts` değiştirilmez. Yüzey yalnız bu karar için
listelenir; dosyaya yazılmaz.

## Owned surface

- `plan/v1/remediation/V1-RMD-1278-management-list-helper-drops-array-branch-and-catalog-fixture.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1278/**`
- Sınırlı ek — aşağıdaki yollar başka görevlerin sahipliğindedir; bu görev yalnız listelenen değişikliği yapar (geri-tik olmadan):

  - src/Clients/PosTerminal/src/features/management/http.ts (V1-RMD-459 sahipliğinde; yalnız `listAllPages` içindeki `Array.isArray` dalının silinmesi ve dönüş tipinden `T[]` seçeneğinin çıkarılması)
  - src/Clients/PosTerminal/src/features/management-stock/StockSection.test.tsx (V1-RMD-501 sahipliğinde; yalnız stok API testindeki `listTargets` sahte yanıtı: `/catalog/` yolu sayfa biçimini (`{ items: [], nextCursor: null }`) döndürür, diğer yollar `"[]"` olarak kalır)
  - src/Clients/PosTerminal/src/features/catalog/catalogApi.ts (V1-RMD-803 sahipliğinde; yalnız değerlendirme — bu görevde değiştirilmez, karar Goal bölümünde)
  - src/Clients/PosTerminal/src/features/catalog/catalogApi.test.ts (V1-RMD-803 sahipliğinde; yalnız değerlendirme — bu görevde değiştirilmez)

## In scope

1. `listAllPages`: `Array.isArray` dalı ve `T[]` dönüş seçeneği kaldırılır; yardımcı yalnız `{ items, nextCursor }` işler.
2. Kırmızı (dal kaldırıldıktan sonra, eski fixture ile): `StockSection.test.tsx` içindeki `listTargets` testi beklenen şekilde
   başarısız olmalı (`result.items` tanımsız); bu, test fixture'ının düz diziye bağımlı olduğunu kanıtlar.
3. Yeşil: fixture gerçek sayfa biçimine çevrilir; `listTargets` testi geçer; diğer `"[]"` yanıtları değişmez.
4. Karar kanıtı: `catalogApi.ts` ile `listAllPages` farkı kod okumasıyla kayıt altına alınır (hata sınıfı, 401 davranışı).
5. Mutasyonlar (yalnız `listAllPages` üzerinde, cp geri alma + cmp): (a) cursor takibini kaldırma, (b) cursor parametre adını değiştirme.

## Out of scope

- Menü ekranındaki yükleme hatası gösterimi (MenusSection) ve stok "Ek" listesi hatasından "Ürün"e dönüş: bu görevde yok.
- `catalogApi.ts` davranışının değiştirilmesi (karar: değiştirilmez).
- Sunucu sözleşmesi, `limit` üst sınırı, yeni endpoint.
- `reconciliation/cases`, `operations/backups/recent` gibi cursor'sız uçlar.

## Dependencies

- V1-RMD-446
- V1-RMD-448
- V1-RMD-459
- V1-RMD-500
- V1-RMD-501
- V1-RMD-803

## Acceptance evidence

- Kırmızı: `evidence/V1-RMD-1278/red-*.txt`, dal kaldırıldı, fixture henüz değişmedi; `StockSection.test.tsx` listTargets testi başarısız (exit code kayıtlı).
- Yeşil: `node node_modules/vitest/vitest.mjs run` tam PosTerminal testi exit 0; `node node_modules/typescript/bin/tsc --noEmit` exit 0; `node tools/client-build-gate/clientBuildGate.js --base <görev başlangıç commit'i>` exit 0.
- `grep -n "Array.isArray" src/Clients/PosTerminal/src/features/management/http.ts` çıktısı boş olmalı (kanıt dosyası).
- Mutasyon: (a) `listAllPages` içinde cursor takibi kaldırılır, (b) cursor parametre adı değiştirilir; her birinde hedefli testler kırmızı, cp ile geri alma ve cmp eşit.
- `evidence/V1-RMD-1278/RESULT.md` ve `evidence/V1-RMD-1278/REVIEWS.md`: `qa-frontend` ve `qa-api-uclar` bağımsız salt okunur incelemeleri; gerçek çıktıdan alınır.
- `python tools/plan-audit/plan_audit_tool.py validate` çıktısı, "Validation errors" satırı dahil.

## Handoff

- None
