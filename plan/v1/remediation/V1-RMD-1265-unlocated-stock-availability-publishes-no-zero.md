# V1-RMD-1265 - Lokasyonsuz stok kalemi çevrim içi müsaitliği 0 yayınlatmaz; ürün yalnız lokasyonlu kalemlerle hesaplanır (V1-RMD-1264 yerine, A kısmı)

- Task ID: V1-RMD-1265
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

Varsayılan lokasyonu olmayan stok kalemi, bu kalemi taşıyan ürünü müsaitlik yayınında "tükendi" (0) olarak göndermez; bu bir satış durdurma değil, uyarı listesinin işidir. Ürünün müsaitliği yalnız lokasyonlu kalemlerden hesaplanır. Yalnız lokasyonsuz kalemi olan ürün yayına girmez. Günlük menü sayacı işi (V1-RMD-1264 B kısmı) bu görevde değildir.

## Owned surface

- `plan/v1/remediation/V1-RMD-1265-unlocated-stock-availability-publishes-no-zero.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1265/**`

- Sınırlı ek — aşağıdaki yollar başka görevlerin (Done veya ilgili) sahipliğindedir; bu görev yalnız listelenen değişikliği yapar
(geri-tik olmadan):

  - src/Modules/OnlineOrdering/AvailabilityPublishing/AvailabilityPublicationService.cs (yalnız `ObserveAsync` SQL'inde lokasyonsuz stok kalemini müsaitlik hesabından çıkarma)
  - tests/Modules/OnlineOrdering/AvailabilityPublishing/AvailabilityPublicationTests.cs (yalnız lokasyonsuz kalem testleri ve bunların fixture yardımcısı)

## Dependencies

- V1-RMD-1263

## Acceptance evidence

- Lokasyonlu ve lokasyonsuz kalemi olan ürün, yalnız lokasyonlu kalemin müsaitliğiyle yayınlanır (0 değil); test ile kanıtlanır.
- Yalnız lokasyonsuz kalemi olan ürün yayına girmez (0 yayınlanmaz); test ile kanıtlanır.
- Kırmızı testler düzeltmeden önce başarısız olduğu evidence altında kayıtlıdır.
- Kanıt `evidence/V1-RMD-1265/**` altında tutulur.

## Handoff

- None
