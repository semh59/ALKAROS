# V1-RMD-1269 sonuç

Kapsam: F0140, kiosk kilidi yalnız istemcide duruyordu. Kilit sunucu oturumuna alındı.

## Yapılan
- Migration 238 (`identity.device_sessions.locked_at`, eklemeli, down dahil). order.json ve PhaseBMax 238.
- `POST /api/v1/auth/lock` (PIN yoksa 409 PIN_NOT_SET), `GET /api/v1/auth/lock-status`.
- Tek middleware (`UseSessionLock`): kilitli oturumla gelen /api ve /hubs çağrısına 423 SESSION_LOCKED. İzinli: unlock, lock-status, logout, login.
- Unlock: doğru PIN kilidi kaldırır; aynı kullanıcı, rotasyonlu yeni çerez (V1-RMD-277). Kilitli yönetici oturumu iptal edilir.
- Login: farklı kullanıcı girişi, aynı tarayıcıdaki kilitli oturumu iptal eder.
- Yanlış PIN kilidi kaldırmaz; V1-RMD-151 beş yanlış PIN oturumu iptal eder.
- İstemci: sunucu kilidi; 423 olayı kilit ekranını açar; kilit ekranında "Şifreyle giriş yap"; sayfa yenilenince kilit sunucudan okunur; hub kilitte durur, açılınca yeniden bağlanır. Önbellek sürümü v22 -> v23.
- PosTerminal: 423 SESSION_LOCKED için Türkçe metin, ham kod gösterilmez.
- Mutasyonlar ve ApiConventions idempotency allowlist (POST /auth/lock, görev V1-RMD-1269).

## Kırmızı ve yeşil
- Kırmızı (uygulama öncesi): identity derleme hatası CS1061; Host 7 başarısız / 1 geçen (evidence/V1-RMD-1269/red/).
- Yeşil:
  - ALKAROS.Identity.DeviceSessions.Tests: 24/24
  - ALKAROS.Host.Tests, DualScreenLockTests + ManifestTests: 25/25
  - ALKAROS.Host.Tests, DualScreen namespace: 1 başarısız (DualScreenHalfPortionTests, MigrationFailed); tek başına 11/11 geçiyor. Paralel koleksiyonların paylaşılan veritabanı çakışması olarak değerlendirildi; açık risk.
  - ApiConventions: 17/17 (idempotency allowlist girdisi eklendikten sonra)
  - 14 Host experience projesi: WebPush 95, WaiterNotifications 14, TokenTerminalSettings 10, QnbCredentialSettings 17, RelaySettings 19, PendingOrderNotifications 12, HelpRequests 25, Catalog 27, OnlineOrdering 203, Orders.Comp 38, Orders.Void 5, Orders.VoidSent 41, Orders.Confirmation 40, Orders.TableDraft 151; hepsi 0 başarısız
  - vitest kiosk-lock-server.test.js: 3/3
  - PosTerminal: tsc exit 0; api.test.ts 25/25
  - client-build-gate --base 407d5f66b: exit 0
  - plan-audit validate: 0 hata, 0 uyarı; consistency-audit: clean

## Mutasyonlar (her biri cp ile geri alındı, cmp ile doğrulandı)
- M1: LockExemptPaths'e /api/v1/auth/session eklendi. DualScreenLockTests 4/8 başarısız (evidence/V1-RMD-1269/mutation/m1-test.log).
- M2: UseSessionLock çağrısı kaldırıldı. DualScreenLockTests 5/8 başarısız (evidence/V1-RMD-1269/mutation/m2-test.log).

## Migration 238
- Boş veritabanı: HostComposition ile tam manifest, DualScreenLockTests.InitializeAsync Success (exit 0).
- Ham psql ile 001-169 uygulandı; 170-privacy-retention-execution.up.sql "retention policy 1 must define a window for every data class" hatasıyla durdu. 170 bu görevde değişmedi; ham psql sırası Host çalıştırıcısından farklı. Açık risk olarak kayıtlı.
- 238 up, down, up (evidence/V1-RMD-1269/migration/238-up-down-up.log): 0, 0, 0; kolon 0 -> 1 -> 0 -> 1.

## Açık riskler
- Açık hub bağlantıları: istemci kilitte durdurur ama eski sekmeler sunucu tarafında bağlı kalabilir.
- Yönetici ve süpervizör oturumlarının kendi PIN'i yok; kilit açma yalnız kasiyer PIN'i ile.
- PosTerminal ile WaiterPwa aynı origin'de kasiyer çerezini paylaşır.
- Telemetri uçları kilitte 423 alır.
- V1-RMD-277 rotasyonu yeni satır oluşturur; kullanıcı aynı, satır farklı.
- E2E 07-kiosk-lock.spec.js çalıştırılmadı (Playwright ve canlı sunucu gerekir); dosya değiştirilmedi.
- DualScreen namespace tek koşumda HalfPortion testi düştü (yukarıda).
