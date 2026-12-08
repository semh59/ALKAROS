# V1-RMD-1264 - Lokasyonsuz stok kalemi satış ve müsaitlik çıktıları (A: V1-RMD-1265 yerine; B: karar bekliyor)

- Task ID: V1-RMD-1264
- Status: Blocked
- Assignee: Unassigned
- Work type: implementation
- Surface state: Planned

## Goal

V1-RMD-1263 ile lokasyonsuz stok kalemi satışı durdurmaz; ancak iki çıktı eksik kalır. (A) Çevrim içi müsaitlik yayını, yalnız lokasyonsuz stok kalemine bağlı bir ürünü 0 ("tükendi") olarak yayınlar. (B) Günlük menü sayacı lokasyonsuz kalemin satışını saymaz; `inventory.portion_reservations` satırı `stock_location_id` ister.

## Owned surface

- `plan/v1/remediation/V1-RMD-1264-unlocated-stock-availability-and-daily-counter.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1264/**`

## Dependencies

- V1-RMD-1263

## Blocker

- Yüzey eksik: bu görevin ilk planında yalnız plan dosyası vardı; A'nın gerçek yüzeyi (müsaitlik yayını servisi ve testi) tamamlandı ancak bu tamamlanmış yüzey planlanmış bir görevde plan commit'iyle değiştirilemiyor (kapı reddediyor). A, yerine geçen V1-RMD-1265 ile uygulanır; bu görev A için V1-RMD-1265 `Done` olduğunda kapanır.
- B kararı: günlük menü sayacı için lokasyonsuz kalem satışını ayrı bir sayaç olayı olarak mı kaydedilecek, yoksa `portion_reservations.stock_location_id` mi gevşetilecek (migration) bir ürün/şema kararıdır. Bu görev B'yi uygulamaz; seçenekler sonuç raporunda yazılır.

## Acceptance evidence

- (A) V1-RMD-1265 ile kanıtlanır.
- (B) Karar bekliyor; uygulanmaz.

## Handoff

- V1-RMD-1265
