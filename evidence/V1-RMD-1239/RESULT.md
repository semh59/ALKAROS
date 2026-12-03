# V1-RMD-1239 sonucu

- Görev: fark raporunun (actual-vs-theoretical) kapanış sayımı yalnız dönem içinden alınır (F0272).
- Plan commit: `b1c20dd8e` (1238 ile birlikte). Baseline: `5d3707d53`.

## Doğrulama (F0272)

- Kod: `PostgresMenuInventoryReportingService.cs` kapanış LATERAL alt sorgusu `counted_at <= @to`, alt sınır yok. Dönem öncesi tek sayım açılış ve kapanış olur; dönem içi fiş ve üretim çıktısı sahte varyans üretir.
- Kırmızı test (düzeltme öncesi): dönem öncesi tek sayım (100), dönemde sayım yok; kalem `Items` içinde çıktı. Log: `red-menu.txt`, 1 başarısız, 4 başarılı.

## Değişiklik

- Kapanış alt sorgusuna `AND c.counted_at > @from` eklendi. Dönemde sayım yoksa kalem mevcut dışlama yoluna düşer.
- Yeni test: `ActualVsTheoreticalReportDoesNotUseAClosingCountTakenBeforeThePeriod`.

## Sonuçlar

- Yeşil: AvT filtresi 5/5 (`green-menu-avt.txt`); tüm `ALKAROS.Reporting.MenuInventory.Tests` 12/12 (`green-menu-full.txt`); Host `ALKAROS.Host.Experience.InventoryReporting.Tests` 10/10 (`green-host-inventoryreporting.txt`).
- Mutasyon: M1 (alt sınır kaldırıldı) 1 başarısız; cmp eşit geri alındı. M2 (`excluded++` kaldırıldı) 2 başarısız; cmp eşit geri alındı.
- Allowlist: değişen iki dosya ve `evidence/V1-RMD-1239/`.

## F0235 notu (menu sayacı sıralaması, 1238 ve 1239 ortak kayıt)

- Üretilemedi: consumer her durum olayında önce Reserved, sonra terminal uygular; Reserved insert idempotent. Mevcut `ADeliveryThatArrivesTwiceOrOutOfOrderChangesTheCountersOnce` ve iki ilgili test 3/3 yeşil koştu. Görev açılmadı.
- Artık kalan: projektörün doğrudan çağrısı sıra duyarlı (üretimde çağıran yok); rebuild'in eşzamanlı Apply ile yarışı doğrulanmadı.

## Artık kalanlar

- Dönemde birden çok sayım varsa en son sayım seçimi değişmedi (mevcut davranış).
- Açılış kuralı değişmedi.
