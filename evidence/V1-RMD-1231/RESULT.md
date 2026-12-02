# V1-RMD-1231 sonuç

- Baseline: bd3f61a73 (InProgress). Plan commit: 0ce9b7277.
- Kanıt (kod): PurchaseInvoiceService.cs:140 stok girişi maliyetini Math.Round(LineNet / quantity) ile hesaplar; ayrıştırıcı LineNet değerini yalnız LineExtensionAmount'tan alıyordu. Belge seviyesi AllowanceCharge (ChargeIndicator false) hiç okunmuyordu. Doğrulandı: indirim stok maliyetine yansımıyordu.
- İş kuralı: kayıt yok; V1-RMD-739 B018 "VARSAYIM ... doğrulanamadı". Oransal dağıtım varsayım olarak uygulandı; çelişen kayıtlı kural bulunmadı (inceleme: qa-backend).
- Değişen yollar: src/Modules/Purchasing/PurchaseInvoices/UblPurchaseInvoiceParser.cs (DocumentDiscount, AllocateDocumentDiscount, Parse çağrısı), tests/Modules/Purchasing/PurchaseInvoices/UblPurchaseInvoiceParserTests.cs (yeni testler, helper), evidence/V1-RMD-1231/**, plan Status.
- Dağıtım kuralı (son sürüm): satır payı = R2(indirim × kümülatif net / toplam net) farkı; R2 = 2 ondalık, AwayFromZero. Paylar negatif olmaz ve toplam tam indirime eşittir. İlk sürümde son satır kalanı yöntemi, sıfır tutarlı son satırda ve yuvarlama taşmasında negatif/artan net üretiyordu (inceleme bulgusu, düzeltildi).
- Belge indirimi kuralları: ChargeIndicator "false"/"0" indirimdir, "true"/"1" masraftır (okunmaz), başka değer reddedilir; tutar negatif veya ikiden fazla ondalıklı olamaz; indirim satır toplamını aşamaz.
- Kırmızı (düzeltme öncesi, ilk test seti): red-ubl-parser.txt - 25 testten 3 başarısız (dağıtım, yuvarlama toplamı, aşan indirim); masraf testi beklenen şekilde yeşil.
- Yeşil (son kod): build-final.txt exit 0; Purchasing.PurchaseInvoices.Tests 66/66 (green-purchase-invoices-final.txt). Host: bu parser'ı çağıran Host test sınıfı yok (tests/Host içinde arama boş).
- Mutasyonlar (cp yedeği, mutasyon, test, cp geri alma, cmp; mutation-cmp-log.txt):
  - M1 dağıtım devre dışı (0m): 12 başarısız. Öldürüldü. (mutation-M1-v2-allocation-removed.txt)
  - M2 kümülatif yerine satır başı yuvarlama: 3 başarısız (sıfır tutarlı son satır, kuruş bölümü, yuvarlama toplamı). Öldürüldü. (mutation-M2-v2-per-line-rounding.txt)
  - İlk sürüm mutasyonları (son satır kalanı kaldırıldı, M2-eski): 1 başarısız (mutation-M2-last-line-share-unremaindered.txt); M1-eski: 3 başarısız (mutation-M1-allocation-removed.txt).
- Kanıt özeti: diff.txt (2 dosya, 223 ekleme, 1 silme), plan-audit-validate.txt (0 hata, 0 uyarı), consistency-audit.txt (clean).

## Kalan riskler (bu görevde değişmedi)
- Belge seviyesi masraf (ChargeIndicator true, kargo gibi) stok maliyetine eklenmiyor; kapsam dışı.
- Saklanan LineNet artık indirim sonrası; ham LineExtensionAmount saklanmıyor. Düzeltme öncesi içe alınmış taslaklar eski (indirimsiz) maliyetle kalır; onaylanırsa indirimsiz stok girişi olur.
- Satır seviyesi indirim ile belge indirimi arasında çift sayım doğrulaması yok (LegalMonetaryTotal okunmuyor). Gerçek bir UBL örneğiyle teyit gerekir.
- ChargeIndicator için yalnız xsd:boolean sözlüğü uygulanır; "0"/"1" dışında değer reddedilir.
- Reddedilen fatura QNB içe aktarımında "atlandı" olarak işaretlenir (PurchaseInvoiceInboxService.cs:90-92); bu davranış değişmedi.

## Plan sapması (kayıt)
- Plan gövdesi (Goal, In scope 2, M2 tarifi, In scope 1-iv örneği "indirim 10, satırlar 1, 1, 1") "son satır kalanı" yöntemini ve bu örneği anlatır. Başlatıldıktan sonra gövde değiştirilemediği için sapma burada kayıtlıdır: uygulanan yöntem kümülatif yuvarlamadır; test örneği 10, 10, 10 satırlarında indirim 1,00 kullanır (planın 1, 1, 1 / indirim 10 örneği kendi reddetme kuralıyla çelişiyordu).
- Oransal dağıtım ilkesi ve kapsam değişmedi.
