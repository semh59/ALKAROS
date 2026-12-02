# V1-RMD-1209 - İade sınırı: kalan tutardan büyük istek, aynı karta ikinci tam iade ve kuruş yuvarlaması senaryoları otomatik testle kilitlenir

- Task ID: V1-RMD-1209
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: validation
- Surface state: Existing

## Goal

V1-RMD-1207'nin eksik bıraktığı üç iade sınırı senaryosu `RefundAfterWholePaymentRefundHttpTests` içinde test edilir. Ürün kodunda değişiklik beklenmez; test bir ürün hatası bulursa görev durdurulur, senaryo ve çıktı raporlanır, kod düzeltilmez.

1. Kalan tutardan büyük istek reddedilir: 225 TL hesap (Çorba 60, Hamburger 165), tek nakit ödeme 112,50 + kart 112,50, hiçbir iade yokken Hamburger (165) nakit ödemeden istenir. Beklenen: 409, kod `REFUND_AMOUNT_EXCEEDS_PAYMENT`, `refund_requests` satırı eklenmez.
2. Aynı karta ikinci tam iade reddedilir, iki durumda: (a) ilk tam iade `AwaitingManualRefund` iken ikinci tam iade isteği; (b) ilk tam iade fişle `Completed` olduktan sonra ikinci tam iade isteği. Her ikisi de 409 döner, kart iadesi toplamı 112,50'de kalır.
3. Kuruş yuvarlaması: hesap 100,00 = Ürün A 33,33 + Ürün B 33,33 + Ürün C 33,34; ödeme nakit 66,66 + kart 33,34. Sıra: A nakitten 33,33 iade (kabul); sonra C nakitten istenir: kalan nakit 33,33 olduğundan istek 33,33 ile sınırlanır ve kabul edilir (33,34 değil); kalan B 33,33 kartla istenir (kabul). Beklenen: tüm kalem iadeleri toplamı ≤ 100,00; nakit iade toplamı = 66,66; kart iade toplamı = 33,33; hiçbir ödeme kalanından fazla iade almaz.

Eşzamanlı iki iade isteği bu görevde test edilmez (kapsam dışı; yalnız not düşülür).

## Owned surface

- `evidence/V1-RMD-1209/**`
- tests/Host/Experience/Billing/RefundAfterWholePaymentRefundHttpTests.cs

## In scope

1. Kırmızı/yeşil: üç senaryo için test; gerekli seed yardımcısı aynı dosyada (ör. 33,33 / 33,33 / 33,34 ürünleri için) özel olarak tanımlanır. Hata kodları mevcut koddan okunup testte sabitlenir; uyuşmazlık ürün hatası sayılır.
2. Mutasyon (`cp` + `cmp`, her mutantta geri alma doğrulanır), en az 2-3 mutant:
   - M1: `PaymentRefunds.cs` içinde kalan tutar aşım kontrolü (`RefundAmountExceedsPaymentException`) devre dışı → senaryo 1 kırmızı.
   - M2: ödeme durum kontrolünde `Refunded` durumunun kabul edilmesi → senaryo 2b kırmızı.
   - M3: kalem isteğinin `Math.Min(itemsAmount, amount)` sınırlaması kaldırılır → senaryo 3 kırmızı (33,34 kabul edilir).
   Mutantlar `src/Host/Experience/Billing/PaymentRefunds.cs` üzerinde yapılır; bu dosya yazma yüzeyinde değildir, yalnız geçici olarak değiştirilir ve `cp` yedeğiyle geri alınıp `cmp` ile doğrulanır (V1-RMD-1207 kalıbı). Kalıcı diff bu dosyada üretilmez; geri alma doğrulanamazsa görev durur.
3. İki bağımsız qa-* incelemesi.

## Out of scope

- Ürün kodu düzeltmesi (`PaymentRefunds.cs` dahil); eşzamanlı iki iade isteği testi; yeni API; kasiyer ekranı.

## Dependencies

- V1-RMD-1207

## Acceptance evidence

1. Yeşil test çıktısı (geçen/toplam), kırmızı ve mutant çıktıları; hangi mutantın hangi testte kırıldığı.
2. İki bağımsız qa-* incelemesi.
3. Elle senaryo: masada 225 TL hesap, 112,50 nakit + 112,50 kart; Hamburger 165 nakitten istendiğinde 112,50'den büyük olduğu için reddedilir; kart iadesi tamamlandıktan sonra aynı karta ikinci iade denenir ve reddedilir.

## Handoff

- None
