# V1-RMD-1212 - Yazıcı simülatörü: TCP 9100, durum yanıtı, ESC/POS çözücü ve olay kaydı

- Task ID: V1-RMD-1212
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Planned

## Goal

Gerçek fiş yazıcısı gelmeden önce, ürünün yazıcıya gönderdiği ham ESC/POS baytlarını yakalayıp Türkçe olarak gösteren bağımlılıksız bir yazıcı simülatörü (`tools/printer-lab/printer-sim.mjs`) hazırlar. Simülatör ürünün `TcpEscPosPrinterTransport` beklediği DLE EOT durum yanıtını verir, `--fault` ile kağıt bitti, kapak açık, çevrimdışı ve hata durumlarını simüle edebilir, kesme (GS V) ve çekmece darbesi (ESC p) komutlarını "KAĞIT KESİLDİ" ve "ÇEKMECE AÇILDI" olaylarına çevirir ve ham baytları `tools/printer-lab/out/` altına kaydeder. Dışa açık API (V1-RMD-1213 kullanır): `createPrinterSim`, `decodeEscPos`, `encodeCp857`, `encodeAscii`, `ESC_POS`.

## Owned surface

- `evidence/V1-RMD-1212/**`
- `tools/printer-lab/printer-sim.mjs`
- `tools/printer-lab/printer-sim.test.mjs`
- `tools/printer-lab/escpos-fixtures.json`
- `tools/printer-lab/.gitignore`
- Sınırlı ek — yol ilgili görevin sahipliğinde kalır (geri-tik olmadan):
  - .github/workflows/task-scope.yml (yalnız "Node contract tests" adımına `node --test tools/printer-lab/printer-sim.test.mjs` satırı eklenir)
  - tests/Modules/Kitchen/PrintQueue/PrinterLabFixtureTests.cs (V1-KIT-003 dizinindeki yeni dosya; mevcut testlere dokunmaz)

## In scope

