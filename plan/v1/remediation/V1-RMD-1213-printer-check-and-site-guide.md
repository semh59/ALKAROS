# V1-RMD-1213 - Gerçek yazıcı sınama aracı ve kurulumcu belgesi

- Task ID: V1-RMD-1213
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Planned

## Goal

Gerçek fiş yazıcısı geldiğinde kurulumcunun ilk 5 dakikada neyin çalıştığını görmesini sağlar. `tools/printer-lab/printer-check.mjs` sırayla TCP bağlantısını, durum sorgusunu, Türkçe karakterli test fişini ve isteğe bağlı çekmece darbesini dener; her adımı Türkçe "GEÇTİ" veya "KALDI" ve "ne yapmalı" ile yazar. `docs/operations/yazici-test-ortami.md` kurulumcu için adım adım belgedir: simülatörle deneme, gerçek yazıcıda kurulum ve sorun giderme.

## Owned surface

- `evidence/V1-RMD-1213/**`
- `tools/printer-lab/printer-check.mjs`
- `tools/printer-lab/printer-check.test.mjs`
- `docs/operations/yazici-test-ortami.md`
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - docs/README.md (yalnız "İşletme ve kurtarma" bölümüne bir bağlantı satırı)
  - docs/qa/device-browser-test-plan.md (yalnız "Kasa çekmecesi" bölümünün başına çapraz bağlantı satırı)
  - .github/workflows/task-scope.yml (yalnız "Node contract tests" adımına `node --test tools/printer-lab/printer-check.test.mjs` satırı)

## In scope

1. `node tools/printer-lab/printer-check.mjs <host>:<port> [--drawer] [--profile ascii|cp857]` komutu. Sırayla:
   - [1/5] TCP bağlantısı: süre ölçülür (ms). Zaman aşımı 5 s. Başarısızsa "Adres/port yanlış ya da yazıcı kapalı" ipucu.
   - [2/5] Durum: DLE EOT 1..4 her biri için tek bayt yanıt beklenir (zaman aşımı 500 ms). n=1 bit 3 çevrimdışı; n=2 bit 2 kapak açık, bit 5 kağıt bitti, bit 6 hata. n=3 ve n=4 ham değer olarak yazılır, Türkçe yorum yapılmaz ("model kılavuzuna bakın"). Yanıt yoksa KALDI ve "ürün bu durumda çalışmaya devam eder, ama kağıt bilgisi alınamaz" notu.
   - [3/5] Test fişi (cp857 profili: ESC t 13 + CP857; ascii profili: ürünün Ascii yolu, yani sekiz Türkçe harf yerine ASCII karşılığı ve diğer karakterler `?`): ÇĞİÖŞÜ çğıöşü, `İ`/`ı` ayrım satırı, 42 sütunluk ölçek çizgisi, kalın (ESC E 1), çift yükseklik ve genişlik (GS ! 0x11), TL satırı `₺40,00`, sonra kesme (GS V B 3). Bu adım yalnız gönderimi doğrular; çıktının kâğıtta doğru olup olmadığı kurulumcu tarafından kontrol edilir ve "fişte şunu görmelisiniz" beklentisi yazılır. ₺ satırı için beklenen mevcut davranış, yazıcıda ₺ yoksa `?` görünmesidir ve bu bilinen üründür.
   - [4/5] Çekmece (yalnız `--drawer` ile): ESC p 0 25 250 gönderilir. GEÇTİ = gönderildi; çekmece açıldığını kurulumcu gözle doğrular. KALDI = gönderim hatası.
   - [5/5] Özet: "X GEÇTİ, Y KALDI"; hata varsa çıkış kodu 1, yoksa 0.
