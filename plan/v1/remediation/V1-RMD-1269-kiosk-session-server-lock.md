# V1-RMD-1269 - Kiosk kilidi sunucu tarafında oturumu durdurur (F0140)

- Task ID: V1-RMD-1269
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

V1-RMD-739 denetimi F0140: kilit yalnız istemcidedir (`kiosk-lock.js`,
`localStorage`). Oturum çerezi olan biri kilit ekranını atlayıp API'yi doğrudan
çağırabilir. Bu görev kilidi sunucuya taşır (CTO kararı, koordinatör mesajı):

- Kilit kalıcıdır: `identity.device_sessions.locked_at` (in-memory yok); sunucu
  yeniden başlasa da kilit kalır.
- Kilit tüm oturum çerezlerini kapsar: `alkaros.cashier` ve `alkaros.manager`.
  Kilitleme, isteğin sunduğu her oturum çerezinin satırını kilitler.
- Tek pipeline middleware: kilitli bir oturum sunan her istek 423
  `SESSION_LOCKED` alır. Bir çerez çıkarılsa bile kilitli bir oturum sunulan
  istekte varsa reddedilir (fail closed). Hub negotiate ve yeni hub bağlantıları
  da aynı middleware'den geçer.
- İzinli yollar kilitliyken: `unlock`, `lock-status`, `logout`, `login`.
- PIN ile açma aynı kullanıcının devamıdır: V1-RMD-277 token rotasyonu korunur
  (yeni satır kilitsizdir). Aynı tarayıcıda kilitli, başka kullanıcıya ait bir
  oturum giriş sırasında iptal edilir.
- PIN yanlışsa kilit kalır; V1-RMD-151 beş yanlış denemede oturumu iptal etme
  davranışı aynen çalışır.
- Tarayıcı yenilenince istemci `/api/v1/auth/session` 423 alır ve kilit ekranını
  gösterir.
- Açık hub bağlantıları: istemci kilitlenince hub'ı durdurur; durduramadığı
  durumlar RESULT.md'de kalan risk olarak yazılır.

## Owned surface

