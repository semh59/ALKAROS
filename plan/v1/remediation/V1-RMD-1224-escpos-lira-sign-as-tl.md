# V1-RMD-1224 - ESC/POS kodlamasında ₺ işaretinin "TL" olarak yazılması

- Task ID: V1-RMD-1224
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

Kod sayfası 857'de ₺ (U+20BA) karakteri yoktur; `EscPosEncoding.Encode` bu karakteri `?` olarak basar. Fiş üzerinde tutar yerine soru işareti çıkar. Düzeltme: `Encode` ₺ karakterini her iki profilde (cp857 ve Ascii) `TL` metnine çevirir. Simülatör ve fixture (V1-RMD-1212) aynı kuralı taşır ve onların ₺ beklentisi `?` yerine `TL` olur.

## Owned surface

- `evidence/V1-RMD-1224/**`
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/Modules/Kitchen/PrintQueue/EscPosEncoding.cs (yalnız `Encode` içinde ₺→TL dönüşümü; ESC/POS kodlama sahipliğinde)
  - tests/Modules/Kitchen/PrintQueue/PrinterLabFixtureTests.cs (yalnız lira testleri, satır 40–43 civarı; V1-RMD-1212 sahipliğinde)
  - tools/printer-lab/escpos-fixtures.json (yalnız `lira` alanı ve `_note`; V1-RMD-1212 sahipliğinde)
  - tools/printer-lab/printer-sim.mjs (yalnız `encodeCp857` ve `encodeAscii` içinde ₺→TL; V1-RMD-1212 sahipliğinde)
  - tools/printer-lab/printer-sim.test.mjs (yalnız lira ve ascii beklentileri; V1-RMD-1212 sahipliğinde)

## In scope

1. `EscPosEncoding.Encode`: ₺ → `TL` (ordinal) her iki profilde, kodlamadan önce.
2. Fixture: `lira.cp857Hex` `3f` → `544c` (T, L); `_note` güncellenir; `text` değişmez.
3. Simülatör: `encodeCp857` ve `encodeAscii` ₺ → `TL`; testler: cp857 ve ascii beklentileri `TL`.
4. C# testleri (`PrinterLabFixtureTests`): cp857 Epson ve Ascii profili için `TL` beklentisi.
5. Kırmızı: yeni beklentiler kod değişmeden önce kırmızı (`red-*.txt`); `node --test tools/printer-lab/printer-sim.test.mjs` ve PrintQueue testleri.
6. Yeşil: PrintQueue testleri (ilgili sınıflar) exit 0; `node --test tools/printer-lab/printer-sim.test.mjs` exit 0.
7. Mutasyon (cp + cmp geri alma, en az 2): M1 `Encode` ₺ dönüşümü kaldırılır → C# ve Node lira testleri kırmızı; M2 `TL` yerine `T L` (boşluklu) → lira testleri kırmızı.
8. Derleme: PrintQueue test projesi build exit code 0.

## Out of scope

- Ürün dışındaki para birimi biçimi, fiş metni ve fiş düzeni.
- ₺ harici karakterler; Turkish harf eşlemesi (1212) değişmez.
- Ekran (istemci) metinleri.

## Dependencies

- V1-RMD-1212

## Acceptance evidence

1. Kırmızı: yeni `TL` beklentileri kod değişmeden önce başarısız (`evidence/V1-RMD-1224/red-*.txt`).
2. Yeşil: PrintQueue ilgili testler ve `printer-sim.test.mjs` exit code 0.
3. Mutasyon M1 ve M2 kırmızı, `cmp` ile geri alındı.
4. Allowlist diff, plan-audit ve consistency-audit temiz; iki bağımsız qa incelemesi `evidence/V1-RMD-1224/REVIEWS.md`.

## Handoff

- None
