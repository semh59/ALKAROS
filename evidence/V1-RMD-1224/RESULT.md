# V1-RMD-1224 sonuç

## Durum: KAPATILDI

- Sorun: kod sayfası 857'de ₺ yok; ürün ve simülatör `?` basıyordu.
- Değişiklik: `EscPosEncoding.Encode` ₺ (U+20BA) karakterini her iki profilde (cp857 ve Ascii) `TL` metnine çevirir (ordinal). Simülatör `encodeCp857` ve `encodeAscii` aynı kuralı uygular. Fixture `lira.cp857Hex` `3f` → `544c`; `_note` güncellendi. Diğer karakterler değişmez.
- Kırmızı: `red-tests.txt` (PrinterLabFixtureTests 1 başarısız), `red-sim.txt` (lira beklentileri başarısız).
- Yeşil:
  - PrintQueue (PrinterLabFixture, TcpEscPos, CashDrawerKick): 59/59 (`final2-tests.txt`).
  - Simülatör `node --test`: exit 0 (`final2-sim.txt`).
- Mutasyon (cp yedeği + cmp geri alma, C# PrintQueue filtreli):
  - M1 TL dönüşümü kaldırıldı: 1 başarısız (`mut-M1-no-tl-substitution-test.txt`).
  - M2 `TL` yerine `T L`: 1 başarısız (`mut-M2-tl-with-space-test.txt`).
  - Dosya geri alındı ve yeniden derlendi (`final-rebuild.txt`).
- Eklenen kontrol: € karakteri cp857'de `3f` (desteklenmeyen karakter hâlâ `?`).
- Bağımsız incelemeler: `REVIEWS.md`.

## Kalan notlar (bu görev dışı, raporlandı)

- `docs/operations/yazici-test-ortami.md` satır 89 hâlâ "₺ yerine ? basar" diyor. Belge 1224 yüzeyinde değil; ayrı belge görevi gerekir.
- Simülatör mutantı ve Ascii beklentisinin ayrı mutant kanıtı yok (C# mutantları ortak yolu sınıyor).
- Fiş sütun hizalaması ₺ 1 karakter sayıyor, basılan metin 2 karakter; sınır durumu, yazıcıda denenmedi.
- Güvenlik incelemesi (önceden var olan konu): kullanıcı alanlarındaki kontrol karakterleri fiş metnine süzülmeden giriyor olabilir; doğrulanmadı, ayrı görev.
