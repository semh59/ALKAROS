# V1-RMD-1258 sonuç kaydı

Kapsam: V1-RMD-1256 yerine geçer (plan commit `2cb527bf0`, baseline `9fff8b10e`). Kod `git stash` (V1-RMD-1256) içinden uygulandı, sonra iki inceleme turu ve CTO kararları (özdeş birim, üretim Türkçe mesajı) ile genişletildi.

## Değişiklikler (liste: `allowlist-diff.txt`, 17 dosya; tam diff: `diff.patch`)

- `StandardUnits.Canonical`: tek kanonik anahtar; `UnitConverter.Normalize` bunu çağırır.
- `UnitConverter.Convert`: aynı birim (bilinen ya da bilinmeyen) birim aramasından önce miktarı aynen döndürür.
- `UnitConverter.HasDefinedConversion`: aynı birim -> true; kayıtlı kural (iki yön, bilinmeyen birim dahil) -> true; diğer durumda iki birim de bilinen ve standart dönüşüm var.
- `RecipeLifecycleService.HasConversionRule` ve gap listesi: kanonik karşılaştırma (eşanlamlı kuralı kayıt anında görür).
- Üretim: `ProductionUnitRuleMissingException` (Türkçe mesaj, HTTP 422 `UNIT_RULE_MISSING`); eski genel istisna yalnız diğer doğrulama hataları için kaldı; ölü iki parametreli kurucu kaldırıldı.
- Sipariş teorik tüketimi: kuralsız malzeme atlanır, uyarı loglanır (EventId 5912).
- Maliyet anlık görüntüsü: mevcut `StockUnitRuleMissingException` (422) korundu.

## Test sonuçları (son koşu, her proje ayrı süreçte)

- Measurements 48, StockEffects 15, Versioning 41, CostSnapshots 16, Host.Errors 237.
- TableDraft: A-F 59, G-R 14, S-Z 21 (üç ayrı ad grubu).
- Host Recipes 24, Confirmation 40, Host Production 4.
- ApiConventions 17, ModuleBoundaries 31.
- Migrate: boş geçici veritabanı, adı `migrate-database-name.txt` içinde (silinmedi), 235/235 uygulandı, exit 0 (şema değişmedi, son koşu `green-migrate.log`).
- Kırmızı kanıt: `red-*.log` (ilk sürüm), `round4-red-*`, `round5-red-unknown-rule.log` (bilinmeyen birim kuralı; düzeltmeden önce kırmızı).

## Mutasyonlar (son kod üzerinde, her biri kırmızı; `cp` ile geri alındı, `cmp` ile doğrulandı)

- M1 üretim ingredient kural kontrolü: 1 kırmızı (`final2-M1.log`).
- M2 sipariş teorik tüketim kural kontrolü: 1 kırmızı (`final2-M2.log`).
- M3 maliyet anlık görüntüsü kural kontrolü: 1 kırmızı (`final2-M3.log`).
- M4 `adet->piece` eşanlamlılığı silindi: 2 kırmızı (`final2-M4.log`).
- M5 `koli` eşanlamlı yapıldı: 9 kırmızı (`final2-M5.log`).
- M6 `HasConversionRule` ham karşılaştırma: 3 kırmızı (`final2-M6.log`).
- Geri alma: `final2-restored-M*.log`.
- M7 (sipariş uyarı logunun kaldırılması) çalıştırılmadı; uyarı metni ve sayısı assert ediliyor, ama mutasyon kanıtı yok.

## Denetim kapıları

- Allowlist: 17 dosya; hepsi Owned surface içinde (ek olarak `evidence/V1-RMD-1255`, `1256`, `1258`).
- Scope notu: üretim 422 kolu (`ApiErrorCatalog` ProductionManagement) ve `Exceptions.cs` yeni sınıfı, plan metnindeki "yalnız" sınırının ötesinde; CTO/koordinatör talebiyle eklendi. Plan metni (yalnız Status/Assignee) güncellenmedi; koordinatör onayı gerekir.
- İnceleme turları: `REVIEWS.md`.
- plan-audit ve consistency-audit: aşağıda.

## Residual (kapsam dışı, ayrı görev)

- R4a: DB'de aynı kanonik çiftin iki yazımıyla kayıtlı satırlar: açılışta hangisinin yükleneceği sıraya bağlı; ikinci satır reddedilir.
- R4b: `InventoryAdjustmentService`, `StockMovementService`, `WasteRecordingService`, `IPurchasingService`: `CanConvert` Count çiftlerinde 1:1 kabul (eşanlamlı dahil); yalnız incelendi, değişmedi.
- R5: `RecipeCatalogMappingEndpoints.cs` çelişkili dönüşüm kaydı (`ContradictoryUnitConversionException`) 422 yerine 500 döndürür; yüzey dışı, önceden var.
- R6: `ProductionStockEffectService.cs` ~600 satırındaki ham birim karşılaştırması gereksiz (sonucu bozmuyor); yüzey içi ama değişiklik gerekmedi.
- R7: kayıt anında bilinmeyen birimli kuralın DB test'i yok; çalışma zamanı kuralı birim testiyle kapsanır.
- R8: üretim çıktısı parti biriminde bakiyeye ekleniyor (takip birimine çevrilmeden), önceden var; ayrı görev.
