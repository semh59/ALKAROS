# V1-RMD-1206 - Müşteri ekranı iade iletisi "₺20,00" biçiminde yazar (kasiyer ekranıyla aynı)

- Task ID: V1-RMD-1206
- Status: InProgress
- Assignee: claude-code-session_019vXeYXReP8qTN9TKjDKNdn
- Work type: implementation
- Surface state: Existing

## Goal

Müşteri ekranında tutar biçimi kasiyer ekranı ve fişlerle aynı olmalı: `₺20,00` (₺ önde, virgül ondalık, tr-TR). Ekrandaki tutarların çoğu (ara toplam, ödenen toplam, kalem fiyatları) istemcide `formatMoney` ile zaten bu biçimde çizilir. Sapma sunucunun ürettiği iade iletisinde: `CustomerDisplayPaymentProgress.BillRefundedMessage` metni `DualScreenApplication.FormatLira` ile `20,00 ₺` (₺ sonda) yazar; müşteri ekranı bu metni olduğu gibi gösterir. Düzeltme: iade iletisi `₺` önde, aynı tr-TR `N2` biçimiyle yazılır.

1. Sunucu iade iletisi `İade tamamlandı. ₺X iade edildi.` biçiminde üretilir (X: tr-TR, iki ondalık, binlik nokta: `₺1.250,50`).
2. Müşteri ekranı istemcisi iletiyi değiştirmeden çizer; istemci tarafındaki toplam, iade ve ödenen tutarlarının `₺20,00` biçiminde kaldığı test edilir.
3. Kasiyer ekranının sunucu hata metinleri (`FormatLira`, `Tutar kalan 40,00 ₺'yi aşıyor.`) bu görevin dışındadır ve değişmez; bu tutarsızlık görev sonucunda ayrıca bildirilir.

## Owned surface

- `evidence/V1-RMD-1206/**`
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/Host/DualScreen/CustomerDisplayPaymentProgress.cs
  - tests/Host/MigrationComposition/DualScreen/CustomerDisplayStatementTests.cs
  - src/Clients/PosTerminal/src/routes/CustomerDisplay.test.tsx
- Bu görev, başka bir task'ın owned surface alanını değiştiremez.

## In scope

1. Kırmızı test (C#: iade iletisi `₺10,00`, `₺100,00`, `₺60,00`, `₺1.250,50` bekler; istemci: sunucu biçimindeki iletinin çizilmesi ve ödenen toplam/iade tutarlarının `₺` önde kalması), düzeltme, mutasyon (`cp` + `cmp`)
2. İki bağımsız qa incelemesi
3. İlgili MigrationComposition DualScreen testleri, PosTerminal CustomerDisplay vitest ve istemci üretim derlemesi

## Out of scope

- `FormatLira` ve kasiyer ekranı hata metinleri (`TENDER_OVER_ALLOCATION` vb.; kasiyer testleri `40,00 ₺` bekler)
- Fiş (yazıcı) tutar biçimi; müşteri ekranı tasarımı; iade hesabı

## Dependencies

- V1-RMD-1202

## Acceptance evidence

1. Kırmızı, yeşil ve mutant çıktıları; sonuç gerekçesi
2. client-build-gate çıktısı exit code 0
3. İki ardışık bağımsız qa-* incelemesi
4. Elle senaryo: müşteri ekranında ödenmiş hesap iade edilince "İade tamamlandı. ₺X iade edildi." iletisi ₺ önde görünür

## Handoff

- None
