# V1-RMD-1274 - Eşzamanlı iki kasa sayımı iki satır yazabilir (F0420, yalnız plan)

- Task ID: V1-RMD-1274
- Status: Planned
- Assignee: claude-code-session_019vXeYXaBqRzc452EPJbuxS
- Work type: remediation
- Surface state: Planned

## Goal

V1-RMD-739 doğrulama kaydı F0420 (`evidence/V1-RMD-739/findings/low-A.md:77`): iki eşzamanlı istek aynı kasa oturumu için
iki sayım satırı yazabilir. Kayıt B017 / V1-RMD-479 olarak "yalnız denetim izi" diye sınıflanmış. Bu görev yalnız
planlanır; kod değişikliği, kanıt ve kabul bu görevde yapılmaz. Kapsam ve kod yüzeyi bu görevin kendi başlangıç
commit'inde (`InProgress`) doğrulanır.

## Owned surface

- `plan/v1/remediation/V1-RMD-1274-cash-count-simultaneous-double-row.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1274/**`

## In scope

1. Kasa sayımı yazan kod yolunu ve kilit/durum denetimini kaynaktan doğrulamak (`src/Modules/Cash/**`,
   `src/Host/DualScreen/**` ilgili kısım).
2. İki eşzamanlı sayımın iki satır yazıp yazamadığını kırmızı testle göstermek.
3. Düzeltme kapsamının kendi başlangıç commit'inde sahiplenilmesi.

## Out of scope

- Bu plan commit'inde hiçbir kaynak dosyası değişmez.
- Kapanış (`V1-RMD-790`) ve nakit kapanış kuralı değişmez.

## Dependencies

- V1-RMD-739

## Acceptance evidence

- Bu görev yalnız plan olarak kapanır; kod kabul kanıtı başlangıç commit'inde tanımlanır.
- `python tools/plan-audit/plan_audit_tool.py validate` çıktısı, "Validation errors" satırı dahil.

## Handoff

- None
