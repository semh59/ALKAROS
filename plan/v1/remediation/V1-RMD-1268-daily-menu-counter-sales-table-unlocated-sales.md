# V1-RMD-1268 - Lokasyonsuz stok kalemli satış menu.daily_menu_counter_sales tablosuyla sayaca girer; iptal geri alır, yeniden teslim bir kez sayar, yeniden inşa ve raporlar bu satışları korur (V1-RMD-1266 yerine, CTO onaylı)

- Task ID: V1-RMD-1268
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

CTO onayı: `menu.daily_menu_counter_sales` tablosu (katkı migration'ı, geri alma betiğiyle, manifest kaydıyla). Yalnız reservasyonsuz (lokasyonsuz stok kalemli) günlük menü satışları bu tabloya yazılır; lokasyonlu satış mevcut reservasyon yoluyla bir kez sayılır ve bu tabloya yazılmaz. Sayaç olayları mevcut sayaç olay tipleriyle (`PortionStatusChanged`, `PortionAdjusted`) kaynak olarak sipariş kalemi kimliğini kullanır; uygulanan-olay tekilliği yeniden teslimi bir kez sayar. İptal veya mutfak başladıktan sonra iptal, adjustment olayıyla (iade veya fire) sayacı geri alır. Yeniden inşa ve drift kontrolü ile menü stok raporu bu tablodan da kaynak alır.

Yazma sahipliği: tablo `menu` şemasında olduğundan yazım yalnız Menu modülünde (`IDailyMenuCounterSales`) yapılır; Host yalnız bu servisi çağırır.

## Owned surface

- `plan/v1/remediation/V1-RMD-1268-daily-menu-counter-sales-table-unlocated-sales.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1268/**`
- `database/migrations/V1/V1-RMD-1268/237-daily-menu-counter-sales.up.sql` (yeni)
- `database/migrations/V1/V1-RMD-1268/237-daily-menu-counter-sales.down.sql` (yeni)
- Sınırlı ek — aşağıdaki yollar başka görevlerin (Done veya ilgili) sahipliğindedir; bu görev yalnız listelenen değişikliği yapar
(geri-tik olmadan):

  - database/MigrationComposition/order.json (yalnız 237 girdisi ve phaseBRange.max)
  - src/Host/Composition/Migrations/MigrationManifest.cs (yalnız PhaseBMax)
  - src/Modules/Menu/CounterProjection/DailyMenuCounterSales.cs (yeni: `IDailyMenuCounterSales` ve `PostgresDailyMenuCounterSales`; V11-MNU-002 dizininde yeni dosya)
  - src/Modules/Menu/MenuModule.cs (yalnız `IDailyMenuCounterSales` DI kaydı)
  - src/Modules/Menu/CounterProjection/PostgresDailyMenuCounterProjector.cs (yalnız yeniden inşa ve drift SQL'lerine sayaç satışlarını ekleme)
  - src/Modules/Reporting/MenuInventory/PostgresMenuInventoryReportingService.cs (yalnız menü stok raporunun tüketim ve fire alt sorgularına sayaç satışlarını ekleme)
  - src/Host/Experience/Orders/OrderStockConsumption/OrderStockConsumptionService.cs (yalnız lokasyonsuz kalemli ürün için sayaç satışı yazma; kurucuya `IDailyMenuCounterSales`)
  - src/Host/Experience/Orders/OrderItemVoidEffects.cs (yalnız iade veya fire sırasında sayaç satışını geri alma; kurucuya `IDailyMenuCounterSales`)
  - tests/Host/MigrationComposition/Manifest/ManifestTests.cs (yalnız 237 kimliği ve PhaseBMax beklentisi)
  - tests/Modules/Menu/CounterProjection/DailyMenuCounterProjectionDatabaseTests.cs (yalnız 237 migration uygulaması ve sayaç satışı testleri)
  - tests/Modules/Reporting/MenuInventory/MenuInventoryReportingDatabaseTests.cs (yalnız 237 migration uygulaması)
  - tests/Modules/Menu/CounterProjection/ALKAROS.Menu.CounterProjection.Tests.csproj (yalnız 237 fixture satırı)
  - tests/Host/Experience/NfcOrdering/ALKAROS.Host.Experience.NfcOrdering.Tests.csproj (yalnız 237 fixture satırı)
  - tests/Host/Experience/OnlineOrdering/ALKAROS.Host.Experience.OnlineOrdering.Tests.csproj (yalnız 237 fixture satırı)
  - tests/Host/Experience/Orders/Confirmation/ALKAROS.Host.Experience.Orders.Confirmation.Tests.csproj (yalnız 237 fixture satırı)
  - tests/Host/Experience/Orders/TableDraft/ALKAROS.Host.Experience.Orders.TableDraft.Tests.csproj (yalnız 237 fixture satırı)
  - tests/Host/Experience/Orders/VoidSent/ALKAROS.Host.Experience.Orders.VoidSent.Tests.csproj (yalnız 237 fixture satırı)
  - tests/Host/Experience/Orders/TableDraft/OrderManagementTableDraftHttpTests.cs (yalnız lokasyonlu ve lokasyonsuz satışın tek sayımı testleri)
  - tests/Host/Experience/Billing/OrderCancellationHttpTests.cs (yalnız `OrderItemVoidEffects` kurucu çağrısı)
  - tests/Host/Experience/Orders/Confirmation/QrOrderExpiryHostedServiceTests.cs (yalnız `OrderStockConsumptionService` kurucu çağrısı)
  - docs/data/migration-dependency-graph.md (yalnız yeni tablonun bir satırı)

## Dependencies

- V1-RMD-1263

## Acceptance evidence

- Lokasyonsuz kalemli satış sayaca bir kez girer; stok düşülmez (test).
- Aynı sipariş kalemi yeniden teslim edilirse sayaç bir kez artar (test).
- İade (stok geri yüklendi) sayacı geri alır; mutfak başlamışsa fire olur (test).
- Yeniden inşa sayaç satışlarını korur ve sayaçlar değişmez (test).
- Lokasyonlu kalemli satış menü sayacında bir kez sayılır ve tabloya satır yazılmaz (test).
- Migration boş geçici veritabanında `ALKAROS.Host --order-manifest ... --migrations-dir ... --db-url ...` ile çıkış kodu 0 ile uygulanır; geri alma betiği de çalışır (kanıt).
- Kanıt `evidence/V1-RMD-1268/**` altında tutulur.

## Handoff

- None
