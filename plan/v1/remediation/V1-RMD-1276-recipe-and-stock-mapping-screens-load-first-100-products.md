# V1-RMD-1276 - Reçete ve stok eşleme ekranları yalnız ilk 100 ürünü yükler (yalnız plan)

- Task ID: V1-RMD-1276
- Status: Planned
- Assignee: claude-code-session_019vXeYXaBqRzc452EPJbuxS
- Work type: remediation
- Surface state: Planned

## Goal

Yönetim reçete ekranı ürün listesini `GET /catalog/products?limit=100` ile çekiyor
(`src/Clients/PosTerminal/src/features/management-recipes/api.ts:46`); stok eşleme ekranı hedef listesini
`/catalog/products?limit=100` (ve modifier için `limit=100`) ile çekiyor
(`src/Clients/PosTerminal/src/features/management-stock/stockApi.ts:58`). 100'den fazla ürünü olan işletmede
sonraki ürünler seçilemez ve eşlenemez. Bu görev yalnız planlanır; kod ve kabul kanıtı başlangıç commit'inde
(`InProgress`) tanımlanır.

## Owned surface

- `plan/v1/remediation/V1-RMD-1276-recipe-and-stock-mapping-screens-load-first-100-products.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1276/**`

## In scope

1. İki istemci çağrısının sayfalama yolunu (`next_cursor` ile tüm sayfalar) kaynaktan doğrulamak; `catalog`
   endpoint'inin cursor sözleşmesini okumak.
2. 100'den fazla ürünle ilk sayfanın dışındaki ürünün seçilemediğini kırmızı istemci testiyle göstermek.
3. Düzeltme kapsamını kendi başlangıç commit'inde sahiplenmek (istemci dosyaları ve `alkaros-frontend-screen` kuralları).

## Out of scope

- Bu plan commit'inde hiçbir kaynak dosyası değişmez.
- Catalog endpoint'inin sözleşmesi ve `limit` üst sınırı bu görevde değişmez.
- Sunucu tarafı arama ya da yeni endpoint açılmaz.

## Dependencies

- None

## Acceptance evidence

- Bu görev yalnız plan olarak kapanır; kod kabul kanıtı başlangıç commit'inde tanımlanır.
- `python tools/plan-audit/plan_audit_tool.py validate` çıktısı, "Validation errors" satırı dahil.

## Handoff

- None
