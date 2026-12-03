# V1-RMD-1236 - Origin kapıları ve QR gövde sınırının büyük/küçük harf duyarlı yol karşılaştırması

- Task ID: V1-RMD-1236
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

`DualScreenApplication` içindeki güvenlik kapıları (müşteri ekranı origin'i, NFC/QR origin'i ve QR gövde sınırı) yol önekini `StringComparison.Ordinal` ile karşılaştırır, ASP.NET yönlendirmesi ise büyük/küçük harfe duyarlı değildir. Bu nedenle `/API/V1/...` gibi bir istek kapıyı atlayıp staff endpoint'ine ulaşabilir olabilir. Önce kırmızı HTTP testiyle bu yol kanıtlanır; üretilirse kapı karşılaştırmaları `OrdinalIgnoreCase` yapılır. Üretilemezse kanıt raporlanır ve kod değiştirilmez.

Bulgu (ana oturum tarafından verildi, bu görevde doğrulanacak): NFC/QR (tünel) origin'inden veya müşteri ekranı origin'inden büyük harfli `/API/V1/...` isteği, `isApi`/`isNfcApi`/`isDisplayApi` kontrollerini atlayıp staff route'larına ulaşır; büyük harfli chunked QR gövdesi 8 KB sınırını aşabilir.

## Owned surface

- `evidence/V1-RMD-1236/**`
- `plan/v1/remediation/V1-RMD-1236-origin-gate-and-qr-limit-case-insensitive-path-match.md` (yalnız Status ve Assignee satırları)
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/Host/DualScreen/DualScreenApplication.cs (V12-CWB-001 ve V1-RMD-139/140/1233 sahipliğinde; yalnız yol karşılaştırmaları: loopback readiness probe satırı, müşteri ekranı origin gate bloğu, NFC/QR origin gate bloğu ve `/api/v1/qr` gövde sınırı)
  - `tests/Host/MigrationComposition/DualScreen/RelayRequestBodyLimitTests.cs` (V1-RMD-1233 sahipliğinde; yalnız büyük harfli `/API/V1/QR` chunked test metodu ve path parametresi)
  - `tests/Host/MigrationComposition/DualScreen/PathCaseOriginGateTests.cs` (yeni dosya; yalnız bu görevin büyük/küçük harf origin testleri)

Not: `tests/Host/MigrationComposition/ALKAROS.Host.Tests.csproj` açık `Compile` öğesi içermez; yeni test dosyası glob ile derlenir ve csproj değişmez. `deploy/docker/Caddyfile` bu görevin yüzeyinde değildir; büyük/küçük harf davranışı yalnız incelenir ve raporlanır.

## In scope

1. Kırmızı testler (düzeltme öncesi çalıştırılır, başarısız olmalıdır):
   - `PathCaseOriginGateTests`: NFC/QR origin'inden (`NfcTrustedNetworks`, ağ 127.0.0.0/8) `/API/V1/AUTH/SESSION/CURRENT`, `/Api/v1/auth/session/current`, `/API/V1/TERMINALS/{id}/CATALOG` ve `/HUBS/customer-display` istekleri 404 döner.
   - `PathCaseOriginGateTests`: müşteri ekranı origin'i olmayan (header yok) `/API/V1/CUSTOMER-DISPLAYS/...` isteği 404 döner.
   - `PathCaseOriginGateTests`: müşteri ekranı origin'inden (`X-Alkaros-Origin: display`, https) `/API/V1/AUTH/SESSION/CURRENT` 404 döner.
   - `PathCaseOriginGateTests`: NFC origin'inden `/API/V1/QR/MENU` ve `/API/V1/NFC/...` 404 dışı döner (kapı büyük harfte de doğru çalışır, meşru yol kırılmaz).
   - `RelayRequestBodyLimitTests`: büyük harfli `/API/V1/QR/TEST-ECHO` chunked, 8 KB'ı aşan gövde 413 `PAYLOAD_TOO_LARGE` döner.
2. Düzeltme `DualScreenApplication.cs`: ilgili `StartsWithSegments(..., StringComparison.Ordinal)` ve `Path.Equals(..., Ordinal)` çağrıları `StringComparison.OrdinalIgnoreCase` yapılır. Header değeri karşılaştırmaları (`"display"`, `"nfc"`) bu görevin kapsamı dışındadır.
3. Kapsam taraması: `src/Host` tamamında `Path` üzerindeki tüm karşılaştırmalar listelenir; güvenlik kapısı olmayan `/nfc` statik fallback satırı (public kabuk, sırf route) bilerek değiştirilmez ve kanıtta gerekçelenir.
4. Caddyfile incelemesi: `deploy/docker/Caddyfile` vhost path matcher'ları ve catch-all davranışı bu görev kanıtına yazılır; bu görevde değişiklik yapılmaz.
5. Yeşil: `PathCaseOriginGateTests`, `RelayRequestBodyLimitTests`, `TunnelRouteIsolationTests` (ALKAROS.Host.Experience.Composition.Tests) ve `AccessHardeningTests` exit code 0.
6. Mutasyon (cp yedeği, geri alma, cmp; en az 2):
   - M1: NFC origin gate karşılaştırması `Ordinal`'a geri alınır → NFC büyük harf testleri kırmızı.
   - M2: QR gövde sınırı middleware'i `Ordinal`'a geri alınır → büyük harfli 413 testi kırmızı.
7. Kanıt: `evidence/V1-RMD-1236/` altında kırmızı, yeşil, mutasyon, diff, allowlist, plan-audit ve consistency-audit çıktıları; SHA256 özeti.

## Out of scope

- `/api/v1/nfc/...` yollarına gövde sınırı eklenmesi (1233'te raporlandı, yeni karar gerektirir).
- Caddyfile ve Cloudflare tunnel konfigürasyonu (yalnız incelenir).
- Header değeri (`display`, `nfc`) büyük/küçük harf politikası.
- Yeni endpoint, yeni hata kodu, istemci değişikliği.
- `NfcOriginPorts` ve port tabanlı origin ayrımı (route karşılaştırması değildir).

## Dependencies

- None

## Acceptance evidence

1. Kırmızı: büyük harfli origin ve QR gövde testleri düzeltme öncesi başarısız (`evidence/V1-RMD-1236/red-*.txt`). Kırmızı çıkmazsa görev kapatılmaz; bulgu "üretilemedi" olarak `RESULT.md` içinde kanıtlanır.
2. Yeşil: yukarıdaki test sınıfları exit code 0 (`evidence/V1-RMD-1236/green-*.txt`).
3. Mutasyon M1 ve M2 kırmızı; cp yedeği ve cmp ile geri alındı (`evidence/V1-RMD-1236/mutation-*.txt`).
4. `src/Host` path taraması ve Caddyfile incelemesi `evidence/V1-RMD-1236/path-scan.txt` içinde.
5. Allowlist diff, `plan_audit_tool.py validate` ve `consistency_audit.py` temiz; iki bağımsız read-only qa incelemesi (`qa-guvenlik-yetki` ve `qa-sinir-mimari`) `evidence/V1-RMD-1236/REVIEWS.md` içinde.

## Handoff

- None
