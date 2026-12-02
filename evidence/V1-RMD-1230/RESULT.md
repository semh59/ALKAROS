# V1-RMD-1230 sonuç

- Baseline: fa89b7d3e (InProgress). Plan commit: 0ce9b7277.
- Kanıt: PendingConfirmation yalnız QR (ve NFC yaş kısıtlı) onay bekleyen durumdur (src/Modules/Orders/OrderAggregate/OrderEnums.cs; docs/design/modules/qr-nfc-ordering.md; NfcOrderingStore.cs). Kodda ve testlerde bu durumdan adisyon açmaya bağlı bir kural yok; adisyon yasağı Draft için zaten vardı. Karar: kasıtlı davranış yok, düzeltme uygulandı.
- Değişen yollar: src/Host/Experience/Billing/BillingSplitStore.cs (iki durum kontrolü: kilit öncesi ve kilit sonrası), tests/Host/Experience/Billing/BillingSplitHttpTests.cs (yeni test, 18 satır ekleme), evidence/V1-RMD-1230/**, plan Status.
- Satır sonu notu: ilk düzeltme turunda Edit aracı test dosyasının karışık satır sonlarını (HEAD'de LF satırlar) CRLF'ye çevirmiş ve diff 766 satıra çıkmıştı; dosya HEAD baytlarından yeniden kuruldu, güncel diff 18 ekleme (diff.txt).
- Kırmızı (düzeltme öncesi): red-pending-confirmation.txt. Beklenen 409, gelen 200 OK; 1/1 başarısız.
- Yeşil (düzeltme sonrası, son kod): build-final.txt exit 0; BillingSplitHttpTests 92/92 (green-billing-split-class-final.txt). Önceki tam proje koşusu: Billing.Tests 421/421 (green-billing-tests.txt, satır sonu düzeltmesinden önce).
- Mutasyonlar (cp yedeği, mutasyon, test, cp geri alma, cmp; mutation-cmp-log.txt):
  - M1 her iki kontrolden PendingConfirmation kaldırıldı: yeni test kırmızı (1 başarısız). Öldürüldü.
  - M2 (planlanan: yalnız kilit öncesi kontrol): test yeşil (1/1). Yaşadı. Neden: kilit sonrası kontrol aynı 409'u verir; sıralı HTTP testi bunu ayırt edemez. Kanıt: mutation-M2-prelock-check-unguarded.txt.
  - Ek M2b (yalnız kilit sonrası kontrol kaldırıldı): test yeşil (1/1), yaşadı; mutation-M2-post-lock-recheck-unguarded.txt. Bu varyant için de aynı neden geçerli.
- Kanıt özeti: diff.txt, diff-status.txt (yalnız iki kaynak/test dosyası + evidence), plan-audit-validate.txt (0 hata, 0 uyarı), consistency-audit.txt (clean).
- qa incelemeleri: REVIEWS.md (iki tur; son turda iki PASS).

## Kalan riskler (bu görevde değişmedi)
- Kilit sonrası kontrolü koruyan eşzamanlılık testi yok (M2 yaşadı). Kapatma yolu: KitchenlessAddHttpTests.cs:337-366 kilit tutma kalıbı; ayrı takip görevi gerekir (plan tek test metodu sınırı koyuyor).
- İstemci metni: src/Clients/PosTerminal/src/features/billing/billingApi.ts:28 bu 409 için "önce siparişi gönderin" diyor; onay bekleyen siparişte gereken işlem garson onayıdır. Kapsam dışı istemci değişikliği.
- Dokümantasyon sapması: src/Modules/Orders/OrderAggregate/OrderEnums.cs:32 yorumu "NFC PendingConfirmation'dan geçmez" diyor; kod ve tasarım dokümanı (yaş kısıtlı NFC) geçiriyor. Yorum düzeltmesi ayrı iş.
- Submitted durumundaki siparişten adisyon açılması değişmedi (kodda ve testlerde görünür kasıtlı; ayrı karar).
