# V1-RMD-1212 sonuç kanıtı

- Başlangıç commit'i (InProgress baseline): 8d6d8b7fb
- Kapsam: tools/printer-lab/printer-sim.mjs, printer-sim.test.mjs, escpos-fixtures.json, .gitignore; tests/Modules/Kitchen/PrintQueue/PrinterLabFixtureTests.cs (Sınırlı ek); .github/workflows/task-scope.yml (tek node --test satırı)
- Ürün kodu (src/**) değişmedi.

## Kırmızı
- intermediate-sim-ticket-fixture-empty.txt: uygulama vardı ama ticket fixture'ı henüz boştu; "fiş" testi kırmızı (MASA: T-05 bulunamadı). Uygulamasız gerçek kırmızı çalıştırması yapılmadı; dürüst not.
- .NET tarafında kırmızı kaydı yok.

## Yeşil
- green-sim-tests-final.txt: node --test, 22/22, exit 0.
- green-dotnet-fixture-tests.txt: dotnet test (--no-build, filtre PrinterLabFixtureTests|CashDrawerKickTests|TcpEscPosPrinterTransportTests), 30/30, exit 0. Build: -m:1 -p:UseSharedCompilation=false, exit 0.
- Ürün ₺ davranışı .NET'te doğrulandı: Epson ve Ascii profilinde "?" (0x3F).

## Mutasyon (cp yedeği, mutasyon, test, cmp ile geri alma)
- M1 kod sayfası (0x8D ı -> i): mut-M1-codepage.txt, kırıldı: 2 test, exit 1, cmp identical.
- M2 çekmek algısı (DRAWER olayı kapatıldı): mut-M2-drawer.txt, kırıldı: 2 test, exit 1, cmp identical.
- M3 kesme algısı (GS V 66 reddedildi): mut-M3-cut.txt, kırıldı: 3 test, exit 1, cmp identical.

## Çalıştırma kanıtı
- cli-run-stdout.txt, cli-run-events.log: printer-sim CLI (port 9100, http 9101), ürün fişi + çekmece + durum sorgusu gönderildi. Çıktı: Türkçe fiş metni (Çiğ köfte, MALİ DEĞERİ YOKTUR...), "KAĞIT KESİLDİ (GS V 66)", "ÇEKMECE AÇILDI (ESC p, pin 0, açık 50 ms, kapalı 500 ms)", durum yanıtı 0x12 (hex 12).
- Son değişiklikler: durum sayfası 127.0.0.1'e bağlandı, --host eklendi (varsayılan 0.0.0.0), ham kayıt testi içerik karşılaştırmasına çevrildi. Yeniden koşuldu: 22/22.

## Allowlist ve kapanış
- task_scope_tool: "All changes within scope" (ara kontrol). Son kapanış kontrolü Done commit öncesi tekrarlanacak.

## Bilinen açıklar / riskler (kapsam dışı bırakıldı)
- Simülatör DLE EOT n=3 ve n=4'e 0x12 döner; kâğıt azalıyor (near-end) davranışı test edilmiyor.
- Sessiz (yanıtsız) ve gecikmeli yanıt modu yok; ürünün 500 ms zaman aşımı dalı simülatörle denenmiyor.
- Tek bağlantı kısıtı simüle edilmiyor (gerçek yazıcılar çoklu bağlantıyı reddedebilir).
- .NET testi ürün soketinin fault altındaki davranışını (0x1A/0x20 yanıtı, "out of paper" mesajı) uçtan uca doğrulamıyor; yalnız baytları fixture ile karşılaştırıyor.
- CRLF: fixture Windows'ta üretildi; .NET karşılaştırması CR'yi iki taraftan siliyor. Fiş baytlarında CR'nin gerçek yazıcıda nasıl yorumlandığı donanımda doğrulanacak.
- ESC/POS bit anlamları (DLE EOT 1/2) Epson tanımından yazıldı, web/cihaz ile doğrulanmadı.
- Parser'da bazı komutlar test edilmedi (ESC GS t Star, GS V mod 0/1/48/49/65 dağılımı, parseArgs). Bilinmeyen komutların parametre baytları metne sızabilir (pratik risk düşük, ürün yalnız belgelenmiş komutları yollar).
- ₺ CP857'de yok: ürün "?" basar (V1 ürün kusuru, bu görevde düzeltilmedi).
