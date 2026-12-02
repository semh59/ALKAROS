# V1-RMD-1227 - Yazıcıya giden tüm metinden kontrol karakterlerinin süzülmesi (kayıtlı payload ve yeniden basım)

- Task ID: V1-RMD-1227
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

V1-RMD-1225 kontrol karakterlerini yalnız `EscPosTicketFormatter` içindeki kullanıcı alanlarından süzer. İki yol hâlâ süzülmemiş metni yazıcıya gönderir: (a) `ReprintTicketBannerFormatter` yeniden basım nedenini ve operatör kimliğini ham yazar; `kitchen-chef` rolü neden alanını yazabilir ve `cash.drawer.kick` yetkisi yoktur, yani `ESC p` ile çekmece açılabilir. (b) `TcpEscPosPrinterTransport.BuildEscPosPayload`, saklanan `job.Payload` değerini süzmeden kodlar; yeniden basım, yeniden deneme ve 1225 öncesi kuyruğa girmiş işler bu yoldan gider. Düzeltme: tek süzme noktası `BuildEscPosPayload` olur ve `\r`, `\n`, `\t` dışındaki C0/C1 kontrol karakterlerini atar; aynı yardımcı `UserText` ile paylaşılır. Banner nedeni ve operatör kimliğini tek satıra indirir; böylece neden içindeki satır sonu banner satırlarını taklit edemez.

Doğrulanmış varsayım: saklanan payload (`FormatToPrintableText` çıktısı) yalnız metin üretir; satır sonları `\r\n` olabilir, sekme olabilir; meşru kontrol baytı (ESC, DLE, GS vb.) yoktur. Komut baytları `BuildEscPosPayload` içinde ayrıca eklenir ve süzmeden etkilenmez.

## Owned surface

