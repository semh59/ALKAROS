# V1-RMD-1217 - Yazıcı adresi doğrulamasının tek kural olması (mutfak ve kasa formları)

- Task ID: V1-RMD-1217
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

Mutfak yazıcı formu (`ipAddress` + `port`) `host.docker.internal` adresini reddediyor; kasa yazıcı adresi alanı (`adres:port`) kabul ediyor. İki form aynı kuralı kullanır: ana bilgisayar adı veya IPv4; IPv4 değeri ise özel ağ aralığında olmalı (10.x, 172.16-31.x, 192.168.x); port 1-65535; hata mesajları Türkçe. Kural tek C# yerinde (`CashDrawerSettings.IsValidPrinterHost`) toplanır; mutfak servisi ve ayar doğrulayıcısı bunu kullanır; istemci aynası `printerInputError` aynı kuralı taklit eder.

Güvenlik notu: özel ağ kontrolü IP değişmezleri için korunur (loopback, halka açık IP, link-local reddedilir). Ana bilgisayar adları aralık kontrolüne tabi değildir; bu kalan risktir ve RESULT.md'de yazılır. `localhost` ad olarak açıkça reddedilir.

## Owned surface

- `evidence/V1-RMD-1217/**`
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/Modules/Settings/CashDrawer/CashDrawerSettings.cs (yalnız `IsValidPrinterHost` ve `TryParseAddress`; V1-RMD-1132 sahipliğinde)
  - src/Modules/Settings/TypedSettings/SettingValidator.cs (yalnız yazıcı adresi doğrulayıcısı metni; V1-SET-001 sahipliğinde)
  - tests/Modules/Settings/TypedSettings/CashDrawerSettingsTests.cs (yalnız adres Theory verileri; V1-SET-001 sahipliğinde)
  - src/Host/Experience/KitchenOperations/KitchenOperationsStore.cs (yalnız `RequirePrivateAddress`; bağımlılık V1-RMD-1214)
  - src/Clients/PosTerminal/src/features/kitchen-operations/models.ts (yalnız `printerInputError` ve `printerErrorText` içindeki `VALIDATION_FAILED` metni; bağımlılık V1-RMD-1215)
  - src/Clients/PosTerminal/src/features/kitchen-operations/printerInputError.test.ts (yalnız yazıcı adresi testleri)
  - src/Clients/PosTerminal/src/features/kitchen-operations/KitchenOperationsWorkspace.tsx (yalnız "Ağ adresi (IP)" etiketi ve ipucu; bağımlılık V1-RMD-1215)
  - tests/Host/Experience/KitchenOperations/KitchenOperationsHttpTests.cs (yalnız yazıcı adresi Theory verileri; V1-RMD-082 sahipliğinde)
  - tests/Host/Experience/Settings/SettingsManagementHttpTests.cs (yalnız `ThePrinterAddressAcceptsHostAndPortOnly` verileri)

## In scope

1. `CashDrawerSettings.IsValidPrinterHost(string host)`: 1-253 karakter; ad etiketleri ASCII harf/rakam/`-`; etiket `-` ile başlayamaz veya bitemez; boş etiket yok; yalnız rakam ve nokta içeriyorsa geçerli ve özel aralıkta bir IPv4 olmalı; `localhost` reddedilir. `TryParseAddress` bu fonksiyonu kullanır (254 karakter sınırı ve `host.` reddi korunur).
2. `KitchenOperationsStore.RequirePrivateAddress` → `CashDrawerSettings.IsValidPrinterHost`. HTTP hata yanıtı mevcut `ApiErrorCatalog` üzerinden Türkçe kalır.
3. `printerInputError` (TS): aynı kural. Metin: "Yazıcı adresi IP (192.168.1.50) veya ana bilgisayar adı (host.docker.internal) olmalı; IP ise özel ağda olmalı." Port kuralı değişmez.
4. `VALIDATION_FAILED` metni aynı kuralı anlatır.
5. `CashDrawerSettingsTests`: `host.docker.internal:9100` kabul; `localhost:9100` red; `8.8.8.8:9100` red; `192.168.1.50:9100` kabul; `1.2.3.4.5:9100` red; `193.168.1.1:9100` red.
6. `KitchenOperationsHttpTests` Theory: `host.docker.internal` kabul; halka açık IP ve loopback red kalır.
7. `SettingsManagementHttpTests`: `8.8.8.8:9100` ayar kaydında reddedilir (kasa adresi de özel ağ kuralına bağlanır).
8. Mutasyon (cp + cmp, en az 2 mutant): M1 `IsValidPrinterHost` içinde özel aralık kontrolü atlanır → halka açık IP testleri kırmızı; M2 hostname etiket kontrolü atlanır → `kasa yazici:9100` ve `..:9100` testleri kırmızı.

## Out of scope

- Kasa çekmecesi davranışı, yazıcı protokolü, DNS çözümlemesi (kayıt anında çözümleme yapılmaz).
- Yeni veritabanı kolonu veya migration (`ip_address VARCHAR(64)` ad kabul eder).

## Dependencies

- V1-RMD-1214
- V1-RMD-1215

## Acceptance evidence

1. Kırmızı: yeni test verileri uygulama öncesi exit code 0 değil (`evidence/V1-RMD-1217/red-*.txt`).
2. Yeşil: `dotnet test --no-build --filter` ile `CashDrawerSettingsTests`, `KitchenOperationsHttpTests` (yazıcı Theory'leri), `SettingsManagementHttpTests` (adres Theory'leri) exit code 0; vitest `printerInputError.test.ts` exit code 0.
3. Derleme: `dotnet build` exit code 0; `src/Clients/PosTerminal/**` değiştiği için `node tools/client-build-gate/clientBuildGate.js --base <başlangıç commit'i>` exit code 0.
4. Mutasyon M1 ve M2 kırmızı, `cmp` ile geri alındı.
5. Manuel senaryo: mutfak formunda `host.docker.internal` ve port 9100 kaydedilir; kasa adres alanında aynı adres kabul edilir; `8.8.8.8:9100` iki formda da reddedilir.
6. Allowlist diff, plan-audit ve consistency-audit temiz; iki bağımsız qa incelemesi `evidence/V1-RMD-1217/REVIEWS.md`.

## Handoff

- None
