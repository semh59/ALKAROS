# V1-RMD-1275 - Stok yazan yollar tanımsız birim dönüşümünü reddeder (F0191)

- Task ID: V1-RMD-1275
- Status: InProgress
- Assignee: claude-code-session_019vXeYXaBqRzc452EPJbuxS
- Work type: remediation
- Surface state: Existing

## Goal

Mal kabul (`PurchasingService` satır stok etkisi), stok hareketi, manuel düzeltme ve fire kaydı, stok miktarını
birimden takip birimine çevirirken `IUnitConverter.CanConvert` kullanıyor. `CanConvert` iki farklı Count birimini
(örn. koli ile adet) kural yokken 1:1 kabul ediyor; 1 koli girişi 1 adet olarak stoğa ve birim maliyete yazılıyor
(F0191). Bu görev dört yazma yolunu `IUnitConverter.HasDefinedConversion` ile değiştirir: kural yoksa kayıt
reddedilir, kural varsa (operatörün tanımladığı kural, eşanlamlı birim, aynı boyut) çalışır. Sipariş tüketimi ve
iptal kaynaklı fire kaydı başarısız olmaz.

## Owned surface

- `plan/v1/remediation/V1-RMD-1275-stock-write-paths-refuse-count-unit-without-rule.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1275/**`
- Sınırlı ek — aşağıdaki yollar başka görevlerin sahipliğindedir; bu görev yalnız listelenen değişikliği yapar (geri-tik olmadan):

  - tests/Modules/Inventory/MovementLedger/StockMovementDomainTests.cs (V11-INV-001 sahipliğinde; yalnız kuralsız ve kurallı koli hareketi testleri)
  - tests/Host/Experience/Purchasing/PurchasingManagementHttpTests.cs (V1-RMD-132 sahipliğinde; yalnız kuralsız ve kurallı koli mal kabul testleri)

  - src/Modules/Purchasing/OrdersAndReceipts/IPurchasingService.cs (V1-RMD-239, V1-RMD-775 sahipliğinde; yalnız satır stok etkisindeki `CanConvert` kontrolü)
  - src/Modules/Inventory/MovementLedger/StockMovementService.cs (V11-RMD-002, V1-RMD-1258 sahipliğinde; yalnız birim kontrolü)
  - src/Modules/Inventory/ManualAdjustments/InventoryAdjustmentService.cs (V1-RMD-125 sahipliğinde; yalnız birim kontrolü)
  - src/Modules/Inventory/WasteRecording/WasteRecordingService.cs (V1-RMD-125, V11-RMD-002 sahipliğinde; yalnız birim kontrolü, iptal yolu `inCallerTransaction` için `CanConvert` korunur)
  - src/Host/Composition/Errors/ApiErrorCatalog.cs (V1-RMD-1258 ve birçok görev sahipliğinde; yalnız `Default` içine `IncompatibleUnitDimensionException` kolu ve ortak Türkçe mesaj sabiti)
  - src/Host/Experience/Inventory/StockMasterEndpoints.cs (V1-RMD-274 sahipliğinde; yalnız `IncompatibleWasteUnitException` kolunun 422 `UNIT_RULE_MISSING` olması)
  - tests/Modules/Inventory/ManualAdjustments/ManualAdjustmentDomainTests.cs (V1-RMD-320 sahipliğinde; yalnız kural eksik ve kural tanımlı düzeltme testleri)
  - tests/Modules/Inventory/WasteRecording/WasteRecordingDomainTests.cs (V1-RMD-320 sahipliğinde; yalnız kural eksik ve kural tanımlı fire testleri)
  - tests/Host/Errors/ApiErrorCatalogTests.cs (V1-RMD-1134, V1-RMD-431 ve diğer sahiplerde; yalnız yeni kolların satırları)

## In scope

1. Kırmızı testler (düzeltme öncesi): dört yazma yolunda kuralsız koli girişi reddedilmeli (mal kabul için 422
   `UNIT_RULE_MISSING`, stok satırı ve bakiye yazılmamalı); kuralı olan koli girişi kabul edilmeli ve miktar
   kural ile çevrilmeli; eşanlamlı birim (adet-piece) ve aynı birim kuralsız geçmeli.
2. Düzeltme: dört yolda `CanConvert` → `HasDefinedConversion`. Fire kaydının iptal yolu (`inCallerTransaction`)
   `CanConvert` ile kalır; sipariş tüketimi ve iade yolları değişmez.
3. Mesaj: `IncompatibleUnitDimensionException` için Türkçe 422 `UNIT_RULE_MISSING` (Reçeteler ekranındaki
   "Birim dönüşümleri" bölümünü işaret eden tek sabit metin); fire kolu aynı sabiti kullanır.
4. Kural kaynağı: operatör kuralı `POST /api/v1/management/recipes/unit-conversions` ile tanımlar, aynı paylaşılan
   `IUnitConverter` singleton'una yazar; açılışta `UnitConversionLoaderHostedService` kayıtlı kuralları yükler.
   Yeni kural kopyası veya ikinci kayıt yoktur.
5. Kanıt: `evidence/V1-RMD-1275/` altında kırmızı, yeşil, iki mutasyon (cp, geri alma, cmp), `RESULT.md` ve
   `REVIEWS.md` (`qa-backend`, `qa-uctan-uca-akis`, salt okunur).

## Out of scope

- Sipariş tüketimi (`OrderStockConsumptionService`), reçete maliyeti, üretim ve reçete kayıt kuralı değişmez.
- İptal kaynaklı fire kaydı (`PortionCancellationDecisionService`) bu görevde reddetmez; kuralsız birim orada
  1:1 kalır. Bu bilinen kalan risktir ve ayrı bir kararla kapatılır.
- Yeni DI kaydı, yeni endpoint, yeni istemci metni, migration ve paket değişikliği yoktur.
- `IUnitConverter`, `UnitConverter` ve `StandardUnits` değişmez.

## Dependencies

- V1-RMD-1258

## Acceptance evidence

- Kırmızı testler (düzeltmeden önce, gerçek exit code) `evidence/V1-RMD-1275/red/`.
- Yeşil: `ALKAROS.Inventory.MovementLedger.Tests`, `ALKAROS.Inventory.ManualAdjustments.Tests`,
  `ALKAROS.Inventory.WasteRecording.Tests`, `ALKAROS.Host.Experience.Purchasing.Tests`, `ALKAROS.Host.Errors.Tests`
  exit 0 ile `evidence/V1-RMD-1275/green/`.
- Regresyon: `ALKAROS.Host.Experience.Billing.Tests` (iade ve iptal) exit 0.
- İki mutasyon ve `cmp` çıktıları `evidence/V1-RMD-1275/mutation/`.
- `python tools/plan-audit/plan_audit_tool.py validate` çıktısı, "Validation errors" satırı dahil, `evidence/V1-RMD-1275/`.
- `python tools/task-scope/task_scope_tool.py --task-id V1-RMD-1275 --diff-base <InProgress commit>` exit 0.
- Semih için senaryo: Reçeteler ekranında "koli" → "adet" kuralı tanımlanmadan bir mal kabulde 1 koli girilir;
  sistem reddeder, stok değişmez. Kural tanımlandıktan sonra aynı giriş 12 adet olarak işlenir.

## Handoff

- None
