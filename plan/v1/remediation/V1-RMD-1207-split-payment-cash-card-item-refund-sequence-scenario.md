# V1-RMD-1207 - Bölünmüş ödemede nakit kalem iadesi, kart fişli tam iade ve kalan kalem iadesi senaryosu otomatik testi

- Task ID: V1-RMD-1207
- Status: InProgress
- Assignee: claude-code-session_019vXeYXReP8qTN9TKjDKNdn
- Work type: validation
- Surface state: Existing

## Goal

Gerçek kullanım senaryosu otomatik testle kilitlenir: hesap 225 TL (Çorba 60 + Hamburger 165), ödeme nakit 112,50 + kart 112,50 (kart fişli, elle tamamlanan iade). Sıra: (1) Çorba kalemi nakit ödemeden iade edilir (60); (2) kart ödemesinin tamamı iade edilir (112,50, fişle tamamlanır); (3) kalan Hamburger kalemi iadesi nakit ödemeden istenir. Beklenen: toplam iade ≤ ödenen (225); hiçbir ödemenin kalanından fazla iade kabul edilmez; her adımın kabul veya ret sonucu doğru; hesap sonunda tamamen iade edilmiş olarak kapanır.

Ürün kodunda değişiklik beklenmez. Test bir ürün hatası bulursa görev durdurulur ve senaryo ile çıktı bildirilir; kod kendi kafana göre düzeltilmez.

1. Nakit ödemeden Çorba (60) iadesi: onaylanır, 60 nakit çıkar.
2. Kart ödemesinin tamamı (112,50): onaylanır, `AwaitingManualRefund`; fiş numarasıyla tamamlanır.
3. Hamburger (165) kalemi nakit ödemeden istenir: kalan nakit 52,50 olduğundan istek 52,50 ile sınırlanır ve kabul edilir; hesap 225 ile kapanır.
4. Ret: kart ödemesi tamamen iade edildikten sonra kart ödemesine yapılan kalem iadesi reddedilir.
5. Mutasyon: iade tutarı sınırını gevşeten en az 2 mutant öldürülür (ör. sınırlı tutarın kalan yerine tam kalem tutarı alınması; ödeme kalanının yok sayılması).

## Owned surface

- `evidence/V1-RMD-1207/**`
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - tests/Host/Experience/Billing/RefundAfterWholePaymentRefundHttpTests.cs
- Bu görev, başka bir task'ın owned surface alanını değiştiremez.

## In scope

1. Kırmızı/yeşil test (aynı test sınıfı: `PaymentRefundHttpTests`; kendi bill seed'i: Çorba 60, Hamburger 165), mutasyon (`cp` + `cmp`)
2. İki bağımsız qa incelemesi
3. İlgili Host iade testleri

## Out of scope

- Sunucu iade hesabı ve kural değişikliği (V1-RMD-1201); kasiyer ekranı; fiş; yeni API

## Dependencies

- V1-RMD-1201

## Acceptance evidence

1. Yeşil test çıktısı (geçen/toplam), mutant çıktıları; sonuç gerekçesi
2. İki ardışık bağımsız qa-* incelemesi
3. Elle senaryo: masada 225 TL hesap, 112,50 nakit + 112,50 kart; müşteri Çorbayı nakit iadesiyle geri ister, kart iadesi fişle tamamlanır, sonra Hamburger iadesi istenir ve kalan nakit kadar kabul edilir; hesap kapanır

## Handoff

- None
