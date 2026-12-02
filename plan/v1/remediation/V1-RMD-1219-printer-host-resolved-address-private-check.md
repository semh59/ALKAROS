# V1-RMD-1219 - Yazıcı ana bilgisayar adının bağlanma anında özel ağ denetimi

- Task ID: V1-RMD-1219
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

V1-RMD-1217 yazıcı adresinde ana bilgisayar adını kayıt anında yalnız sözdizimiyle kabul ediyor. Ad, bağlanma anında DNS ile loopback veya halka açık bir adrese çözülebilir (DNS yeniden bağlama dahil); sunucu o adrese ham TCP ile ESC/POS ve çekmece baytı gönderir (SSRF benzeri risk). Düzeltme: her bağlanma anında ad çözümlenir, dönen TÜM adresler RFC 1918 özel IPv4 aralığında olmalıdır; aksi halde bağlantı yapılmaz. Bağlantı, denetlenen adrese yapılır; ad ikinci kez çözümlenmez. Kayıt anındaki sözdizimi kuralı (1217) değişmez.

## Owned surface

- `evidence/V1-RMD-1219/**`
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/Modules/Kitchen/PrintQueue/TcpEscPosPrinterTransport.cs (yeni `PrinterEndpointGuard` sınıfı, bağlanma adımı ve isteğe bağlı çözümleyici parametresi; V1-RMD-130 sahipliğinde)
  - tests/Modules/Kitchen/PrintQueue/TcpEscPosPrinterTransportTests.cs (guard testleri, bağlanma kurucusu; V1-RMD-130 sahipliğinde)
  - src/Modules/Kitchen/PrintQueue/CashDrawerKick.cs (yalnız `TcpCashDrawerKicker` bağlanma adımı ve isteğe bağlı çözümleyici parametresi; V1-RMD-1133 sahipliğinde)
  - tests/Modules/Kitchen/PrintQueue/CashDrawerKickTests.cs (yalnız kurucu çağrıları ve denetim reddi testi; V1-RMD-1133 sahipliğinde)

## In scope

1. `PrinterEndpointGuard.ResolvePrivateAsync(string host, CancellationToken ct, Func<string, CancellationToken, Task<IPAddress[]>>? resolve = null)`: IP değişmezi ise çözümleme yapılmadan o adres; değilse `Dns.GetHostAddressesAsync` (ya da enjekte edilen çözümleyici). Sonuç boşsa veya adreslerden HERHANGİ biri RFC 1918 IPv4 (10/8, 172.16/12, 192.168/16) değilse `PrinterUnreachableException`. Dönüş: denetlenen ilk adres.
2. `TcpEscPosPrinterTransport`: kurucuya isteğe bağlı `Func<string, CancellationToken, Task<IPAddress>> resolveTarget` (varsayılan: guard). Çözümleme ve `ConnectAsync` mevcut 5 sn bağlanma sınırı içinde; `ConnectAsync` çözümlenen `IPAddress` ile yapılır, ad ile değil. Yazma ve durum zaman sınırları değişmez.
3. `TcpCashDrawerKicker`: aynı çözümleyici parametresi; çözümleme ve bağlanma 1 sn tavan içinde; denetim reddi `Failure = "address not private"` döner, fırlatmaz.
4. Testler (`TcpEscPosPrinterTransportTests` içinde guard testleri, sahte çözümleyici; gerçek DNS'e çıkılmaz): (a) ada çözülen loopback (`printer.localtest.me` -> 127.0.0.1) reddedilir; (b) halka açık adres reddedilir (Theory: 8.8.8.8, 1.1.1.1, 169.254.1.1 link-local, fd00::1 IPv6); (c) karışık liste (192.168.1.5 + 8.8.8.8) reddedilir; (d) özel adres (192.168.1.5) kabul edilir; (e) `host.docker.internal` benzeri ad -> 192.168.65.254 kabul edilir; (f) IP değişmezi halka açık (8.8.8.8) reddedilir ve çözücü çağrılmaz; (g) boş çözümleme sonucu reddedilir; (h) çözücü tam bir kez çağrılır ve dönen adres bağlanılan adrestir.
5. Mevcut soket testleri (`TcpEscPosPrinterTransportTests`, `CashDrawerKickTests`): loopback dinleyicisi ad `printer.test` ile ve çözücü enjekte edilerek çalışır (gerçek teslimat davranışı korunur). Yeni test: varsayılan transport `127.0.0.1` ve dinleyici varken `PrinterUnreachableException` atar ve dinleyici hiç bağlantı almaz; kasa kicker aynı durumda `Failure = "address not private"` döner.
6. Mutasyon (`cp` yedeği + `cmp` ile geri alma, en az 3 mutant): M1 guard loopback'i kabul eder (`127` aralığı eklenir) -> guard testleri kırmızı; M2 yalnız ilk adres denetlenir (`All` yerine `First`) -> karışık liste testi kırmızı; M3 transport çözümlenen adres yerine ad ile bağlanır -> soket testleri kırmızı.

## Out of scope

- IPv6 desteği (IPv6 ve IPv4-eşlemeli adresler reddedilir; kalan sınırlama RESULT.md'de yazılır).
- Kayıt anı sözdizimi kuralı (V1-RMD-1217) ve veritabanı değişikliği.
- Yazıcı protokolü, ESC/POS biçimi, çekmece davranışı.
- Kullanıcıya gösterilen hata metni: mevcut genel Türkçe "Yazıcıya ulaşılamadı" eşlemesi kullanılır; ayrıntı yalnız log'da kalır.
- Yeniden yazdırma eylemi (V1-RMD-1220).

## Dependencies

- V1-RMD-1217
- V1-RMD-130
- V1-RMD-1133

## Acceptance evidence

1. Kırmızı: guard testleri uygulama öncesi (guard gövdesi `NotImplementedException` iken) exit code 0 değil (`evidence/V1-RMD-1219/red-*.txt`).
2. Yeşil: `dotnet test --no-build --filter` ile `PrinterEndpointGuardTests`, `TcpEscPosPrinterTransportTests`, `CashDrawerKickTests` exit code 0.
3. Derleme: `dotnet build` exit code 0.
4. Mutasyon M1, M2, M3 kırmızı ve `cmp` ile geri alındı.
5. Allowlist diff, plan-audit ve consistency-audit temiz; iki bağımsız qa incelemesi (qa-guvenlik-yetki dahil, salt okunur) `evidence/V1-RMD-1219/REVIEWS.md`.

## Handoff

- None
