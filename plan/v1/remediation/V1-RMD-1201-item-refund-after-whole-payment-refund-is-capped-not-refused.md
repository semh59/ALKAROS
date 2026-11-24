# V1-RMD-1201 - Bütün ödemesi iade edilmiş hesabın kalan kalemi, ödemede kalan tutarla sınırlanarak iade edilir

- Task ID: V1-RMD-1201
- Status: InProgress
- Assignee: claude-code-session_019vXeYZLNSUCBpqVmhFZUQZ
- Work type: implementation
- Surface state: Existing

## Goal

Kasiyer denemesi 19 (bulgu 1, yüksek): bölünmüş ödemeli hesapta (nakit + kart) bir kalem nakitten, sonra kart ödemesi "kalanı iade" ile bütün olarak iade edilince, kalan kalemin (Hamburger) ürün bazlı iadesi "İade tutarı seçilen ödemenin kalan tutarını aşıyor" diye reddedilir ve kasiyer parayı geri verip hesabı kapatamaz. Kök neden: bütün ödemeli iade kalem kaydı bırakmaz; kalemler tam fiyatıyla iade edilebilir görünür, oysa ödemede yalnız kalan para vardır (`PaymentRefundStore.RequestAsync` kalem tutarını ödemenin kalanıyla kıyaslar).

Düzeltme: kalem tutarı ödemenin kalanını, hesapta kalemsiz (bütün ödeme) iade edilmiş tutar kadar aşabilir; istek tutarı yine `min(kalem tutarı, ödemenin kalanı)` olur. Böylece para doğru ödemeden çıkar, ödemenin kalanından fazla iade imkânsız kalır; kalemsiz iade yokken mevcut ret ("Başka ödeme seçin") aynen sürer.

## Owned surface

- `evidence/V1-RMD-1201/**`
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - tests/Host/Experience/Billing/RefundAfterWholePaymentRefundHttpTests.cs
  - src/Host/Experience/Billing/PaymentRefunds.cs
  - src/Modules/Payments/PaymentAggregate/PostgresRefundRequestRepository.cs
- Bu görev, başka bir task'ın owned surface alanını değiştiremez.

## In scope

1. Kırmızı test (gerçek senaryo: iki nakit ödeme, bir kalem birinden, ikinci ödeme bütün iade, kalan kalem birinciden; fazla iade ve kalemsiz iade yokken ret), düzeltme, mutasyon (`cp` + `cmp`)
2. İki bağımsız qa incelemesi
3. İlgili Host testleri ve build exit code 0

## Out of scope

- Kısmen iade edilmiş ödemede "bütün ödemeyi iade et" bloğunun görünmesi ve sayfa başlığındaki "Hesap Ödendi" (istemci); iki ödemeden bölünmüş kalem iadesi

## Dependencies

- V1-RMD-1199

## Acceptance evidence

1. Kırmızı, yeşil ve mutant çıktıları; sonuç gerekçesi
2. İki ardışık bağımsız qa-* incelemesi

## Handoff

- None
