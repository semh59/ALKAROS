# V1-RMD-1210 sonuç

- Görev: İade tavanı koruyucuları senaryo testleri (test-only)
- Değişen dosya: `tests/Host/Experience/Billing/RefundAfterWholePaymentRefundHttpTests.cs` (+122 satır, `diff.patch`)
- Ürün kodu: değişmedi (`src/Host/Experience/Billing/PaymentRefunds.cs` mutasyon sonrası `cp`+`cmp` ile geri alındı, `git diff` boş)

## Yeşil test

- Dosya: `green-run.log`. 8/8 geçti (`Başarılı: 8, Toplam: 8`). Filtre: dosyadaki 4 mevcut + 4 yeni test.
- Yeni testler: 1 kalan tutar aşımı (409 `REFUND_AMOUNT_EXCEEDS_PAYMENT`, iade satırı yok); 2a ikinci tam kart iadesi `AwaitingManualRefund` iken (409 `REFUND_ALREADY_REQUESTED`); 2b fişle `Completed` sonrası (409 `PAYMENT_NOT_REFUNDABLE`); 3 kuruş (100,00 = 33,33 + 33,33 + 33,34; nakit 66,66, kart 33,34; toplam 100,00).

## Ürün hatası değil: kuruş beklentisi düzeltildi

- İlk çalıştırma (`expectation-mismatch-run.log`): kart iadesi 33,34 çıktı, plan 33,33 bekliyordu.
- Neden: `PaymentRefunds.cs` (PriceItemsAsync yakınında) kuruş carry'yi bilinçli kodlar. Sınırlanan C isteği 0,01 ödenmemiş bırakır, sonraki kalem iadesi onu öder. Kart tam 33,34 öder, toplam 100,00 = ödenen; invariant tutar.
- Test beklentisi 33,34 olarak düzeltildi, toplam `Assert.Equal(100m, ...)` ile sabitlendi.
- Plan dosyasındaki "kart 33,33" ifadesi yanlış tahmin. Plan gövdesi bu görevde değiştirilemez; ayrı plan düzeltmesi gerekir.

## Mutasyon (`mutants-summary.txt`)

| Mutant | Değişiklik | Sonuç |
|---|---|---|
| M1 | kalan tutar aşım kontrolü devre dışı (`if (false)`) | öldü: 2 test kırmızı (mevcut `AnItemRefundStillCannot...`, yeni kalan-tutar testi) |
| M2 | ödeme durumunda `Refunded` kabul edilir | yaşadı: 8/8 yeşil. İkinci guard (`amount <= 0`) aynı `PAYMENT_NOT_REFUNDABLE` kodunu üretir; gözlemlenebilir davranış aynı, eşdeğer mutant |
| M3 | `Math.Min(itemsAmount, amount)` yerine `amount = itemsAmount` | öldü: 3 test kırmızı (kuruş senaryosu dahil) |
| M4 | aynı açık iade isteği tekrarında hata atılmaz | öldü: 1 test kırmızı (2a) |

- Öldürülen: 3 (M1, M3, M4). Yaşayan: 1 (M2), gerekçesi yukarıda.
- Geri alma: her mutantta `cp` yedeği + `cmp` (RESTORED), son `FINAL_RESTORE_OK`.

## Eşzamanlılık

- Eşzamanlı iki iade isteği bu görevde test edilmedi (kapsam dışı, not).

## Build

- `build.log`: `dotnet build` (Billing test projesi), exit 0. Uyarı/hata yok.

## Notlar

- Tam sınıf (`PaymentRefundHttpTests` filtresi, çok sayıda test) çalıştırması çok uzun sürdü; kanıt için 8 testlik method filtresi kullanıldı.
- 1209 ile aynı dosya ve aynı üç senaryo kapsamı; 1209 plan metni de "kart 33,33" bekliyor, o görevde aynı düzeltme gerekir.
