# V1-RMD-1227 sonuç

- Baseline: d4e723dad (InProgress, yalnız plan dosyası). Sıra notu: baseline commit'i kırmızı testten sonra atıldı; kırmızı test ve düzeltme çalışma ağacında kaldı ve Done commit'inde birlikte işlenir.
- Değişen yollar: `src/Modules/Kitchen/PrintQueue/EscPosTicketFormatter.cs`, `src/Modules/Kitchen/PrintQueue/TcpEscPosPrinterTransport.cs`, `src/Modules/Kitchen/PhysicalPrintRecovery/ReprintTicketBannerFormatter.cs`, `tests/Modules/Kitchen/PrintQueue/PrinterControlCharacterPathTests.cs` (yeni), `evidence/V1-RMD-1227/**`, plan Status.
- Kırmızı (düzeltme öncesi): `red-control-character-path.txt` — 2 testten 2 başarısız. Kayıtlı payload: çıktıda `1B 70` (ESC p) bayt dizisi var. Banner: çıktıda 3 ESC (2 beklenen + ESC p).
- Düzeltme:
  - `EscPosTicketFormatter.StripControlCharacters` (C0/C1 ve 0x7F silinir; `\t`, `\r`, `\n` kalır) ve `SingleLineText` (satır sonu boşluk, sonra süzme). Eski özel `UserText` kaldırıldı, tüm çağrılar `SingleLineText`'e geçti (davranış aynı).
  - `BuildEscPosPayload`: saklanan payload `StripControlCharacters`'tan geçer; komut baytları değişmez.
  - Banner: `ONAYLAYAN` ve `NEDEN` satırları `SingleLineText` ile yazılır.
- Yeşil:
  - `green-printqueue-classes-final.txt`: PrinterControlCharacterPathTests, EscPosUserTextTests, EscPosTableLineTests, PrinterLabFixtureTests, PrintQueueUnitTests, TcpEscPosPrinterTransportTests, CashDrawerKickTests — 90/90, exit 0.
  - `green-physical-recovery.txt`: ALKAROS.Kitchen.PhysicalPrintRecovery.Tests tam proje — 17/17, exit 0.
  - `green-host-kitchen-operations.txt`: ALKAROS.Host.Experience.KitchenOperations.Tests (KitchenOperationsHttpTests, KitchenPrintDispatchHostedServiceTests dahil) — 108/108, exit 0.
- Mutasyonlar (her biri cp yedeği, mutasyon, test, cp geri alma, cmp):
  - M1 `BuildEscPosPayload` süzme çağrısı kaldırıldı: `mutation-M1-stored-payload-unfiltered.txt` — 1 başarısız (kayıtlı payload), `cmp` OK.
  - M2 banner `NEDEN` satırı ham `reason`: `mutation-M2-banner-reason-unwrapped.txt` — 1 başarısız (banner), `cmp` OK.
- Yazıcı yolu taraması: `path-scan.txt`. Ham metin baytlarına giden başka yol yok; `TcpCashDrawerKicker` yalnız sabit çekmece bayt dizisi gönderir.
- Kanıt özeti: `diff.txt`, `diff-status.txt`, `sha256-final.txt`, `plan-audit-validate.txt` (0 hata, 0 uyarı), `consistency-audit.txt` (clean).
- Build: `build-*.txt` dosyalarında exit 0.

## Kalan riskler (bu görevde değişmedi)
- Yeniden basım yetkisi: `kitchen-chef` rolü yeniden basım nedenini yazabilir (rol ve yetki modeli bu görevin dışında). Bayt güvenliği sağlandı; yetki kararı ayrı görev ister.
- Yeni test yalnız `PhysicalPrintDelivery.ApproveReprint` → `ReprintPayload` → transport zincirini kapsar. `KitchenOperationsStore` katmanı mevcut Host testleriyle (108/108) geçti, ancak bu testler banner baytlarını ayrıca doğrulamaz.
- Uzun satır sarma yok (banner genişliği 42 sabit).
