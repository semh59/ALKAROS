# V1-RMD-1271 - Tarayıcı kilit işareti geri gelir; sunucu kilidi alınamazsa yenilemede kilit kalır

- Task ID: V1-RMD-1271
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: remediation
- Surface state: Planned

## Goal

V1-RMD-1269 kilidi sunucuya taşırken tarayıcıdaki `alkaros_waiter_locked` işaretini kaldırdı.
Sonuç gerileme: sunucu kilidi alınamadıysa (çevrimdışı ya da hata), yenileme ekranı kilitsiz
açıyor. Bu görev işareti ek bir kaynak olarak geri getirir; tek kaynak olmaz.

- İşaret kilit ekranı gösterildiğinde yazılır.
- İşaret yalnız başarılı PIN açmada, şifreyle giriş başarılı olduğunda ve açık çıkışta silinir.
- Açılışta işaret varsa kilit ekranı gösterilir ve sunucu kilidi yeniden denenir; oturum
  kontrolüne ulaşılamasa bile (çevrimdışı) kilit gösterilir.
- Sunucu 423 `SESSION_LOCKED` döndürmeye devam eder; işaret bu kararın yerine geçmez.

## Owned surface

- `plan/v1/remediation/V1-RMD-1271-kiosk-lock-browser-flag-restored.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1271/**`
- `tests/Host/MigrationComposition/DualScreen/DualScreenLockTests.cs` (yalnız sahiplik düzeltmesi; kod değişikliği yok, V1-RMD-1269 kaynaklı açık sahiplik)
- Sınırlı ek — aşağıdaki yollar başka görevlerin (Done) sahipliğindedir; bu görev yalnız listelenen değişikliği yapar (geri-tik olmadan):

  - src/Clients/WaiterPwa/wwwroot/js/kiosk-lock.js (yalnız işaret yazma/silme, açılış kilit kararı ve sunucu kilidi yeniden denemesi)
  - src/Clients/WaiterPwa/wwwroot/waiter-app.js (yalnız açılış kararında kilit çağrısı ve girişte işaret silme)
  - src/Clients/WaiterPwa/wwwroot/sw.js (yalnız CACHE_NAME artışı)
  - tests/Clients/StaticApps/kiosk-lock-server.test.js (yalnız işaret ve açılış kilit testleri)

## In scope

1. Kırmızı test (düzeltme öncesi): sunucu kilidi alınamadığında (fetch reddedildi) kilit ekranı
   açılır ve işaret yazılır; sayfa yenilenir (modüller yeniden yüklenir), oturum kontrolü
   çevrimdışı döner; açılış kararı kilidi göstermelidir. Düzeltme öncesi bu karar fonksiyonu
   yoktur; test kırmızıdır.
2. Düzeltme: `kiosk-lock.js` içinde `presentLock` işareti yazar; `submitPin` başarılı açmada,
   `signInWithPassword` ve `waiter-app.js` giriş başarısında işareti siler; açılış kararı
   (`resumeLock`) `locked`, ya da işaret var ve PIN tanımlı ise kilidi gösterir ve sunucu kilidini
   yeniden dener (409 ise mevcut şifreyle giriş akışı).
3. `waiter-app.js` `init()` açılış kararını `resumeLock` üzerinden verir (session 'no' hariç).
4. Yeşil: `tests/Clients/StaticApps` vitest dosyası exit 0 (tek fork).
5. Mutasyon (en az iki; cp ile yedek, geri alma, cmp): M1 `presentLock` işaret yazmayı kaldırır →
   kırmızı test kırmızı kalır/yeşil olursa rapor; M2 `resumeLock` işaret kontrolünü kaldırır →
   açılış testi kırmızı olmalıdır.
6. `sw.js` `CACHE_NAME` bir artar (istemci dosyaları değişti).
7. Kanıt: `evidence/V1-RMD-1271/` altında kırmızı, yeşil, mutasyon, client-build-gate ve iki
   salt-okunur inceleme (qa-guvenlik-yetki ve qa-frontend) `REVIEWS.md` içinde.

## Out of scope

- Sunucu tarafı kilit kuralları (423 ve izinli yollar) değişmez.
- PosTerminal ve Cashier ekranları değişmez.
- Çevrimdışı açma yoktur; açma her zaman sunucu PIN denetimi ister.
- Yeni API ucu eklenmez.

## Dependencies

- V1-RMD-1269

## Acceptance evidence

- Kırmızı test (düzeltmeden önce) gerçek exit code ile `evidence/V1-RMD-1271/red/`.
- Yeşil vitest ve `node tools/client-build-gate/clientBuildGate.js --base <InProgress commit>` exit 0.
- İki mutasyon ve cmp çıktıları `evidence/V1-RMD-1271/mutation/`.
- `python tools/plan-audit/plan_audit_tool.py validate`: sıfır hata ve sıfır uyarı.
- `python tools/consistency-audit/consistency_audit.py`: temiz.
- `python tools/task-scope/task_scope_tool.py --task-id V1-RMD-1271 --diff-base <InProgress commit>` exit 0.

## Handoff

- None