2. ESC/POS baytları yalnız `printer-sim.mjs` modülündeki `ESC_POS` sabitlerinden ve `encodeCp857`/`encodeAscii` fonksiyonlarından alınır; bu dosyada bayt kopyası yoktur. Ürünle eşitlik, V1-RMD-1212'nin `PrinterLabFixtureTests` testi ve `escpos-fixtures.json` ile sağlanır.
3. `printer-check.test.mjs`: `createPrinterSim` ile geçici portta simülatör açılır ve `printer-check` çocuk süreç olarak çalıştırılır. Doğrulanır: bağlantı, durum ve test fişi GEÇTİ; `--drawer` ile simülatörde "ÇEKMECE AÇILDI" olayı; `--fault paper-out` ile durum KALDI ve "kağıt" ipucu; kapalı port ile KALDI ve çıkış kodu 1.
4. Gerçek simülatör çıktısı `evidence/V1-RMD-1213/` altına kaydedilir.
5. `docs/operations/yazici-test-ortami.md` (Türkçe, kurulumcu için; her iddia koddan doğrulanır):
   1) Simülatörle bu bilgisayarda deneme; Docker'dan `host.docker.internal:9100` ve Windows güvenlik duvarı izni.
   2) Gerçek yazıcıda: IP'yi durum fişinden okuma; sabit IP veya DHCP rezervasyonu uyarısı; `printer-check` komutu; Yönetim > Ayarlar'da "Kasa yazıcısı adresi" alanına adres girme (koddan doğrulanan kabul şekli).
   3) Bilinen cihaz farkları: ürün yalnız `SelectTable` ile Epson için ESC t 13, Bixolon için ESC t 37, Star için ESC GS t 12 gönderir; ortam değişkeni `ALKAROS_PRINTER_PROFILE` (sunucu başlatılırken, arayüzde yok) ile seçilir; ₺ işaretinin bu tabloda olmadığı ve ürünün `?` bastığı; Xprinter ve diğer markalar için kod sayfası numarası belgelenmez, "sonucu bana bildir" tablosuna girer.
   4) Yalnız donanımda ölçülebilen maddeler için "sonucu bana bildir" tablosu: kağıt kesme, çekmece pini (2 veya 5) ve anahtar konumu, kod sayfası baskısı, ₺ ve `İ`/`ı` baskısı, durum yanıtı (n=1..4).
   5) Sorun giderme: ping yanıt verir ama port kapalı; çekmece açılmıyor (pin, anahtar, kablo); "Çekmece açılamadı" uyarısı; simülatör ile ürünün aynı adresi kullanması.
6. `docs/README.md` ve `docs/qa/device-browser-test-plan.md`'ye tek satırlık bağlantılar; belge `device-browser-test-plan.md` içindeki "Kasa çekmecesi" bölümünden bu belgeye çapraz bağlanır.
7. Mutasyon: `printer-check.mjs` içinde durum yorumunda kapak bitini (0x04) yok sayan bir mutant (cp yedeği, `cmp` ile geri alma) testte kırmızı olmalıdır.

## Out of scope

- Ürün kodu (`src/**`), ayar doğrulaması, çekmece mantığı, yazıcı profili seçimi; belgede yalnız mevcut davranış anlatılır.
- Gerçek yazıcı veya Docker yığını başlatma (donanım adımları "sonucu bana bildir" tablosunda kalır).
- Simülatör kodunun değiştirilmesi (V1-RMD-1212'nin sahipliğinde). Donanımda doğrulanamayanlar (kağıt kesme, çekmece pini, kod sayfası baskısı, ₺ baskısı, n=1..4 durum yanıtı) belgenin 4. maddesindeki "sonucu bana bildir" tablosunda kalır; bu görev bunları kapatmaz.
- Yeni bağımlılık, belge sitesi, PDF üretimi.

## Dependencies

- V1-RMD-1212

## Acceptance evidence

1. Kırmızı çıktı: `printer-check.test.mjs` uygulama yokken exit code 0 değildir.
2. Yeşil: `node --test tools/printer-lab/printer-check.test.mjs` exit code 0.
3. Gerçek çalıştırma kanıtı: simülatör `--port` ile açık, `node tools/printer-lab/printer-check.mjs 127.0.0.1:<port> --drawer` tam çıktısı ve çıkış kodu `evidence/V1-RMD-1213/` altında.
4. Mutant (kapak bitini yok sayan): testte kırmızı, `cmp` ile geri alma.
5. Belge bağlantıları: `docs/README.md` ve `device-browser-test-plan.md` bağlantıları belgeye çözülür (bağlantı hedefi var).
6. Allowlist diff kontrolü, plan-audit ve consistency-audit temiz.
7. İki bağımsız qa-* incelemesi (salt okunur), `evidence/V1-RMD-1213/REVIEWS.md`.

## Handoff

- None
