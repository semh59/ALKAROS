# V1-RMD-1226 sonuç

- Baseline: 11aa40c88 (InProgress). Değişen yollar: `src/Modules/Kitchen/PrintQueue/EscPosEncoding.cs` (ToPrintable), `src/Modules/Kitchen/PrintQueue/EscPosTicketFormatter.cs` (MASA dolgusu), `src/Host/Experience/KitchenOperations/KitchenOperationsStore.cs` (yorum ve istisna metni), `docs/operations/yazici-test-ortami.md` (satır 89), `tests/Modules/Kitchen/PrintQueue/EscPosTableLineTests.cs` (yeni), `evidence/V1-RMD-1226/**`, plan Status.
- Kırmızı (düzeltme öncesi): `red-table-line.txt` — 3/3 başarısız; MASA satırı kodlandıktan sonra 43 bayt (limit 42), TL metni yok.
- Düzeltme: `EscPosEncoding.ToPrintable` (₺→TL, Encode da bunu kullanır); MASA dolgusu basılan metne göre.
- Yeşil: `green-printqueue-classes.txt` — 88/88 (EscPosTableLineTests, PrinterLabFixtureTests, PrintQueueUnitTests, EscPosUserTextTests, TcpEscPosPrinterTransportTests, CashDrawerKickTests).
- Host yeşil: `green-host-kitchen-operations-http.txt` — KitchenOperationsHttpTests dahil ALKAROS.Host.Experience.KitchenOperations.Tests 92/92.
- Mutasyon M1 (dolgu ham uzunlukla, sonra TL): 2 kırmızı (`mutation-M1-raw-padding.txt`), cmp ile geri alındı.
- Mutasyon M2 (ToPrintable "T L" döndürür): 2 kırmızı, PrinterLabFixtureTests (1224 TL testi) dahil (`mutation-M2-lira-tl-split.txt`), cmp ile geri alındı.
- Belge taraması: `doc-scan.txt`; satır 89 düzeltildi, "?" iddiası kalmadı.
- Plan audit ve consistency audit: aşağıda, son çalıştırma.
- İncelemeler (`REVIEWS.md`): qa-dokuman-bagimlilik PASS; qa-test-kalitesi tur 1 FAIL (tam 42 testi eklendi), tur 2 PASS.

## Kabul edilen sapmalar ve kalan riskler
- Adres istisna metni İngilizce (AGENTS.md: exception English). İstemciye giden metin ApiErrorCatalog üzerinden Türkçe ("İstek doğrulanamadı."); plan gövdesindeki "Türkçe" ifadesi uygulanmadı, plan gövdesi başladıktan sonra değiştirilemez.
- Loopback/ad adres kuralını sınayan yeni test yok; kabul plan gereği Host testlerinin exit 0'ı.
- Yorum İngilizce yazıldı (AGENTS.md: kod English), plan metni Türkçe istemişti.
- Belge `docs/operations/yazici-test-ortami.md:66` "₺ davranışı bilinen bir üründür" eski cümlesi plan kapsamı dışında kaldı.
- İstasyon başlığı (satır 41) ve FIS NO (satır 47) ₺ içerirse ham uzunlukla hizalanır; plan yalnız MASA satırını istiyordu.
- Uzun masa adı taşması mevcut davranış (plan out-of-scope).
