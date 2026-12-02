# V1-RMD-1219 sonuç (ara kayıt, Done değil)

## Tehdit modeli kararı (koordinatör, 2026-12-02)

- Ad (DNS ile çözülen): çözümlenen TÜM adresler RFC 1918 özel IPv4 olmalı; loopback veya halka açığa çözülen ad reddedilir.
- Doğrudan yazılmış IP literal: RFC 1918 kabul; loopback literal (127.0.0.0/8, ::1) bilerek KABUL (yönetici açıkça yazmıştır, DNS hilesi yok; lab/simülatör ve mevcut testler 127.0.0.1 kullanır); halka açık literal ve link-local (169.254/16) reddedilir.
- "localhost": çözümleme yapılmadan loopback sayılır ve kabul edilir (hosts dosyası, saldırgan DNS'i değil).
- Bağlantı, denetlenen adrese yapılır; ad ikinci kez çözülmez (DNS yeniden bağlama).

## Kod

- `src/Modules/Kitchen/PrintQueue/TcpEscPosPrinterTransport.cs`: `PrinterEndpointGuard.ResolvePrivateAsync`, transport ve kicker bağlanma adımı, isteğe bağlı çözümleyici parametresi (test dikişi; varsayılan guard).
- `src/Modules/Kitchen/PrintQueue/CashDrawerKick.cs`: denetim reddi `Failure = "address not private"`.
- Testler: `tests/Modules/Kitchen/PrintQueue/TcpEscPosPrinterTransportTests.cs`, `CashDrawerKickTests.cs`.

## Kanıt

- Kırmızı (guard gövdesi stub iken): 16 başarısız. `red-tests.txt`.
- Yeşil (kural güncellemesi sonrası, PrintQueue filtreli): 49/49 (`green2-tests.txt`).
- Mutasyon (cp yedeği + cmp geri alma, üçü de öldürüldü):
  - M1 ad için loopback kabulü: 1 başarısız (`mut-M1-name-loopback-allowed-test.txt`).
  - M2 yalnız ilk adres denetimi: 1 başarısız (`mut-M2-first-address-only-test.txt`).
  - M3 çözümlenen IP yerine adla bağlanma: 11 başarısız (`mut-M3-connect-by-name-test.txt`).
- Dış test dosyaları DEĞİŞTİRİLMEDİ (`CashDrawerHttpTests.cs`, `KitchenOperationsHttpTests.cs`, `PrinterLabFixtureTests.cs`).
  - `PrinterLabFixtureTests` (loopback literal): geçti (49 testin içinde).
  - `KitchenOperationsHttpTests`, yazıcı adresi/yeniden basım testleri (13 test, `host-kitchen-printer-tests.txt`): 13/13 geçti.
  - `CashDrawerHttpTests` (35 test, `host-cash-drawer-tests.txt`): 22 başarısız, 13 geçti. AYNI 22 test guard değişikliği olmadan (baseline, `baseline-cash-drawer-tests.txt`) da başarısız: 1219 kaynaklı değil. Sebep bu görevde incelenmedi (ör. "Conflict", "collection empty").

## Açık noktalar (1219 yüzeyi dışında, değiştirilmedi)

- Görev gövdesi (Goal, In scope 1, 4, 5) eski kuralı ("loopback YASAK") anlatıyor; kod yeni kuralı uyguluyor. Gövde yalnız Status/Assignee için değiştirilebildiğinden plan metni ayrı plan commit'iyle düzeltilmeli.
- 1217 kayıt anı kuralı (`CashDrawerSettings.IsValidPrinterHost`) hâlâ `127.0.0.1` ve `localhost` değerlerini kayıt anında reddediyor (KitchenOperationsHttpTests Theory'si bunu bekliyor). Çalışma zamanı kabulü ile kayıt anı reddi arasında tutarsızlık var; karar gerekli.
- `docs/operations/yazici-test-ortami.md` (satır 73, 93) "ana bilgisayar adı kabul edilir" diyor; yeni çalışma zamanı kuralı ad için özel ağ çözümü ister. Dokümana dokunulmadı, rapora yazıldı.
- Görev Done değil: iki bağımsız qa incelemesi (qa-guvenlik-yetki dahil) ve `RESULT`/`REVIEWS` tamamlanmadı; commit yok.
- IPv6: yalnız ::1 literal kabul; ad çözümlemesinde IPv6 reddedilir.

## Son durum (Done öncesi)

- Son yeşil (PrintQueue filtreli: TcpEscPosPrinterTransportTests, CashDrawerKickTests, PrinterLabFixtureTests): 59/59 (`green4-tests.txt`).
- Son mutasyon (son kod üzerinde, cp + cmp geri alma): M1 ad için loopback kabulü 1 başarısız; M2 yalnız ilk adres 1 başarısız; M3 adla bağlanma 11 başarısız. Kanıt: `final-mut-*-test.txt`.
- Host testleri (son kod değil, 1219 guard kararı sonrası): mutfak yazıcı adresi/yeniden basım 13/13 (`host-kitchen-printer-tests.txt`); `CashDrawerHttpTests` 13/35 geçti, 22 başarısız, aynı 22 guard değişikliği olmadan da başarısız (`baseline-cash-drawer-tests.txt`).
- Kök neden (CashDrawerHttpTests, doğrulandı): kasa adresi okunurken `CashDrawerSettings.GetActiveTargetAsync` → `ResolveTarget` → `TryParseAddress` → `IsValidPrinterHost("127.0.0.1")`. Bu doğrulayıcı 1217 ile yalnız özel IPv4 kabul ediyor; loopback reddedildiği için sürücü kapalı sayılıyor ve darbe gönderilmiyor (test satırı 67: `Assert.Single` boş koleksiyon). Düzeltme V1-RMD-1221 kapsamında.
- Bağımsız incelemeler: `REVIEWS.md`.
- Kalan risk: loopback literal kabulü (kabul edilmiş karar); IPv6 yalnız literal `::1`; 1217 kayıt anı kuralı ile çalışma zamanı kuralı tutarsız (1221 düzeltecek).
- Görev gövdesi (Goal, In scope 1, 4, 5) eski "loopback YASAK" kuralını anlatıyor; gerçek kural bu dosyada. Gövde Done aşamasında değiştirilemez (AGENTS.md).
