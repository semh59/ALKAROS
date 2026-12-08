# V1-RMD-1264 - Varsayılan lokasyonu olmayan stok kalemine bağlı ürünün çevrim içi müsaitliği 0 yayınlanır ve günlük menü sayacı bu satışı sayar (V1-RMD-1263 takibi)

- Task ID: V1-RMD-1264
- Status: Planned
- Assignee: Unassigned
- Work type: implementation
- Surface state: Planned

## Goal

V1-RMD-1263 ile lokasyonsuz stok kalemi satışı durdurmaz; ancak iki çıktı eksik kalır: çevrim içi müsaitlik yayını bu ürünü 0 olarak göndermez, günlük menü sayacı bu kalemlere ait satışı saymaz. Bu görev iki eksiği kapatır. Bu dosya yalnız planlamadır; uygulama bu görevin başlatılmasıyla yapılır.

## Owned surface

- `plan/v1/remediation/V1-RMD-1264-unlocated-stock-availability-and-daily-counter.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1264/**`
Uygulama yolları bu görev başlatılırken belirlenir: müsaitlik yayını (`AvailabilityPublishing`, V12-ONL-005 sahipliğinde) ve günlük menü sayacı (`CounterProjection`, V11-MNU-002 ve V12-STK-001 sahipliğinde) başka görevlerin yüzeyinde olduğundan bu dosyalar burada sahiplenilmez. Başlatma anında sahiplik yeniden kontrol edilir; gerekirse yüzey için yeni plan commit'i açılır.

## Dependencies

- V1-RMD-1263

## Acceptance evidence

- Varsayılan lokasyonu olmayan stok kalemine bağlı ürün müsaitlik yayınında 0 olarak gönderilir; bu, test ile kanıtlanır.
- Lokasyonsuz kalemin satışı günlük menü sayacında sayılır ve stok düşümü yapılmaz; bu, test ile kanıtlanır.
- `inventory.portion_reservations` `stock_item_id` ve `stock_location_id` alanlarını zorunlu tutar. Sayaç için bu şemanın değişmesi gerekirse ayrı migration planı açılır; bu görev kendi içinde migration eklemez.
- Kanıt `evidence/V1-RMD-1264/**` altında tutulur.

## Handoff

- None
