# V1-RMD-1267 - Müşteri ekranı kalan adedi lokasyonsuz stok kalemi için 0 göstermez (kanıt testi; sapma yoksa düzeltme yok)

- Task ID: V1-RMD-1267
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

Kural: lokasyonsuz stok kalemi ürünü "kalan 0" olarak göstermez. Müşteri ekranı kalan adedi (`src/Host/DualScreen/DualScreenStore.cs` ~244, `remaining.remaining_count`) bu kuralı mevcut kodla sağlıyor olabilir: lokasyonsuz kalemin bakiye satırı yoktur, `MIN` NULL'u yok sayar ve ürün sınırsız (NULL) görünür. Bu görev önce kırmızı kanıt testi yazar. Kırmızı çıkarsa düzeltilir; kırmızı çıkmazsa düzeltme yapılmaz, test koruma olarak kalır ve sonuç raporlanır.

## Owned surface

- `plan/v1/remediation/V1-RMD-1267-customer-screen-unlocated-remaining-count-probe.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1267/**`

- Sınırlı ek — aşağıdaki yol başka görevlerin (Done veya ilgili) sahipliğindedir; bu görev yalnız listelenen değişikliği yapar
(geri-tik olmadan):

  - tests/Host/MigrationComposition/DualScreen/DualScreenStoreTests.cs (yalnız lokasyonsuz kalemli ürün için bir test ekleme)

## Dependencies

- None

## Acceptance evidence

- Lokasyonsuz kalemli tek eşlemesi olan ürün müşteri kataloğunda kalır ve kalan adedi NULL (sınırsız) döner; test ile kanıtlanır.
- Kırmızı/yeşil sonucu `evidence/V1-RMD-1267/**` altında tutulur.

## Handoff

- None
