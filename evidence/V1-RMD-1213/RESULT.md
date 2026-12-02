# V1-RMD-1213 sonuç kanıtı

- Başlangıç commit'i (InProgress baseline): 9b4801ceb
- Bağımlılık: V1-RMD-1212 Done (e2a11f82f)
- Kapsam: tools/printer-lab/printer-check.mjs, printer-check.test.mjs, docs/operations/yazici-test-ortami.md; Sınırlı ek: docs/README.md (bir bağlantı satırı), docs/qa/device-browser-test-plan.md (bir çapraz bağlantı paragrafı), .github/workflows/task-scope.yml (bir node --test satırı)
- Ürün kodu (src/**) ve printer-sim.mjs değişmedi.

## Kırmızı
- printer-check.test.mjs, printer-check.mjs yazılmadan önce yazıldı ama o anda kırmızı çalıştırması kaydedilmedi. Dürüst not: kırmızı kanıtı yok; yeşil çalıştırmalar aşağıda.

## Yeşil
- green-printer-check-tests.txt: node --test, 12/12, exit 0.
- green-sim-tests-rerun.txt: printer-sim.test.mjs 22/22, exit 0 (bu görev sim'e dokunmadı; bağımlılık doğrulaması).

## Mutasyon
- mut-cover-bit-ignored.txt: n=2 kapak biti (0x04) yok sayıldı; cover-open testi kırıldı, exit 1; cmp ile geri alma identical.
- İlk denemede mutant yaşadı (çevrimdışı mesajındaki "kapak" kelimesi testi geçirdi); test ifadeleri "kapak açık" ile daraltıldı, sonra öldü. Bu düzeltme kanıtta yansıtıldı.

## Çalıştırma kanıtı (gerçek simülatöre karşı)
- sim-healthy-stdout.txt + run-healthy-simulator.txt: printer-check 127.0.0.1:9100 --drawer, ÖZET 4 GEÇTİ, 0 KALDI, çıkış 0.
- sim-paper-out-stdout.txt + run-paper-out-simulator.txt: --fault paper-out, durum KALDI ("kağıt bitti"; "yazıcı çevrimdışı"), ham değerler n=1: 0x1A, n=2: 0x32, çıkış 1.
- run-closed-port.txt: 127.0.0.1:1, bağlantı KALDI (ECONNREFUSED), çıkış 1.

## Ürünle çapraz doğrulama
- printer-check, ESC/POS bayt sabitlerini printer-sim.mjs'den alır; onlar escpos-fixtures.json ile PrinterLabFixtureTests (1212) tarafından ürüne sabitlenmiştir (init, ESC t 13, GS V B 3, ESC p 0 25 250, DLE EOT 1/2).
- Kod-düzeyi yinelenme riski: printer-check içindeki FORMAT (ESC E 1/0, GS ! 0x11 / 0x00) ürünün EscPosTicketFormatter'daki aynı baytlarıyla eşleşir ama fixture'da yoktur ve .NET testiyle sabitlenmemiştir. Ürün bu biçim komutlarını şu an göndermez; araç yalnızca yazıcının kabulünü sınar. Risk: formatter değişirse araç sessizce eski baytı sınar.

## Denetim bulgularının işlenmesi
- Ham değerler artık her zaman n=1..4 için yazılır.
- n=2 yanıtsızsa "temiz" denmez, KALDI ve "kağıt ve kapak bilgisi alınamadı" yazılır (test eklendi).
- Yanıt ESC/POS durum biçimine (bit 1 ve 4 set, bit 0 ve 7 clear) uymuyorsa KALDI (test eklendi).
- Test fişindeki ₺ satırı kaldırıldı (ürün ₺ göndermediği için ölçüm anlamsız); son satır 42 sütuna sığdırıldı.
- destroy() yerine end() kullanıldı.
- Belge: profil ilişkisi, Epson-only kod sayfası sınırı, Ascii küçük harf, 58 mm, IPv6, 5 sn/1 sn zaman farkı, yanıt yoksa davranış, ek "bana bildir" maddeleri eklendi.

## Bilinçli karar ve kalan riskler (kapsam dışı bırakıldı)
- Yanıtsız yazıcı KALDI sayılır ve çıkış kodu 1 olur (UYARI seviyesi eklenmedi); belgede açıkça yazıldı.
- Bixolon ve Star için sınama fişi ürünün numarasını (ESC t 37, ESC GS t 12) göndermez; yalnız Epson tablosu sınanır. Belgede sınır yazıldı; yeni profil seçeneği eklenmedi.
- n=3 ve n=4 yorumsuz (ham); kâğıt azalıyor (near-end) tespiti yok.
- Tek bağlantı reddi ve adımlar arası bekleme donanımda doğrulanacak; test yok.
- Epson DLE EOT bit anlamları ve ESC p pin 2 standardı cihazda doğrulanmadı.
- ₺ CP857'de yok: ürün "?" basar (ürün kusuru, düzeltilmedi).
