# V1-RMD-1275 sonucu

Başlangıç commit'i (InProgress): `6a998cd41`. Plan commit'i: `466dcee2c` (V1-RMD-1275 ve V1-RMD-1276 Planned).

## Değişen yollar

- `src/Modules/Purchasing/OrdersAndReceipts/IPurchasingService.cs` (Sınırlı ek, V1-RMD-239): mal kabul stok etkisinde `CanConvert` -> `HasDefinedConversion`.
- `src/Modules/Inventory/MovementLedger/StockMovementService.cs` (Sınırlı ek, V11-RMD-002): aynı değişiklik.
- `src/Modules/Inventory/ManualAdjustments/InventoryAdjustmentService.cs` (Sınırlı ek, V1-RMD-125): aynı değişiklik.
- `src/Modules/Inventory/WasteRecording/WasteRecordingService.cs` (Sınırlı ek, V1-RMD-125): kamu yolu `HasDefinedConversion`; iptal kaynaklı `inCallerTransaction` yolu `CanConvert` ile kalır.
- `src/Host/Composition/Errors/ApiErrorCatalog.cs` (Sınırlı ek): `Default` içine `IncompatibleUnitDimensionException` -> 422 `UNIT_RULE_MISSING`; ortak mesaj sabiti `UnitRuleMissingMessage`.
- `src/Host/Experience/Inventory/StockMasterEndpoints.cs` (Sınırlı ek, V1-RMD-274): fire haritasında `IncompatibleWasteUnitException` -> 422 `UNIT_RULE_MISSING`.
- Testler: `tests/Modules/Inventory/MovementLedger/StockMovementDomainTests.cs`, `tests/Modules/Inventory/ManualAdjustments/ManualAdjustmentDomainTests.cs`, `tests/Modules/Inventory/WasteRecording/WasteRecordingDomainTests.cs`, `tests/Host/Experience/Purchasing/PurchasingManagementHttpTests.cs`, `tests/Host/Errors/ApiErrorCatalogTests.cs` (Sınırlı ek).

## Kırmızı (düzeltme öncesi), `red/`

| Proje | Sonuç | Exit |
|---|---|---|
| ALKAROS.Inventory.MovementLedger.Tests | 1 başarısız / 19 başarılı (kuralsız koli kabul ediliyordu) | 1 |
| ALKAROS.Inventory.ManualAdjustments.Tests | 1 başarısız / 11 | 1 |
| ALKAROS.Inventory.WasteRecording.Tests | 1 başarısız / 12 | 1 |
| ALKAROS.Host.Errors.Tests | 1 başarısız / 237 (eşleme satırı) | 1 |
| ALKAROS.Host.Experience.Purchasing.Tests | 1 başarısız / 4 (mal kabul 201 döndü, 422 bekleniyordu) | 1 |

## Yeşil (düzeltme sonrası), `green/`

| Proje | Sonuç | Exit |
|---|---|---|
| ALKAROS.Inventory.MovementLedger.Tests | 20/20 | 0 |
| ALKAROS.Inventory.ManualAdjustments.Tests | 12/12 | 0 |
| ALKAROS.Inventory.WasteRecording.Tests | 13/13 | 0 |
| ALKAROS.Host.Errors.Tests | 238/238 | 0 |
| ALKAROS.Host.Experience.Purchasing.Tests | 5/5 | 0 |
| ALKAROS.Host.Experience.Billing.Tests (iade, iptal regresyonu) | 423/423 | 0 |

## Mutasyon, `mutation/`

- M1 (mal kabul `HasDefinedConversion` -> `CanConvert`): `mutation/m1/test.log`, purchasing 1 başarısız / 4, exit 1. Geri alma `mutation/m1-restore.txt`: cmp OK.
- M2 (fire kamu yolu `HasDefinedConversion` -> `CanConvert`): `mutation/m2/test.log`, waste 1 başarısız / 12, exit 1. Geri alma `mutation/m2-restore.txt`: cmp OK.

## Açık kalanlar

- İptal kaynaklı fire (`PortionCancellationDecisionService` -> `WasteRecordingService` iç işlem dalı) kuralsız birimde hâlâ 1:1 yazar. Bu, "iptal asla başarısız olmasın" kısıtının bedelidir; ayrı karar gerekir.
- Açılışta kural yükleyici veritabanı hatasıyla başarısız olursa, yeniden deneme başarılı olana dek kuralı olan koli girişi de reddedilir (güvenli taraf; sessiz 1:1 yoktur).
- Ekran tarafı: mal kabul ve fire ekranları takip birimini gönderdiği için koli girişi ekrandan oluşmuyor; senaryo API ile doğrulandı (`qa-uctan-uca-akis`). İstemci 422 mesajını sunucudan olduğu gibi gösteriyor, istemci değişikliği gerekmedi.
- Satın alma yolunda tanınmayan birim `UnknownUnitException` ile 500 dönebilir (önceden var, ayrı görev).
