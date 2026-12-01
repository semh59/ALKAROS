# V1-RMD-1204 - "Not ekle" kutusu ürün ızgarasını itmez; mutfak kalem seçenek satırı okunur boyut ve renkte olur

- Task ID: V1-RMD-1204
- Status: InProgress
- Assignee: claude-code-session_019vXeYVJrYq7JQpapH7JbFg
- Work type: implementation
- Surface state: Existing

## Goal

Kasiyer denemesi 19 (bulgu 6 ve 7): kasa satış ekranında "Not ekle" düğmesi ürün ızgarasında dev bir boş kutu olarak görünür; mutfak panosunda kalem seçenek satırı 14 px, normal ağırlık ve soluk renktedir.

1. Kök neden (Not ekle): kasa satış ekranındaki `.catalog-workspace` (`.pos-workspace` içinde; aynı sınıfı yönetim katalog ekranı da kullanır, o değişmez) iki satırlı grid'dir (`auto 1fr`); "Not ekle" alanı araya girince `1fr` satırı o alan alır, ürün ızgarası örtük satıra düşer ve alan ekranın yarısına uzar. Düzeltme: alan yer kapladığı kadar yer tutar, ızgara kalan yüksekliği doldurur ve kaydırılır; alan yokken (mutfaksız mod, bildirim) ya da çoktan açıkken de aynı kalır.
2. Mutfak seçenek satırı (`kitchen-item-row__detail`, Tüm Gün `kitchen-allday-row__detail`): 16 px, ağırlık 600, ana yazı rengi; not satırı (uyarı rengi, 700) değişmez. Gerçek Chromium ölçümü kanıt klasörüne yazılır.

## Owned surface

- `evidence/V1-RMD-1204/**`
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/Clients/PosTerminal/src/catalogLayout.test.ts
  - src/Clients/PosTerminal/src/features/kitchen-operations/kitchenOptionRow.test.ts
  - src/Clients/PosTerminal/src/styles.css
  - src/Clients/PosTerminal/src/features/kitchen-operations/kitchen-operations.css
  - docs/CASHIER_UI_RULES.md
- Bu görev, başka bir task'ın owned surface alanını değiştiremez.

## In scope

1. Kırmızı test (CSS kuralları: ızgara satırı, seçenek satırı boyut/ağırlık/renk), düzeltme, canlı Chromium ölçümü, mutasyon (`cp` + `cmp`)
2. İki bağımsız qa incelemesi
3. PosTerminal ilgili vitest dosyaları ve istemci üretim derlemesi

## Out of scope

- Not alanının metni ve davranışı; mutfak kartı süre sayacı; sunucu

## Dependencies

- V1-RMD-1193

## Acceptance evidence

1. Kırmızı, yeşil ve mutant çıktıları; canlı ölçüm çıktısı; sonuç gerekçesi
2. client-build-gate çıktısı exit code 0
3. İki ardışık bağımsız qa-* incelemesi

## Handoff

- None
