# V1-RMD-1233 - Herkese açık QR uçlarında chunked gövde sınırı ve anonim NFC ekstra adedi üst sınırı

- Task ID: V1-RMD-1233
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

İki sunucu tarafı sınır eksiği kapatılır. (1) F0169 ve F0171 doğrulandı: `DualScreenApplication` içindeki `/api/v1/qr` gövde sınırı (`RelayAbusePolicy.MaxPayloadBytes`, 8 KB) yalnız `Content-Length` başlığına bakar; `Transfer-Encoding: chunked` isteği bu kontrolü atlar ve Kestrel varsayılanına kadar okunabilir. Düzeltme: `Content-Length` bildirilmeyen istekler sınır aşılmadan önce en fazla `MaxPayloadBytes + 1` bayt okunarak kesilir; aşımda mevcut `PAYLOAD_TOO_LARGE` (413, Türkçe mesaj) yanıtı döner. Bu sınır yalnız `/api/v1/qr` yolu için kalır; `/api/v1/nfc/...` yollarında bugün 8 KB sınırı yoktur ve yeni sayı uydurulmaz (bu, raporda ayrıca belirtilecek bir bulgudur). (2) F0192 doğrulandı: anonim NFC siparişinde (`NfcOrderingStore.PlaceOrderAsync`) satır ekstra adedi (`Modifiers[].Quantity`, `decimal?`) için üst sınır yoktur; `TableDraftService` yalnız alt sınır (0.001) koyar. Düzeltme: ekstra adedi, aynı dosyadaki mevcut satır adedi sınırı `MaxQuantityPerItem` (999) ile kontrol edilir; yeni sayı icat edilmez. Hata mevcut `ArgumentException` yoluyla (`ApiErrorCatalog`) Türkçe kodlanarak döner.

## Owned surface

- `evidence/V1-RMD-1233/**`
- `plan/v1/remediation/V1-RMD-1233-public-qr-nfc-body-limit-and-modifier-quantity-bounds.md` (yalnız Status ve Assignee satırları)
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/Host/DualScreen/DualScreenApplication.cs (V12-CWB-001 sahipliğinde; yalnız `/api/v1/qr` için gövde sınırı middleware bloğu)
  - src/Host/Experience/NfcOrdering/NfcOrderingStore.cs (V1-RMD-138 sahipliğinde; yalnız `PlaceOrderAsync` içindeki satır doğrulama döngüsü)
  - tests/Host/MigrationComposition/DualScreen/RelayRequestBodyLimitTests.cs (yeni dosya; F0169/F0171 testleri)
  - tests/Host/MigrationComposition/ALKAROS.Host.Tests.csproj (yalnız yeni test dosyası derlenmek için gerekirse; değişmesi beklenmez)
  - tests/Host/Experience/NfcOrdering/NfcOrderingHttpTests.cs (V1-RMD-138 sahipliğinde; yalnız yeni ekstra adedi test metotları)
  - tests/Host/Experience/NfcOrdering/ALKAROS.Host.Experience.NfcOrdering.Tests.csproj (değişmesi beklenmez)
  - tests/Host/MigrationComposition/packages.lock.json ve tests/Host/Experience/NfcOrdering/packages.lock.json (paket referansı değişmediği için aynı kalır; değişirse kanıtla kapsanır)

## In scope

1. Kırmızı testler (önce yazılır, düzeltme öncesi başarısız olmalıdır):
   - F0169: `Content-Length` olmayan (chunked) ve 8 KB'ı aşan gövdeli `POST /api/v1/qr/...` isteği 413 `PAYLOAD_TOO_LARGE` döner.
   - F0171: aynı istek, 8 KB'ın altında gövdeyle, 200/route yanıtı alır (sınırın gerçekten orantılı çalıştığını gösteren kontrol).
   - F0171 (Content-Length'li büyük istek) mevcut davranışı korur: 413.
   - F0192: anonim NFC siparişinde ekstra adedi 999'un üstünde (ör. 1000) olan satır, 400 (Türkçe hata kodu) döner ve sipariş oluşmaz; 999 kabul edilir.
2. Düzeltme `DualScreenApplication.cs`: `/api/v1/qr` için `ContentLength is null` olan istek gövdesi en fazla `RelayAbusePolicy.MaxPayloadBytes + 1` bayt okunur; aşılırsa 413 döner; aşılmazsa okunan gövde bellek akışı olarak isteğe geri konur.
3. Düzeltme `NfcOrderingStore.cs`: her satırın `Modifiers` ekstra adedi `MaxQuantityPerItem` (999) ile kontrol edilir; aşımda `ArgumentException`.
4. Yeşil: `ALKAROS.Host.Tests` içindeki `RelayRequestBodyLimitTests` ve `AccessHardeningTests` (DualScreen pipeline), `ALKAROS.Host.Experience.NfcOrdering.Tests` tamamı, `ALKAROS.Host.Experience.QrOrdering.Tests` tamamı; exit code 0.
5. Mutasyon (cp yedeği, geri alma, cmp; en az 2):
   - M1: chunked okuma bloğu kaldırılır → F0169 testi kırmızı.
   - M2: NFC ekstra adedi kontrolü kaldırılır → F0192 testi kırmızı.
6. Kanıt: `evidence/V1-RMD-1233/` altında kırmızı, yeşil, mutasyon, diff, allowlist, plan-audit ve consistency-audit çıktıları; SHA256 özeti.

## Out of scope

- `/api/v1/nfc/...` yollarına 8 KB gövde sınırı eklenmesi (bugün yok; ayrı karar gerektirir, rapor edilir).
- Kestrel `MaxRequestBodySize` genel ayarı ve Trendyol/Yemeksepeti webhook sınırları (zaten ayrı sınırlıdır).
- Ekstra adedi için alt sınır (`TableDraftService`, 0.001) ve `MaximumOrderQuantity` (9999) değişiklikleri.
- Yeni sayı, yeni hata kodu veya yeni istemci metni.
- F0140 ve F0337 (PIN kilidi) bulguları; bu görevde değildir.

## Dependencies

- None

## Acceptance evidence

1. Kırmızı: F0169 ve F0192 testleri düzeltme öncesi başarısız (`evidence/V1-RMD-1233/red-*.txt`).
2. Yeşil: NfcOrdering, QrOrdering, DualScreen ve AccessHardening test sınıfları exit code 0 (`evidence/V1-RMD-1233/green-*.txt`).
3. Mutasyon M1 ve M2 kırmızı; cp yedeği ve cmp ile geri alındı (`evidence/V1-RMD-1233/mutation-*.txt`).
4. Allowlist diff, `plan_audit_tool.py validate` ve `consistency_audit.py` temiz; iki bağımsız qa incelemesi (`qa-guvenlik-yetki`, `qa-test-kalitesi`) `evidence/V1-RMD-1233/REVIEWS.md` içinde.
5. Semih senaryosu: dışarıdan gelen büyük parçalı QR isteği sunucuda 413 alır; anonim NFC siparişinde absürt ekstra adedi reddedilir ve mutfağa yazdırılmaz.

## Handoff

- None
