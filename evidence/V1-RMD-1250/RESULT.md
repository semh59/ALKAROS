# V1-RMD-1250 sonuç (V1-RMD-1246 yerine)

- Başlangıç commit'i (InProgress baseline): `fe179c759`.
- Kapsam: fark raporunda teorik tüketimi tek konuma bağlamak; belirlenemeyen kalemi kalem sayısıyla rapor dışı göstermek.

## Değişen dosyalar (9, hepsi Owned surface içinde; `allowlist-diff.txt`)

- `src/Modules/Reporting/MenuInventory/PostgresMenuInventoryReportingService.cs`
- `src/Modules/Reporting/MenuInventory/ReportingModels.cs`
- `tests/Modules/Reporting/MenuInventory/MenuInventoryReportingDatabaseTests.cs`
- `tests/Host/Experience/InventoryReporting/InventoryReportingHttpTests.cs`
- `src/Clients/PosTerminal/src/features/management-stock/models.ts`
- `src/Clients/PosTerminal/src/features/management-stock/StockSection.tsx`
- `src/Clients/PosTerminal/src/features/management-stock/StockSection.test.tsx`
- `src/Clients/PosTerminal/src/businessDayDefaults.test.tsx`
- `src/Clients/PosTerminal/src/strings.ts`

## Kurallar (kod)

- Teorik tüketim: varsayılan konum; yoksa tam bir sayılan konum. Tek konuma yazılır; satır çoğaltılmaz.
- Belirlenemeyen kalem (a) varsayılan konumu yok ve tam bir konumda sayılmıyor; (b) varsayılan konumunda sayım yok ve
  dönemde tüketim var. Kalem satırları rapor dışı; sayaç kalem sayısı, `@locId` filtresinden bağımsız.
- Sayaç ve satırlar tek `RepeatableRead` transaction'da.

## Kanıtlar

| Kontrol | Sonuç | Dosya |
|---|---|---|
| Kırmızı (MenuInventory, pre-fix) | 6 / 19 başarısız | `red.log` (önceki koşu: `red-run1-menuinventory.log`, 4/17) |
| Kırmızı (UI, hint anahtarı yokken) | 1 başarısız (yeni hint testi) | `red-ui-stock.log` |
| Yeşil MenuInventory (tümü) | 19 / 19, exit 0 | `green-menuinventory-final.log` |
| Yeşil Host InventoryReporting | 10 / 10, exit 0 | `green-host-reporting.log` |
| Yeşil UI (management-stock, businessDayDefaults) | 22 / 22, exit 0 | `green-ui-stock.log` |
| Client build gate (lint `--max-warnings=0`, tsc, vite build) | exit 0 | `client-build-gate.log` |
| Mutasyon M1 (join anahtarında konum yok) | 1 başarısız, kill | `mutation-M1.log` |
| Mutasyon M2 (konum filtresi sayılan CTE'de, sayaca bağlı) | 1 başarısız (filtreli test), kill; SQL hatası yok | `mutation-M2.log` |
| Mutasyon M3 (belirlenemeyen kalem ilk konuma yazılır) | 3 başarısız, kill | `mutation-M3.log` |
| Mutasyon M4 (sayaç satır sayar) | 5 başarısız, kill | `mutation-M4.log` |
| Her mutasyon sonrası geri alma | `cp` + `cmp` ile doğrulandı | - |
| Plan audit validate | 0 hata, 0 uyarı, exit 0 | `plan-audit-validate.log` |
| Consistency audit | clean, exit 0 | `consistency-audit.log` |
| Kapsam (allowlist) | 9 değişen dosya, ihlal 0 | `allowlist-diff.txt` |
| Diff | - | `diff.patch` |
| İnceleme | qa-veritabani PASS, qa-backend PASS (tur 2); tur 1 FAIL, bulgular düzeltildi | `REVIEWS.md` |

## Plan sapmaları (bilinçli)

- Tarih: rastgele iş günü `DateTime.UtcNow + random` yerine `MAX(business_date)+1` (ilk gün 2026-01-01).
  Sabit tarih kullanılmadı: `menu.daily_menus.business_date` UNIQUE ve tüm sınıf aynı veritabanını paylaştığı için
  sabit tarih çakışır. Sonuç çalıştırma zamanından bağımsız.
- Hint metni: plan metninden farklı ("konum" kelimesi, iki nedenin tam ifadesi, `etiket: n` deseni). Metin ve test
  güncel.
- Belirlenemeyen kalemin (a) kolu tüketimden bağımsız dışlanır (plan (a) maddesi ile uyumlu); plan In scope 2 "döngüde
  atlanır" yerine dışlama SQL'de yapıldı (sonuç aynı).
- Ek testler (plan listesinde yok): `ActualVsTheoreticalReportExcludesNullDefaultItemCountedAtSeveralLocationsWithoutUsage`,
  `ActualVsTheoreticalReportExcludesUncountedItemWithoutDefaultLocation`, tekrar eden tüketim kaydı, tek konumda sayaç
  farkı 0.
- `ReportingModels.cs` XML açıklaması ve `ActualVsTheoreticalReport` kaydı dışında bir tip (`ActualVsTheoreticalReportItem`
  açıklaması) düzeltildi; eski "her satıra aynen yazılır" ifadesi kaldırıldı. Kapsam dışı değil, plan dosyasında
  bu paragraf adıyla yazılmamıştı.
- Kırmızı: baseline servis + yalnız `ExcludedForAmbiguousLocationCount: 0` stub'ı (sözleşme ilk, düzeltme sonra). Tek
  konum testi bir "guard" testidir, kırmızı değildir (baseline'da da geçer).

## Kalan riskler ve doğrulanmayanlar

- Plandaki elle senaryo (kabul 5) çalıştırılmadı; tarayıcıda gözlem yapılmadı. Kapsam, HTTP sözleşmesi, DB ve UI testleriyle
  kapatıldı.
- `tests/Architecture/ApiConventions` ve `ModuleBoundaries` çalıştırılmadı: endpoint ve modül referansı değişmedi.
- Reversal-only belirsiz kalem için ayrı test yok (iptal edilmiş tüketim tek başına sayaca girmemeli; yalnız
  dolaylı olarak kapsanıyor).
- `counted_locations` CTE'si tüm sayım geçmişini tarıyor; performans ölçülmedi.
- Sayaç ve satır sorguları aynı `RepeatableRead` transaction'da; bu izolasyonu ölçen ayrı bir test yok.
- Kalan kapsam dışı (plan): üretim partisi konumu (`SourceLocationId`), NULL varsayılan konumun sipariş durdurması.
