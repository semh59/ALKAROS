# V1-RMD-1221 - Yazıcı adresi kayıt kuralının çalışma zamanı kuralıyla tutarlı hale getirilmesi

- Task ID: V1-RMD-1221
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

V1-RMD-1217 kayıt anı doğrulayıcısı (`CashDrawerSettings.IsValidPrinterHost`) loopback IP ve `localhost` adresini reddediyor. Aynı doğrulayıcı kasa çekmecesi adresini okurken de kullanıldığı için (`GetActiveTargetAsync` → `ResolveTarget` → `TryParseAddress`) bu adresler okuma anında da geçersiz sayılıyor ve çekmece darbesi gönderilmiyor. Bu, master'da bir gerilemedir: `CashDrawerHttpTests` 22 testi bu yüzden kırmızı (kök neden doğrulandı: test satırı 67 `Assert.Single` boş koleksiyon). Düzeltme: kayıt anı kuralı çalışma zamanı kuralıyla aynı olur: `localhost` ve IPv4 loopback literal (127.0.0.0/8) kabul; RFC 1918 literal kabul; halka açık literal ve link-local (169.254/16) RET; ad sözdizimi kuralı değişmez. IPv6 kayıt formatında (`adres:port`) desteklenmediği için reddedilmeye devam eder.

## Owned surface

- `evidence/V1-RMD-1221/**`
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/Modules/Settings/CashDrawer/CashDrawerSettings.cs (yalnız `IsValidPrinterHost`, `IsPrivateIPv4` ve ilgili belge yorumu; V1-RMD-1217 ve V1-RMD-1132 sahipliğinde)
  - tests/Modules/Settings/TypedSettings/CashDrawerSettingsTests.cs (yalnız adres Theory verileri; V1-SET-001 sahipliğinde)
  - tests/Host/Experience/KitchenOperations/KitchenOperationsHttpTests.cs (yalnız yazıcı adresi reddi Theory verileri; V1-RMD-082 sahipliğinde)
  - src/Clients/PosTerminal/src/features/kitchen-operations/models.ts (yalnız `printerInputError` ve `printerErrorText` içindeki `VALIDATION_FAILED` metni; V1-RMD-1217 sahipliğinde)
  - src/Clients/PosTerminal/src/features/kitchen-operations/printerInputError.test.ts (yalnız yazıcı adresi testleri; V1-RMD-1217 sahipliğinde)
  - src/Clients/PosTerminal/src/features/kitchen-operations/printerErrorText.test.ts (yalnız `VALIDATION_FAILED` metin beklentisi; V1-RMD-1217 sahipliğinde)
  - src/Clients/PosTerminal/src/features/kitchen-operations/KitchenOperationsWorkspace.tsx (yalnız yazıcı formundaki adres ipucu paragrafı; V1-RMD-1217 sahipliğinde)

## In scope

1. `IsValidPrinterHost`: `localhost` (büyük/küçük harf duyarsız) kabul edilir; yalnız rakam ve nokta içeren değerde IPv4 literal ise RFC 1918 VEYA loopback (`IPAddress.IsLoopback`) olmalı; diğer literal (halka açık, link-local, `0.0.0.0`) reddedilir. Ad sözdizimi kuralı aynı kalır.
2. `CashDrawerSettingsTests`: `127.0.0.1:9100`, `localhost:9100`, `LOCALHOST:9100` kabul Theory'sine taşınır; `8.8.8.8`, `169.254.169.254` ret kalır.
3. `KitchenOperationsHttpTests` ret Theory'sinden `localhost` ve `127.0.0.1` satırları kaldırılır; `::1` ret kalır (IPv6 kayıt formatında yok).
4. Client `printerInputError`: aynı kural (127 kabul, `localhost` kabul, `::1` yok); ret mesajı ve ipucu metni yeni kuralı anlatır; `printerErrorText` VALIDATION_FAILED metni ile hizalanır.
5. Testler: her kabul ve ret koşulu için bir test; `CashDrawerHttpTests` (35 test), `KitchenOperationsHttpTests` (yazıcı adresi Theory'leri), `CashDrawerSettingsTests`, client `printerInputError` ve `printerErrorText` ayrı ayrı koşulur ve exit code kanıtlanır.
6. Mutasyon (`cp` yedeği + `cmp` ile geri alma, en az 2 mutant): M1 `IPAddress.IsLoopback` kontrolü kaldırılır → loopback kabul testleri kırmızı; M2 halka açık kontrolü gevşetilir (`IsPrivateIPv4` yerine yalnız ilk oktet 10) → 172/192.168 kabul ve 8.8.8.8 ret testleri kırmızı.
7. Derleme: `dotnet build` exit code 0; `src/Clients/PosTerminal/**` değiştiği için `node tools/client-build-gate/clientBuildGate.js --base <başlangıç commit'i>` exit code 0.

## Out of scope

- IPv6 kayıt formatı (`adres:port` biçimi) ve IPv6 desteği.
- Çalışma zamanı guard'ı (`PrinterEndpointGuard`, V1-RMD-1219) ve ad çözümlemesi davranışı; kayıt anında DNS çözümlenmez.
- Doküman metinleri (V1-RMD-1222).
- Yönetim ayarları ekranındaki sözdizimi ipucu (`management-settings-history/models.ts`); bu ekran ret kuralı taşımaz.

## Dependencies

- V1-RMD-1217
- V1-RMD-1219
- V1-RMD-1132
- V1-RMD-082

## Acceptance evidence

1. Kırmızı: yeni kabul test verileri (loopback, localhost) uygulama öncesi `CashDrawerSettingsTests` ve client testlerinde exit code 0 değil (`evidence/V1-RMD-1221/red-*.txt`).
2. Yeşil: `CashDrawerHttpTests` 35 testin tamamı (exit code 0); `KitchenOperationsHttpTests` yazıcı adresi Theory'leri; `CashDrawerSettingsTests`; client `printerInputError.test.ts` ve `printerErrorText.test.ts` exit code 0.
3. Derleme ve client build gate exit code 0.
4. Mutasyon M1 ve M2 kırmızı, `cmp` ile geri alındı.
5. Allowlist diff, plan-audit ve consistency-audit temiz; iki bağımsız qa incelemesi `evidence/V1-RMD-1221/REVIEWS.md`.

## Handoff

- V1-RMD-1222