- `plan/v1/remediation/V1-RMD-1269-kiosk-session-server-lock.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1269/**`
- `database/migrations/V1/V1-RMD-1269/238-device-session-lock.up.sql` (yeni)
- `database/migrations/V1/V1-RMD-1269/238-device-session-lock.down.sql` (yeni)
- `tests/Modules/Identity/DeviceSessions/DeviceSessionLockTests.cs` (yeni)
- `tests/Modules/Identity/DeviceSessions/ALKAROS.Identity.DeviceSessions.Tests.csproj` (yalnız 238 fixture satırı)
- Sınırlı ek — aşağıdaki yollar başka görevlerin (Done) sahipliğindedir; bu görev yalnız listelenen değişikliği yapar (geri-tik olmadan):

  - database/MigrationComposition/order.json (yalnız 238 girdisi ve phaseBRange.max)
  - src/Host/Composition/Migrations/MigrationManifest.cs (yalnız PhaseBMax)
  - tests/Host/MigrationComposition/Manifest/ManifestTests.cs (yalnız 238 kimliği ve PhaseBMax beklentisi)
  - src/Modules/Identity/DeviceSessions/IDeviceSessionService.cs (yalnız LockAsync imzası)
  - src/Modules/Identity/DeviceSessions/DeviceSessionService.cs (yalnız LockAsync)
  - src/Modules/Identity/DeviceSessions/IDeviceSessionRepository.cs (yalnız SetLockedAsync)
  - src/Modules/Identity/DeviceSessions/PostgresDeviceSessionRepository.cs (yalnız SetLockedAsync SQL'i)
  - tests/Modules/Identity/DeviceSessions/DeviceSessionServiceTests.cs (yalnız kilit testleri)
  - tests/Modules/Identity/DeviceSessions/Fixtures/DeviceSessionsTestDatabase.cs (yalnız 238 uygulaması)
  - src/Host/DualScreen/DualScreenStore.cs (yalnız kilit durumu okuma ve SetLocked çağrısı)
  - src/Host/DualScreen/DualScreenApplication.cs (yalnız middleware ve izinli yollar)
  - src/Host/DualScreen/DualScreenApplication.Endpoints.cs (yalnız lock, lock-status, unlock ve login kuralları)
  - src/Host/DualScreen/DualScreenContracts.cs (yalnız gerekiyorsa lock-status yanıt kaydı)
  - src/Host/Composition/Errors/ApiErrorCatalog.cs (yalnız SESSION_LOCKED eşlemesi)
  - tests/Host/MigrationComposition/DualScreen/DualScreenLockTests.cs (yeni; HTTP kilit testleri)
  - tests/Host/MigrationComposition/DualScreen/DualScreenStoreTests.cs (yalnız kilit okuma testi)
  - tests/Host/MigrationComposition/ALKAROS.Host.Tests.csproj (yalnız 238 fixture satırı, gerekiyorsa)
  - tests/Host/Experience/Catalog/ALKAROS.Host.Experience.Catalog.Tests.csproj (yalnız 238 fixture satırı)
  - tests/Host/Experience/HelpRequests/ALKAROS.Host.Experience.HelpRequests.Tests.csproj (yalnız 238 fixture satırı)
  - tests/Host/Experience/OnlineOrdering/ALKAROS.Host.Experience.OnlineOrdering.Tests.csproj (yalnız 238 fixture satırı)
  - tests/Host/Experience/PendingOrderNotifications/ALKAROS.Host.Experience.PendingOrderNotifications.Tests.csproj (yalnız 238 fixture satırı)
  - tests/Host/Experience/QnbCredentialSettings/ALKAROS.Host.Experience.QnbCredentialSettings.Tests.csproj (yalnız 238 fixture satırı)
  - tests/Host/Experience/RelaySettings/ALKAROS.Host.Experience.RelaySettings.Tests.csproj (yalnız 238 fixture satırı)
  - tests/Host/Experience/TokenTerminalSettings/ALKAROS.Host.Experience.TokenTerminalSettings.Tests.csproj (yalnız 238 fixture satırı)
  - tests/Host/Experience/WaiterNotifications/ALKAROS.Host.Experience.WaiterNotifications.Tests.csproj (yalnız 238 fixture satırı)
  - tests/Host/Experience/WebPush/ALKAROS.Host.Experience.WebPush.Tests.csproj (yalnız 238 fixture satırı)
  - tests/Host/Experience/Orders/Comp/ALKAROS.Host.Experience.Orders.Comp.Tests.csproj (yalnız 238 fixture satırı)
  - tests/Host/Experience/Orders/Confirmation/ALKAROS.Host.Experience.Orders.Confirmation.Tests.csproj (yalnız 238 fixture satırı)
  - tests/Host/Experience/Orders/TableDraft/ALKAROS.Host.Experience.Orders.TableDraft.Tests.csproj (yalnız 238 fixture satırı)
  - tests/Host/Experience/Orders/Void/ALKAROS.Host.Experience.Orders.Void.Tests.csproj (yalnız 238 fixture satırı)
  - tests/Host/Experience/Orders/VoidSent/ALKAROS.Host.Experience.Orders.VoidSent.Tests.csproj (yalnız 238 fixture satırı)
  - tests/Architecture/ApiConventions/idempotency_allowlist.json (yalnız lock ucu için gerekiyorsa)
  - tests/Architecture/ApiConventions/MutatingEndpointIdempotencyTests.cs (yalnız gerekiyorsa)
  - tests/Architecture/ApiConventions/ApiRouteAuthorizationTests.cs (yalnız yeni uçlar için gerekiyorsa)
  - tests/Architecture/ApiConventions/ApiErrorMappingTests.cs (yalnız SESSION_LOCKED eşlemesi gerekiyorsa)
  - src/Clients/WaiterPwa/wwwroot/js/api.js (yalnız 423 SESSION_LOCKED olayı)
  - src/Clients/WaiterPwa/wwwroot/js/kiosk-lock.js (yalnız sunucu kilidi akışı)
  - src/Clients/WaiterPwa/wwwroot/js/auth.js (yalnız kilit durum temizliği ve logout yönlendirmesi)
  - src/Clients/WaiterPwa/wwwroot/js/state.js (yalnız kilit ekranı öğeleri)
  - src/Clients/WaiterPwa/wwwroot/js/offline-queue.js (yalnız 423 SESSION_LOCKED geçici sayımı; kuyruk silinmez)
  - src/Clients/WaiterPwa/wwwroot/waiter-app.js (yalnız boot kilit kontrolü ve hub durdurma)
  - src/Clients/WaiterPwa/wwwroot/index.html (yalnız kilit ekranında Şifreyle giriş düğmesi)
  - src/Clients/WaiterPwa/wwwroot/sw.js (yalnız CACHE_NAME artışı)
  - tests/Clients/StaticApps/kiosk-lock-server.test.js (yeni; kilit istemci testi)
  - tests/E2E/WaiterPwa/specs/07-kiosk-lock.spec.js (yalnız sunucu kilidi senaryosu)
  - tests/Clients/WaiterPwa/Frontend/test_waiter_pwa_frontend.py (yalnız kilit statik kontrolleri)
  - src/Clients/PosTerminal/src/api.ts (yalnız 423 SESSION_LOCKED eşlemesi)
  - src/Clients/PosTerminal/src/strings.ts (yalnız Türkçe 423 metni)
  - src/Clients/PosTerminal/src/api.test.ts (yalnız 423 eşleme testi)

## In scope

1. Migration 238: `identity.device_sessions.locked_at timestamptz NULL` (additive;
   down script kolonu kaldırır). Mevcut okuma SQL'i değişmez.
2. Identity: `LockAsync` tüm verilen oturum kimliklerini kilitler (idempotent;
   `locked_at` NULL ise `now()`). Kilit yalnız bu yolla yazılır.
3. Middleware (DualScreenApplication): her istekte cashier/manager çerezlerinden
   oturum satırlarına bakar; herhangi biri kilitliyse ve yol izinli değilse 423
   `SESSION_LOCKED` döner. İzinli yollar: `/api/v1/auth/unlock`,
   `/api/v1/auth/lock-status`, `/api/v1/auth/logout`, `/api/v1/auth/login`.
4. Uçlar: `POST /api/v1/auth/lock` (sunulan oturum çerezlerini kilitler; PIN
   tanımlı değilse 409 `PIN_NOT_SET`), `GET /api/v1/auth/lock-status` (`{ locked }`).
5. Unlock (PIN): doğruysa cashier çerezi V1-RMD-277 ile rotate edilir; aynı
   kullanıcıya ait kilitli manager satırları iptal edilir. Yanlışsa kilit kalır;
   beş yanlış denemede V1-RMD-151 davranışı değişmez.
6. Login: çerez değiştiğinde önceki kilitli ve başka kullanıcıya ait oturum iptal edilir.
7. WaiterPwa: idle kilit sunucuda `lock` çağırır; sunucu onaylamadan yerel kilit
   ekranı açılmaz. Boot'ta 423 → kilit ekranı. 423 `SESSION_LOCKED` → kilit ekranı;
   offline kuyruk bu yanıtı geçici sayar, kuyruk silinmez. Kilit ekranında
   "Şifreyle giriş" (önce logout). PIN_NOT_SET (409) → logout + tam giriş.
8. PosTerminal: 423 `SESSION_LOCKED` için Türkçe metin; ham kod gösterilmez.
9. `sw.js` `CACHE_NAME` bir artar (istemci dosyaları değişti).

## Out of scope

- Manager/supervisor için ayrı PIN yok.
- Oturum süresi (30 gün) ve idle süresi (3 dakika) değişmez.
- Cashier/PosTerminal'de kilit başlatma UI'si yok; yalnız 423 metni eklenir.
- Mevcut satırlar için veri geçişi yok (`locked_at` başlangıçta NULL).

## Dependencies

- V1-RMD-151
- V1-RMD-277

## Acceptance evidence

- Migration 238: boş PostgreSQL veritabanında migrate komutu exit 0; ileri
  kolon oluşur, geri kolon kalkar. Çıktılar `evidence/V1-RMD-1269/migration/`.
- Kırmızı test (düzeltmeden önce) gerçek exit code ile kaydedilir.
- Yeşil: her etkilenen test projesi bir kez, sırayla, `dotnet build ... -m:1
  -p:UseSharedCompilation=false` ve `dotnet test ... --no-build` exit 0.
- Zorunlu testler (PostgreSQL, gerçek HTTP): kilitliyken çerezle doğrudan API
  çağrısı 423 `SESSION_LOCKED`; çerez çıkarılınca bypass yok; Host yeniden
  başlatılınca kilit kalır; yanlış PIN kilidi açmaz ve beş denemede oturum iptal
  edilir; doğru PIN kilidi açar ve sonraki çağrı 200; logout kilitliyken çalışır;
  tarayıcı yenilenince istemci kilit ekranını gösterir.
- Mutasyon: en az iki mutasyon (kilit kontrolünü kaldır; izinli yol listesini
  genişlet) `cp` ile geri alınır, `cmp` ile doğrulanır.
- İki bağımsız salt-okunur inceleme (qa-guvenlik-yetki + qa-backend veya
  qa-veritabani): `evidence/V1-RMD-1269/REVIEWS.md`.
- `python tools/plan-audit/plan_audit_tool.py validate` ve
  `python tools/consistency-audit/consistency_audit.py`: sıfır hata, sıfır uyarı.
- `python tools/task-scope/task_scope_tool.py --task-id V1-RMD-1269 --diff-base <InProgress commit>` exit 0.
- `src/Clients/**` değişikliği: `node tools/client-build-gate/clientBuildGate.js --base <başlangıç commit>` exit 0.

## Handoff

- None
