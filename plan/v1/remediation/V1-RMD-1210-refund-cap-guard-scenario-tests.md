# V1-RMD-1210 - İade tavanı koruyucuları: kalan tutar aşımı, tekrarlanan tam kart iadesi ve kuruş sınırı senaryo testleri

- Task ID: V1-RMD-1210
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: validation
- Surface state: Existing

## Goal

Bölünmüş ödemede iade tavanını koruyan üç davranış `RefundAfterWholePaymentRefundHttpTests` içinde otomatik testle kilitlenir. Ürün kodunda değişiklik beklenmez; test bir ürün hatası bulursa görev durur, senaryo ve çıktı raporlanır, kod düzeltilmez.

1. Kalan tutardan büyük kalem iadesi reddedilir: hesap 225 TL (Çorba 60, Hamburger 165); ödeme nakit 112,50 + kart 112,50; hiçbir iade yokken Hamburger nakit ödemeden istenir. Beklenen: 409, kod `REFUND_AMOUNT_EXCEEDS_PAYMENT`, `refund_requests` satırı oluşmaz.
2. Aynı karta ikinci tam iade reddedilir, iki durum ayrı testtir: (a) ilk tam kart iadesi `AwaitingManualRefund` iken ikinci tam istek; (b) ilk tam kart iadesi fişle `Completed` olduktan sonra ikinci tam istek. Beklenen: (a) 409 `REFUND_ALREADY_REQUESTED`, (b) 409 `PAYMENT_NOT_REFUNDABLE`; kart iadesi toplamı 112,50'de kalır. Kodlar `PaymentRefunds.cs` ve açık iade benzersizlik indeksinden doğrulanır; uyuşmazlık ürün hatası sayılır.
3. Kuruş sınırı: hesap 100,00 = Ürün A 33,33 + Ürün B 33,33 + Ürün C 33,34; ödeme nakit 66,66 + kart 33,34. Sıra: A nakitten 33,33 kabul; C nakitten istenir, kalan nakit 33,33 olduğundan 33,34 değil 33,33 kabul; B kartla 33,33 kabul. Beklenen: kalem iadeleri toplamı ≤ 100,00; nakit iade toplamı 66,66; kart iade toplamı 33,33.

Eşzamanlı iki iade isteği bu görevin kapsamı dışındadır; yalnız not olarak kalır.

## Owned surface

- `evidence/V1-RMD-1210/**`
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - tests/Host/Experience/Billing/RefundAfterWholePaymentRefundHttpTests.cs

## In scope

1. Kırmızı/yeşil: üç senaryo için test; üç ürünlü hesap için seed yardımcısı aynı dosyada tanımlanır; hata kodları koddan okunup sabitlenir.
2. Mutasyon (`cp` yedeği + `cmp` ile geri alma doğrulaması, her mutantta): `src/Host/Experience/Billing/PaymentRefunds.cs` geçici olarak değiştirilir, kalıcı diff üretilmez. En az 3 iade-sınırı gevşetme mutantı:
   - M1: kalan tutar aşım kontrolü (`RefundAmountExceedsPaymentException`) devre dışı → senaryo 1 kırmızı.
   - M2: ödeme durum kontrolünde `Refunded` kabul edilir → senaryo 2b kırmızı.
   - M3: kalem isteğindeki `Math.Min(itemsAmount, amount)` sınırı kaldırılır → senaryo 3 kırmızı (33,34 kabul edilir).
3. İki bağımsız qa-* incelemesi (salt okunur).

## Out of scope

- Ürün kodu düzeltmesi; eşzamanlı iki iade isteği testi; yeni API; kasiyer veya müşteri ekranı; iade hesap kuralı değişikliği.

## Dependencies

- V1-RMD-1207

## Acceptance evidence

1. Kırmızı ve yeşil test çıktısı (geçen/toplam); her mutantın hangi testte kırıldığı; geri alma `cmp` çıktısı.
2. İki bağımsız qa-* incelemesi.
3. Elle senaryo: masada 225 TL hesap, 112,50 nakit + 112,50 kart; Hamburger 165 nakitten istendiğinde reddedilir; kart iadesi fişle tamamlandıktan sonra aynı karta ikinci tam iade denenir ve reddedilir.

## Handoff

- None
