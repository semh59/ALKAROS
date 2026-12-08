# V1-RMD-1262 - Kayıt anında reddedilmiş çelişkili birim çifti dönüşüm kuralı sayılmaz (R9) ve V1-RMD-1260 turu 3 düzeltmesi bağımsız incelenir

- Task ID: V1-RMD-1262
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

V1-RMD-1260 çalışma zamanında çelişkili kayıtlı kuralları reddeder, ama reçete kaydı (`RecipeLifecycleService.HasConversionRule`)
hâlâ reddedilmiş çifti kural sayar. Sonuç: reçete, yalnız reddedilmiş bir kural ile kaydedilebilir ve çalışma zamanında satır atlanır.
Bu görev kayıt anındaki kontrolü düzeltir: reddedilmiş kayıtlı çift kural değildir; Türkçe `IngredientUnitRuleMissingException`
mesajı verilir.

Ayrıca V1-RMD-1260 turu 3 düzeltmeleri (`Convert` reddi iddiası, `ClearRefusal` çapraz yazım temizliği) yalnız yazar tarafından
kontrol edildi. Bağımsız inceleme (qa-backend, salt okunur) bu düzeltmeleri yeniden inceler; kabul edilen gerçek bulgu düzeltilir.

Kod kanıtı (`git grep`, 2026-12-08):

- `src/Modules/Recipes/Versioning/RecipeLifecycleService.cs:54-62` kayıtlı kuralları `rules.Any(...)` ile sayar; reddedilmiş
  çift ayrım yapmaz.
- Aynı yardımcı `EnsureUnitRulesAsync` (kayıt, kopya, etkinleştirme, kilit) ve `FindIngredientUnitGapsAsync` (boşluk listesi) için kullanılır.
- `IUnitConverter` yalnız `UnitConverter` tarafından uygulanır; test sahtesi yoktur.
- `RecipeVersionDatabaseTests` her test sınıfı için tek bir veritabanı kullanır ve kural satırları testler arasında kalır;
  reddedilen çift bu yüzden test içinde kendi benzersiz birim kodlarıyla kurulur.

## Owned surface

- `plan/v1/remediation/V1-RMD-1262-save-time-refused-unit-pairs-are-not-rules.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1262/**`
- Sınırlı ek — aşağıdaki yollar başka görevlerin sahipliğindedir (V11-RMD-002, V11-RCP-001); bu görev yalnız listelenen değişikliği yapar
(geri-tik olmadan):

  - src/BuildingBlocks/Measurements/IUnitConverter.cs (yeni `IsRefusedConversion` imzası)
  - src/BuildingBlocks/Measurements/UnitConverter.cs (`IsRefusedConversion` uygulaması; mevcut `IsRefused` yardımcısına devredilir)
  - src/Modules/Recipes/Versioning/RecipeLifecycleService.cs (yalnız `HasConversionRule` kayıtlı kural döngüsü)
  - tests/BuildingBlocks/Measurements/DimensionSafeUnitTests.cs (yalnız `IsRefusedConversion` testleri)
  - tests/Modules/Recipes/Versioning/RecipeVersionDatabaseTests.cs (yalnız reddedilmiş çiftle kayıt ve boşluk listesi testleri)

Migration, csproj, paket ve istemci dosyaları değişmez. Yeni dosya eklenmez.

## In scope

1. Kırmızı (düzeltme öncesi, `evidence/V1-RMD-1262/red-*.log`): test, `paket→adet` kayıtlı kuralını veritabanına yazar, aynı
   çifti `UnitConverter.RefuseStoredConversion` ile reddeder ve reçeteye `paket` malzemesi eklemeye çalışır. Beklenen:
   `IngredientUnitRuleMissingException`. Düzeltme öncesi kabul edilir (kırmızı).
2. `IUnitConverter.IsRefusedConversion(from, to)`: `IsRefused` için genel ve tek kaynaklı okuma. Özdeş yazım ve fiziksel çift
   reddedilmez (1260 kuralı); bu da `IsRefused` içinde korunur.
3. `RecipeLifecycleService.HasConversionRule`: kayıtlı kural yalnız `!_unitConverter.IsRefusedConversion(rule.FromUnitCode, rule.ToUnitCode)`
   ise sayılır. Kanonik yön ve iki yönlü eşleşme değişmez.
4. Yeşil: `DimensionSafeUnitTests`, `RecipeVersionDatabaseTests` (tümü), reddedilmiş çiftin `FindIngredientUnitGapsAsync` listesinde
   görünmesi testi. Mevcut `AddIngredientAcceptsCountUnitWithAnActiveConversionRule` yeşil kalır.
5. Mutasyon M1: `HasConversionRule` içinde reddetme kontrolü kaldırılır -> kırmızı; `cp` yedeği, `cmp` ile geri alma.
6. Bağımsız inceleme: qa-backend (salt okunur) V1-RMD-1260 commit `a14b8a1b9` içindeki `UnitConverter.cs` (`Convert`, `TryConvert`,
   `ClearRefusal`, `HasDefinedConversion`), `UnitConversionLoaderHostedService.cs` ve ilgili testleri inceler. PASS/FAIL ve
   dosya:satır bulguları `evidence/V1-RMD-1262/REVIEWS.md` içine yazılır. Gerçek bulgu düzeltilir, ikinci tur gerekiyorsa yapılır.
7. `RESULT.md`, `REVIEWS.md`, `allowlist-diff.txt`, `diff.patch`, `plan_audit_tool.py validate` ve `consistency_audit.py` temiz.

## Out of scope

- Yükleyici (`UnitConversionLoaderHostedService`) ve dönüşüm sözleşmesinin değişmesi.
- Veritabanındaki reddedilmiş satırların temizliği (yönetici işi).
- Stok ana verisi, sipariş ve 1259/1261 kapsamı.

## Dependencies

- V1-RMD-1260

## Acceptance evidence

1. Kırmızı: `evidence/V1-RMD-1262/red-*.log` (yeni test düzeltme öncesi başarısız).
2. Yeşil: `evidence/V1-RMD-1262/green-*.log` (Measurements ve Recipes Versioning, her proje ayrı süreçte).
3. M1 kırmızı; `cmp` ile geri alındı (`evidence/V1-RMD-1262/mutation-M1*.log`).
4. `REVIEWS.md` içinde qa-backend incelemesi ve bulguların sonucu.
5. Plan audit ve consistency audit temiz.

## Handoff

- V1-RMD-1261
