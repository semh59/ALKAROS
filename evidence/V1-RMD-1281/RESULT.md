# V1-RMD-1281 sonuç kanıtı

Başlangıç commit'i (`--base`): aeb126043 (InProgress baseline). Kod commit'i: 5f866f05f.

## Değişiklik

- `KitchenOperationsWorkspace.tsx` `allDayGroups`: `|| item.isHeld` ile bekletilen kalemler toplamdan çıkarıldı. Hash: `kitchen-workspace-sha256.txt`.
- `KitchenOperationsWorkspace.test.tsx`: `V1-RMD-1281` testi (bekletilen kalem rozetle görünür, Tüm gün satırı yok).

## Kırmızı, yeşil, mutasyon

| Kontrol | Sonuç | Kanıt |
|---|---|---|
| Kırmızı: düzeltme öncesi | exit 1, 1 başarısız / 78; "length +0 but got 1" | `red-held-allday.log` |
| Yeşil: hedefli kitchen testi | exit 0, 78/78 | `green-kitchen-targeted.log` |
| Yeşil: tam PosTerminal vitest | exit 0, 136 dosya, 1674/1674 | `green-full-vitest.log` |
| tsc --noEmit | exit 0 | `typecheck.log` |
| Client build gate `--base aeb126043` | exit 0 | `client-build-gate.txt` |
| M1 bekletilen dışlama kaldırıldı | exit 1, 1 başarısız / 78 | `mutation-1-held-exclusion-removed.log` |
| M2 koşul ters çevrildi | exit 1, 11 başarısız / 78 | `mutation-2-held-inverted.log` |

Her mutasyondan sonra dosya cp ile geri alındı; cmp eşit.

## Takip notları (kapsam dışı, bu görevde yapılmadı)

- `openItemCount` bekletilen kalemleri sayıyor (yoğunluk eşiği ve açık kalem göstergesi). Ayrı karar.
- Yorum (~248-254) "openItemCount ile aynı filtre" diyor; güncel değil.
- Tüm bekletilen durumda Tüm gün boş durum metni yanıltıcı olabilir.
