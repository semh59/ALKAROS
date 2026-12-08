# V1-RMD-1271 sonuç

Kapsam: V1-RMD-1269 tarayıcı kilit işaretini (`alkaros_waiter_locked`) kaldırmıştı. Sunucu kilidi
alınamazsa (çevrimdışı, hata) yenileme ekranı kilitsiz açıyordu. Bu görev işareti ek kaynak olarak geri getirir.

## Yapılan
- `kiosk-lock.js`: kilit ekranı açılınca işaret yazılır (`presentLock`); PIN ile açmada (`submitPin`) ve
  şifreyle girişte/çıkışta silinir. `lockScreen` önce ekranı kilitler, sonra sunucu kilidini ister; hata
  durumunda yerel kilit kalır ve `LOCK_RETRY_MS` (15 sn) sonra yeniden denenir. 409 (PIN yok) şifreyle girişe gider.
- `resumeLock(sessionState, onUnlock)`: sunucu `locked` ise, ya da işaret varken PIN tanımlıysa kilidi gösterir
  ve sunucu kilidini yeniden dener. Oturum kontrolü ulaşılamasa bile (`offline`) işaret kilidi gösterir.
- `waiter-app.js`: açılışta karar `resumeLock` üzerinden; girişte ve çıkışta işaret silinir.
- `sw.js`: `CACHE_NAME` v23 -> v24.
- Sunucu tarafı değişmedi: 423 `SESSION_LOCKED` yine kilitler; işaret onun yerine geçmez.

## Kırmızı, yeşil, mutasyon
- Kırmızı (düzeltme öncesi): `evidence/V1-RMD-1271/red/vitest-red.log`, exit 1. 4 yeni test kırmızı
  (`resumeLock` yok; işaret yazılmıyor), 3 eski test yeşil.
- Test ortamı düzeltmesi: kırmızıdan sonra yeni testlerde modül durumu sızıntısı (önceki testin
  `resumeLock` modülü `locked=true` bırakıyordu) görüldü; yalnız test koşullandırması değiştirildi
  (`beforeEach` ile `vi.resetModules`). Kırmızı kanıt bu değişiklikten önceki dosyayla alındı.
- Yeşil: `evidence/V1-RMD-1271/green/vitest-green.log`, 7/7, exit 0.
- M1 (işaret yazımı kaldırıldı): 2 test kırmızı. `evidence/V1-RMD-1271/mutation/m1-vitest.log`.
  Geri alma cmp ile doğrulandı.
- M2 (PIN açmada işaret silinmesi kaldırıldı): 1 test kırmızı. `evidence/V1-RMD-1271/mutation/m2-vitest.log`.
  Geri alma cmp ile doğrulandı.
- `node tools/client-build-gate/clientBuildGate.js --base e69aa281b`: exit 0.
- `plan_audit_tool.py validate`: 0 hata, 0 uyarı. `consistency_audit.py`: clean.

## Açık riskler
- Sunucu kilidi hiç alınamadıysa, işaret yalnız bu tarayıcıdadır; başka cihazdan bakıldığında kilit görünmez.
- Yerel kilit sunucu PIN denetimi olmadan açılmaz; çevrimdışıyken açma mümkün değildir (kasıtlı).
- İşaret temizlenmeden tarayıcı verisi silinirse (kullanıcı, depolama temizliği) yerel kilit kaybolur;
  sunucu kilidi alınmışsa 423 yine kilitler.
- E2E `07-kiosk-lock.spec.js` çalıştırılmadı (Playwright ve canlı sunucu gerekir).

## İnceleme sonrası düzeltmeler (son durum)
- qa-frontend bulgusu: sign-out başarısızsa işaret silinmiyordu (kritik). Düzeltildi; iki test eklendi.
- 423 yanıtı kilit isteğinde başarı sayılır; yeniden deneme zamanlayıcısı tek kimlikli; açılışta `start()` yalnız `yes` ise.
- Son vitest: 9/9, `evidence/V1-RMD-1271/green/vitest-green-2.log`, exit 0.
- Son mutasyonlar (son koda göre): M1 3 kırmızı, M2 1 kırmızı; ikisi de cp ile geri alındı, cmp doğrulandı.
- Son gate: client-build-gate exit 0; task-scope exit 0; plan-audit 0/0; consistency clean.
- Kalan risk: E2E çalıştırılmadı; hub soketleri; kasiyer dışı PIN yok (1269'dan).
