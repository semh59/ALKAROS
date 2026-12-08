# V1-RMD-1268 sonuç kanıtı

## Uygulanan
- `menu.daily_menu_counter_sales` tablosu (migration 237, down betiği, order.json ve PhaseBMax 237).
- Lokasyonsuz stok kalemli satış sayaca yazılır (`OrderStockConsumptionService`); lokasyonlu satır bu tabloya yazılmaz.
- İade (`ReturnAsync`) veya fire (`WasteRemainingAsync`) `OrderItemVoidEffects` içinde, mutfak durumuna göre uygulanır.
- Yeniden inşa, drift ve menü stok raporu (`PostgresMenuInventoryReportingService`) tablodaki satışları sayar.
- Sayaç olayları kaynak olarak sipariş kalemi kimliğini kullanır; tekrar teslim `ON CONFLICT` ile bir kez sayılır.

## Tasarım sapması (plan ile fark)
- Plan `IDailyMenuCounterSales` arayüzü ve DI kaydı öngörüyordu. Uygulama statik `PostgresDailyMenuCounterSales` sınıfıdır: tek uygulamalı arayüz kuralı ve CA1822/CA1859 analizörleri nedeniyle. Host'ta DI kaydı gerekmediği için `MenuModule.cs` ve üç Host endpoint dosyası değişmedi.
- Outbox zarfı Menu modülünde değil Host'ta yazılır (Menu, Messaging referansı taşımaz); Menu yalnız olay üretir.

## Migration (boş geçici veritabanı `rmd1268_mig_tmp`)
- İleri: `migrate-up.log`, çıkış kodu 0, 236 pozisyon uygulandı.
- Geri alma (`--rollback 237`): `migrate-down.log`, çıkış kodu 0; `menu.daily_menu_counter_sales` yok.

## Testler (`test-summary.txt`)
- Menu CounterProjection 39/39, TableDraft 151/151, Confirmation 40/40, VoidSent 41/41, NfcOrdering 31/31, OnlineOrdering 203/203, Billing (OrderCancellation filtresi) 24/24, Reporting MenuInventory 20/20, Host MigrationComposition manifest 18/18.

## Mutasyon (her biri geri alınıp bayt bayt karşılaştırıldı)
- M1 redelivery dedupe kaldırıldı: 1 başarısız (kills).
- M2 iade çağrısı kaldırıldı (Host void): 1 başarısız (kills).
- M3 yeniden inşa sayaç satışlarını yok sayar: 3 başarısız (kills).

## Dürüst notlar
- Kırmızı-önce koşusu yapılmadı: kod testlerden önce yazıldı. Testler kodu sonradan doğruluyor; bu bir süreç sapmasıdır.
- Host test veritabanında `210` (olay tipi kısıtı) eksikti; TableDraft, Confirmation, VoidSent, NfcOrdering, OnlineOrdering csproj'larına 210 fixture satırı eklendi.
- Bağımsız denetim: qa-backend (kritik/yüksek/orta yok; 4 düşük), qa-veritabani (orta: rapor testi eksikti, eklendi; düşük belge notları).
- Kalan kapsam dışı: stok eşlemesi hiç olmayan takipsiz ürün günlük menüde sayılmıyor; 237 öncesi lokasyonsuz satışlar geriye doldurulmadı; iptalden doğan porsiyon firesi rapor fire kolonuna girmiyor olabilir (doğrulanmadı).