1. Ürün tarafı doğrulaması (koddan): `TcpEscPosPrinterTransport` yazıdan sonra `10 04 n` (n = 1..2) sorgusu gönderir, tek bayt yanıt bekler; `n=1` yanıtında bit 3 (0x08) çevrimdışı, `n=2` yanıtında bit 2 (0x04) kapak açık, bit 5 (0x20) kağıt bitti, bit 6 (0x40) hata demektir. Simülatör yanıtı bu bitlere göre üretir; sabit bit 1 ve 4 (0x12) ESC/POS standart DLE EOT yanıtında kalır.
2. TCP dinleyici `0.0.0.0` üzerinde, `--port` (0 ise geçici port) ile açılır; Docker'dan `host.docker.internal` ile erişilebilir.
3. Bayt akışı parçalı gelse de doğru çözülür (komut TCP paketine bölünebilir). Komut parametre uzunlukları sabittir: ESC @ 0; ESC t, ESC GS t, ESC a, ESC E, ESC d, GS ! 1; ESC p 3; GS V 1 (m 65 veya 66 ise +1); DLE EOT 1. Bilinmeyen komut "BİLİNMEYEN KOMUT 0x.." olayı olarak yazılır, sessizce atılmaz.
4. Metin Türkçe kod sayfası 857 ile çözülür: ÇĞİÖŞÜ çğıöşü ve `İ`/`ı` ayrımı doğru çıkar. Tablo, Node'da hazır `ibm857` çözücüsü olmadığı için gömülü 128 girişlik tablodur ve Windows cp857 eşlemesinden alınır. ESC t 13 / 37 ve ESC GS t 12 tablo seçimi olarak tanınır.
5. Olaylar Türkçe: "YAZICI BAŞLATILDI" (ESC @), "KOD SAYFASI SEÇİLDİ" (ESC t), "KAĞIT KESİLDİ" (GS V), "ÇEKMECE AÇILDI" (ESC p, pin ve süre ile), "DURUM SORGUSU n" (DLE EOT). Her olay konsola ve `out/events.log` dosyasına yazılır.
6. Ham baytlar her bağlantı için `out/raw/` altında dosyaya yazılır.
7. Küçük HTTP durum sayfası (`--http 9101`, `0` ise geçici port): `/` son fişleri çözülmüş metinle ve son çekmece darbesi zamanıyla gösterir (HTML kaçışlı); `/state.json` aynı veriyi JSON döner. Test için kullanılır.
8. `escpos-fixtures.json`: init, tablo seçimi, kesme, çekmece darbesi, durum sorguları ve kod sayfası 857 Türkçe örneği için onaltılık baytlar ile `ALKAROS_PRINTER_PROFILE` ile üretilen gerçek bir `EscPosTicketFormatter.FormatToEscPosBytes` çıktısı (Türkçe ürün adı içeren sabit bir fiş, sabit zaman damgası). Dosya onaltılık metindir, ikili değildir; git satır sonu dönüşümü baytları bozmaz.
9. `PrinterLabFixtureTests.cs`: ürünün gerçek sabitleri ve çıktıları fixture ile birebir eşittir. Ayrıca ürünün ₺ davranışı kayda geçirilir: `EscPosEncoding.Encode("₺", Epson)` ve `Ascii` profili `?` (0x3F) üretir; bu bir "beklenen mevcut davranış" testidir, düzeltme yapılmaz.
10. Node testleri (`node:test`, bağımlılıksız): fixture fişinin çözülmesi, çekmece darbesi, kesme, ESC @, ESC t parametresinin CR olarak sızmaması, parçalı akış, bilinmeyen komut, DLE EOT yanıtı (normal ve her `--fault` değeri), TCP uçtan uca, HTTP durum sayfası, ham kayıt dosyası ve fixture'ın JS sabitleriyle eşitliği.
11. Mutasyon (cp yedeği, her turdan sonra `cmp` ile geri alma): (M1) kod sayfası, 0x8D `ı` yerine `i` yazılır; (M2) çekmece algısı, ESC p olayı üretilmez; (M3) kesme algısı, GS V 66 (B) kabul edilmez. Her mutant en az bir testte kırmızı olmalıdır.

## Out of scope

- Ürün kodunda hiçbir değişiklik (`src/**` yazılamaz); ₺ işaretinin düzeltilmesi; Ascii profili ve kod sayfası seçim mantığı değişikliği.
- Gerçek yazıcı, DHCP, Windows güvenlik duvarı ve Docker yığınının başlatılması (bu görevde yalnız yerel TCP ve Node testleri).
- Yazıcı durum sorgusu n=3 ve n=4 için Türkçe yorum (ürün kullanmıyor; `printer-check` ham değer gösterir, V1-RMD-1213).
- Yeni npm bağımlılığı, vitest yapılandırması, lockfile.

## Dependencies

- None

## Acceptance evidence

1. Kırmızı çıktı: testler yazılı ama uygulama yokken `node --test tools/printer-lab/printer-sim.test.mjs` exit code 0 değildir (`evidence/V1-RMD-1212/red.txt`).
2. Yeşil çıktı: `node --test tools/printer-lab/printer-sim.test.mjs` exit code 0, geçen/toplam sayısı.
3. .NET: `dotnet build` ve `dotnet test --no-build --filter "FullyQualifiedName~PrinterLabFixtureTests"` exit code 0 (`-m:1 -p:UseSharedCompilation=false`).
4. Üç mutant (M1, M2, M3) için her biri kırmızı, `cmp` ile geri alma çıktısı.
5. Yerel çalıştırma kanıtı: simülatör `--port` ile açılır, fixture baytları `nc`/Node TCP istemcisiyle gönderilir, konsol olayları ve `out/events.log` çıktısı kaydedilir.
6. Allowlist diff kontrolü (görev başlangıç commit'ine göre), plan-audit ve consistency-audit temiz.
7. İki bağımsız qa-* incelemesi (salt okunur), bulgular `evidence/V1-RMD-1212/REVIEWS.md` içinde.

## Handoff

- V1-RMD-1213
