# V1-RMD-1205 - Kısmen iade edilmiş ödemede "İade iste" bloğu kalır ve sayfa başlığı iadeyi anar

- Task ID: V1-RMD-1205
- Status: InProgress
- Assignee: claude-code-session_019vXeYVJrYq7JQpapH7JbFg
- Work type: implementation
- Surface state: Existing

## Goal

Kasiyer denemesi 19 (bulgu 1, istemci belirtileri): bir ödemesinden kısmi iade yapılmış (`PartiallyRefunded`) hesapta ödeme sayfası (1) o ödemenin kalanını iade etmek için "İade iste" bloğunu göstermez (`renderRefundLines` yalnız `Approved` ödemeleri listeler; sunucu `PartiallyRefunded` ödemenin kalanının iadesini kabul eder), (2) 172,50 iade edilmiş hesapta bile "Hesap Ödendi / Bu hesabın tamamı tahsil edildi." yazar.

1. `PartiallyRefunded` ödeme de "İade iste" bloğunda listelenir; etiketinde ödemenin kalan tutarı (ödeme tutarı eksi tamamlanmış iadeler) yazılır, istek aynı uçla gider (sunucu kalanı iade eder).
2. Hesap `Paid` iken tamamlanmış iade varsa başlık metni "Bu hesabın tamamı tahsil edildi; X iade edildi." olur (X: tamamlanmış iade isteklerinin toplamı; V1-RMD-1199 ile aynı kaynak).

## Owned surface

- `evidence/V1-RMD-1205/**`
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/Clients/Cashier/wwwroot/payments/split-payment/split-payment.js
  - tests/Clients/StaticApps/split-payment-refunds.test.js
- Bu görev, başka bir task'ın owned surface alanını değiştiremez.

## In scope

1. Kırmızı test (kısmen iade edilmiş ödeme listelenir ve kalan tutar yazılır; iadeli kapanışta başlık iadeyi anar; iadesiz hesapta metin değişmez), düzeltme, mutasyon (`cp` + `cmp`)
2. İki bağımsız qa incelemesi
3. StaticApps ilgili testleri ve istemci üretim derlemesi

## Out of scope

- Sunucu iade hesabı (V1-RMD-1201); ürün bazlı iade bloğu; başka sayfa başlıkları

## Dependencies

- V1-RMD-1201

## Acceptance evidence

1. Kırmızı, yeşil ve mutant çıktıları; sonuç gerekçesi
2. client-build-gate çıktısı exit code 0
3. İki ardışık bağımsız qa-* incelemesi

## Handoff

- None
