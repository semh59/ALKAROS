# V1-RMD-1225 sonuç

- Baseline: 61824c6bd (InProgress). Değişen yollar: `src/Modules/Kitchen/PrintQueue/EscPosTicketFormatter.cs`, `tests/Modules/Kitchen/PrintQueue/EscPosUserTextTests.cs` (yeni), `plan/v1/remediation/V1-RMD-1225-escpos-user-text-control-characters.md` (yalnız Status), `evidence/V1-RMD-1225/**`.
- Kırmızı (düzeltme öncesi): `red-escpos-user-text.txt` — 9 testten 8 başarısız, Türkçe/₺ testi geçti. Nedeni: gövdede ESC ve ham satır sonu. İlk derleme hatası (test predicate'inde `is` deseni) test kodunda düzeltildi, sonra kırmızı alındı.
- Düzeltme: tek yardımcı `UserText` (ürün, seçenek, not, masa, istasyon, sipariş no ve FIS NO'daki fiş numarası). Satır sonları boşluk, C0/C1 kontroller silinir, sekme korunur.
  - Kapsam notu: fiş numarası (`KT-{sipariş}-{istasyon}`) plan listesinde yoktu; istasyon zaten bu yoldan fişe giriyordu, reviewer bulgusu üzerine sarıldı.
- Yeşil: `green-printqueue-classes.txt` — 85/85 (EscPosUserTextTests, PrinterLabFixtureTests, PrintQueueUnitTests, TcpEscPosPrinterTransportTests, CashDrawerKickTests), exit 0.
- Mutasyonlar (son test setinde, her biri cmp ile geri alındı):
  - M1 not alanında UserText kaldırıldı: 3 başarısız (`mutation-M1-notes-unwrapped.txt`).
  - M2 satır sonu boşluğa çevirme kaldırıldı, \r \n korundu: 1 başarısız (`mutation-M2-linebreaks-kept.txt`).
  - M3 FIS NO'daki UserText kaldırıldı: 2 başarısız, Station ve Table (`mutation-M3-ticketnumber-unwrapped.txt`).
- Formatter SHA256 (son): 72b299165296c211f8ffcfddfb8572cde15afbf9dc35b5578a4c23d183b21891; test: 53f53fcb263a91540966eb3e03c33b9b6bc61615e16260b32eb0ea200f74d24d (`sha256-final.txt`).
- Diff: `diff-formatter.txt`. Plan audit validate: 0 hata, 0 uyarı. Consistency audit: clean.
- Bağımsız incelemeler (`REVIEWS.md`): qa-test-kalitesi PASS (tur 3); qa-guvenlik-yetki PASS (tur 2). İlk turlar FAIL idi, bulgular düzeltildi.
- Printer-check (`tools/printer-lab/printer-check.mjs`): yalnız sabit test fişi ve CLI bayrakları; kullanıcı girdisi yok. Dosya değiştirilmedi.

## Kalan riskler (bu görevde değişmedi)
- Kayıtlı eski iş payload'ları: `TcpEscPosPrinterTransport.cs:147` ve yeniden basım yolu (`KitchenOperationsStore.cs:591`) saklanan `job.Payload`'ı süzmeden gönderir. Düzeltme öncesi kuyruğa girmiş işler kontrol baytı taşıyabilir.
- Yeniden basım banner'ı (yalnız rapor, kapsam dışı): `ReprintTicketBannerFormatter.cs:31` yeniden basım nedenini süzmeden ESC/POS'a yazar. Yol: `KitchenOperationsEndpoints.cs:393-405` → `KitchenOperationsStore.cs:572` → `PhysicalPrintDelivery.cs:173` → `TcpEscPosPrinterTransport.cs:147`. Nedeni `kitchen-chef` rolü girebilir (`111-kitchen-chef-role.up.sql:22`). Yeni bir görev gerekir.
- Müşteri adı/notu bu formatter'da yazdırılmaz (kapsam dışı).