- `evidence/V1-RMD-1227/**`
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - tests/Modules/Kitchen/PrintQueue/PrinterControlCharacterPathTests.cs (yeni dosya, bu görevin testleri; V1-KIT-003 dizinindeki yeni dosya)
  - src/Modules/Kitchen/PrintQueue/TcpEscPosPrinterTransport.cs (yalnız `BuildEscPosPayload` içinde süzme çağrısı; V1-RMD-130 sahipliğinde)
  - src/Modules/Kitchen/PrintQueue/EscPosTicketFormatter.cs (yalnız ortak kontrol karakteri yardımcısının public hâli ve `UserText`'in buna bağlanması; V1-RMD-130 ve V1-RMD-1225 sahipliğinde)
  - src/Modules/Kitchen/PhysicalPrintRecovery/ReprintTicketBannerFormatter.cs (yalnız neden ve operatör satırlarının tek satır yapılması; V1-RMD-130 ve V1-RMD-002 sahipliğinde)
  - plan/v1/remediation/V1-RMD-1227-escpos-stored-payload-and-reprint-control-characters.md (yalnız Status ve Assignee satırları)

## In scope

1. Yazıcı yollarının taraması: `IPrinterTransport.SendAsync` çağıranlar (`KitchenOperationsStore`, `KitchenPrintDispatchHostedService`, `PhysicalPrintRecoveryService`) ve `TcpEscPosPrinterTransport` tek gerçek uygulamadır. `TcpCashDrawerKicker` yalnız sabit `EscPosCashDrawer.PulseBytes` gönderir. Taramada kullanıcı metni ham baytlara dönen başka yol bulunursa aynı görevde kapatılır ve `evidence/V1-RMD-1227/path-scan.txt` içine yazılır.
2. Kırmızı (düzeltme öncesi): `PrinterControlCharacterPathTests` iki senaryo içerir. (i) Saklanan payload `ESC p` ve `GS V` içeren bir satır taşır; `TcpEscPosPrinterTransport.SendAsync` yerel TCP dinleyicisine gönderir; alınan baytlarda `1B 70` ve `1D 56` ilgili metin konumunda bulunursa test kırmızıdır. (ii) `PhysicalPrintDelivery.ApproveReprint` çağrısında neden `"x\r\nONAYLAYAN: sahte"` ve `\u001B` içerir; oluşan banner'ın `PayloadSnapshot` değeri aynı transport üzerinden gönderilir; alınan baytlarda ESC yoktur ve `ONAYLAYAN:` satırı yalnız bir kez geçer.
3. Düzeltme: `EscPosTicketFormatter` içinde tek yardımcı: `StripControlCharacters(string)` (`\t`, `\r`, `\n` korunur) ve `SingleLineText(string?)` (`ReplaceLineEndings(" ")` sonra `StripControlCharacters`). `UserText` bunu kullanır (davranış değişmez). `BuildEscPosPayload` `StripControlCharacters(payload)` değerini `EscPosEncoding.Encode`'a verir. Banner neden ve operatör kimliğini `SingleLineText` ile yazar.
4. Türkçe karakterler, ₺ (V1-RMD-1224 ve 1226 kapsamı) ve komut baytları değişmez.
5. Yeşil: `PrinterControlCharacterPathTests`, `EscPosUserTextTests`, `EscPosTableLineTests`, `PrinterLabFixtureTests`, `PrintQueueUnitTests`, `TcpEscPosPrinterTransportTests`, `CashDrawerKickTests`, `PhysicalPrintRecoveryUnitTests`, `KitchenPrintDispatchHostedServiceTests` ve `KitchenOperationsHttpTests` (yeniden basım endpoint testleri) exit code 0.
6. Mutasyon (cp yedeği, geri alma, cmp; en az 2): M1 `BuildEscPosPayload` içindeki süzme çağrısı kaldırılır → kayıtlı payload testi kırmızı. M2 banner neden satırı `SingleLineText` yerine ham `reason` kullanır → banner testi kırmızı.
7. Kanıt: `evidence/V1-RMD-1227/` altında kırmızı, yeşil, mutasyon, path-scan, diff, plan-audit ve consistency-audit çıktıları; SHA256 özeti.

## Out of scope

- `EscPosEncoding.cs` ve `Encode` davranışı (V1-RMD-1224 bayt katmanı).
- Sütun hizalaması ve ₺ genişliği (V1-RMD-1226).
- Belge metni (V1-RMD-1228).
- Müşteri adı ve müşteri notu; bu formatter bu alanları yazdırmaz.
- Yeniden basım kararının rol ve yetki modeli (`kitchen-chef` rolünün neden girebildiği). Bu görev yalnız baytların güvenliğini değiştirir; yetki değişikliği ayrı bir görev gerektirir ve kalan risk olarak raporlanır.
- Uzun metinlerin satır kesimi ve banner genişliği.
- `KitchenOperationsStore` ve endpoint davranışı; değişiklik gerekirse durulur ve yeni görev istenir.

## Dependencies

- V1-RMD-1225
- V1-RMD-130
- V1-RMD-1224

## Acceptance evidence

1. Kırmızı: `PrinterControlCharacterPathTests` düzeltme öncesi en az iki testte başarısız (`evidence/V1-RMD-1227/red-*.txt`).
2. Yeşil: Kapsamdaki sınıfların tamamı exit code 0 (`evidence/V1-RMD-1227/green-*.txt`).
3. Mutasyon M1 ve M2 kırmızı, cp yedeği ve cmp ile geri alındı (`evidence/V1-RMD-1227/mutation-*.txt`).
4. Yazıcı yolu taraması (`evidence/V1-RMD-1227/path-scan.txt`), allowlist diff, `plan_audit_tool.py validate` ve `consistency_audit.py` temiz; iki bağımsız qa incelemesi (`qa-guvenlik-yetki`, `qa-test-kalitesi`) `evidence/V1-RMD-1227/REVIEWS.md`.

## Handoff

- None
