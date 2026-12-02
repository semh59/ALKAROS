# V1-RMD-1231 - Alış faturasındaki belge seviyesi genel indirimin satır maliyetine dağıtılması

- Task ID: V1-RMD-1231
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

UBL alış faturasındaki belge seviyesi genel indirim (`cac:AllowanceCharge` doğrudan `Invoice` altında, `ChargeIndicator = false`) stok maliyetine yansımamaktadır; bulgu F0072. `UblPurchaseInvoiceParser` satır maliyetini yalnız `LineExtensionAmount` değerinden hesaplar, ve `PurchaseInvoiceService` stok girişini `LineNet / quantity` ile yazar (`PurchaseInvoiceService.cs:140`). Düzeltme: belge indirimi satırlara net tutara oranla dağıtılır; satır payı = indirim × satır net / toplam satır net, 2 ondalığa yuvarlanır, son satır kalanı alır (toplam indirime tam eşit kalır). Dağıtım ayrıştırıcıda yapılır, böylece saklanan `LineNet` ve `UnitPrice` indirim sonrası değerleri taşır ve stok servisi değişmeden doğru maliyeti kullanır; migration gerekmez. İş kuralı kaydı yoktur (`evidence/V1-RMD-739/tasks/B018.md`: "VARSAYIM ... dogrulanamadi"); oransal dağıtım varsayım olarak alınır ve sonuç raporunda belirtilir.

## Owned surface

- `evidence/V1-RMD-1231/**`
- `plan/v1/remediation/V1-RMD-1231-purchase-invoice-header-discount-allocation.md` (yalnız Status ve Assignee satırları)
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/Modules/Purchasing/PurchaseInvoices/UblPurchaseInvoiceParser.cs (V1-RMD-489 dizininde; yalnız `Parse` ve belge indirimi yardımcıları)
  - tests/Modules/Purchasing/PurchaseInvoices/UblPurchaseInvoiceParserTests.cs (V1-RMD-489 dizininde; yalnız yeni test metotları)

## In scope

1. Kırmızı (düzeltme öncesi) testler:
   - (i) İki satır (net 100 ve 300) ve belge indirimi 40: satır netleri 90 ve 270 olmalı, toplam 360; birim fiyatlar `LineNet / quantity` ile tutarlı olmalı.
   - (ii) Belge indirimi satır toplamından büyükse `InvalidPurchaseInvoiceException`.
   - (iii) Belge masrafı (`ChargeIndicator = true`) satır netlerini değiştirmez (bu kapsam sınırının kilididir).
   - (iv) Üç satırlı, yuvarlamanın tam bölünmediği bir örnek (ör. indirim 10, satırlar 1, 1, 1): satır paylarının toplamı tam 10 olmalı.
   Düzeltme öncesi (i) ve (iv) başarısız olmalıdır.
2. Düzeltme: `Parse` içinde satır ayrıştırması bittikten sonra `AllocateDocumentDiscount(lines, discount)` çağrılır; `discount`, `Invoice` altındaki `AllowanceCharge` öğelerinden `ChargeIndicator = false` olanların `Amount` toplamıdır. Toplam net sıfırsa ve indirim sıfırdan büyükse ya da indirim toplamdan büyükse ya da bir satır negatife düşerse `InvalidPurchaseInvoiceException` atılır. Dağıtılan satırda `LineNet` ve `UnitPrice` (`Math.Round(net / quantity, 6, AwayFromZero)`) güncellenir; `ParsedInvoiceLine` `with` ifadesiyle kopyalanır.
3. Yeşil: `ALKAROS.Purchasing.PurchaseInvoices.Tests` projesinin tamamı exit code 0 (mevcut ayrıştırıcı testleri dahil).
4. Mutasyon (cp yedeği, geri alma, cmp; en az 2):
   - M1: `AllocateDocumentDiscount` çağrısı kaldırılır → (i) kırmızı.
   - M2: son satır kalanı yerine her satıra yuvarlanmış pay yazılır → (iv) kırmızı.
5. Kanıt: `evidence/V1-RMD-1231/` altında kırmızı, yeşil, mutasyon, diff, allowlist, plan-audit ve consistency-audit çıktıları; SHA256 özeti.

## Out of scope

- Belge seviyesi masraf/ücret (`ChargeIndicator = true`, kargo gibi); bu görevde yalnız indirim dağıtılır. Masraf kaynaklı maliyet eksikliği kalan risk olarak raporlanır.
- Satır seviyesi indirim (satır içindeki `AllowanceCharge`); zaten `LineExtensionAmount` içinde.
- `LegalMonetaryTotal` ve `TaxInclusiveAmount` doğrulaması; KDV hesabı.
- `PurchaseInvoiceService`, `PostgresPurchaseInvoiceRepository` ve veritabanı şeması. Saklanan `LineNet` artık indirim sonrası değerdir; ham `LineExtensionAmount` saklanmaz (bu bilinçli bir sonuçtur ve raporlanır).
- Oransal dağıtım kuralının iş onayı; kural varsayım olarak uygulanır, onay sonradan değişirse ayrı görev gerekir.

## Dependencies

- None

## Acceptance evidence

1. Kırmızı: (i) ve (iv) düzeltme öncesi başarısız (`evidence/V1-RMD-1231/red-*.txt`).
2. Yeşil: `ALKAROS.Purchasing.PurchaseInvoices.Tests` exit code 0 (`evidence/V1-RMD-1231/green-*.txt`).
3. Mutasyon M1 ve M2 kırmızı, cp yedeği ve cmp ile geri alındı (`evidence/V1-RMD-1231/mutation-*.txt`).
4. Allowlist diff, `plan_audit_tool.py validate` ve `consistency_audit.py` temiz; iki bağımsız qa incelemesi (`qa-backend`, `qa-test-kalitesi`) `evidence/V1-RMD-1231/REVIEWS.md` içinde.
5. Semih senaryosu: genel indirimli bir UBL alış faturası içe aktarılır; stok girişi indirimli net birim maliyetle oluşur ve fatura detayında satır netleri indirim sonrası görünür.

## Handoff

- None
