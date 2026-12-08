# V1-RMD-1260 - Türkçe birim takma adları (porsiyon, paket, koli) kanonik İngilizce birimle eşleşir; mevcut çelişkili kayıtlı kurallar çalışma zamanında reddedilir

- Task ID: V1-RMD-1260
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

CTO kararı (2026-12-08): `StandardUnits` içindeki Türkçe takma adlar İngilizce karşılıklarıyla aynı birimdir. `porsiyon` = `portion`,
`paket` = `pack`, `koli` = `box` kanonik eşlemeleri kuralsız 1:1 çevrilir. Böylece `porsiyon` verimli bir reçete, `portion` ile açılmış
bir partiyi kural gerektirmeden tamamlar (V1-RMD-1258 sonrası görülen 409 `BATCH_UNIT_MISMATCH` gerilemesi kapanır).

`koli` ve `paket`, `piece`/`adet` ile eşleşmek için hâlâ açık kural ister (`koli` kanonik olarak `box`, `paket` kanonik olarak `pack`
kalır; `adet`→`piece` tek eşanlamlılıktır). Kanonik eşleme değiştiği için iki sonuç doğar ve bu görev ikisini de ele alır:

1. Kayıtlı kural ikinci yazımla saklanmışsa (örn. `koli`→`box` faktör 12), kanonik çifti özdeş hale gelir. Özdeş çiftte faktör 1
   dışı kural `RegisterConversion` tarafından reddedilir; yükleyici satırı atlar ve çalışma zamanı çifti 1:1 kabul ederdi. Bu sessiz
   yanlış tüketimdir. Düzeltme: yükleyici reddettiği her kayıtlı kuralın kanonik çiftini çalışma zamanında reddeder
   (`HasDefinedConversion` false). Sipariş atlar ve uyarı loglar; üretim ve maliyet reddeder.
2. İki farklı yazımın (`koli`→`piece` 12 ve `box`→`piece` 24) kanonik çakışması da aynı yolla reddedilir.

Mevcut `RecipeLifecycleService.HasConversionRule` ve `CanConvert` (Count çiftleri için 1:1 kabul) yeni takma adlardan etkilenmez:
kanonik eşitlik zaten kural gerektirmeyen yoldur ve Count çiftleri `TryConvert` içinde zaten 1:1'dir. Bu görev bu iddiayı test eder.

## Owned surface

- `plan/v1/remediation/V1-RMD-1260-turkish-unit-aliases-canonical-and-stored-conflicts.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1260/**`
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/BuildingBlocks/Measurements/StandardUnits.cs (`CanonicalCodes` eşlemesi: porsiyon, paket, koli; yalnız bu üç satır)
  - src/BuildingBlocks/Measurements/IUnitConverter.cs (yeni `RefuseStoredConversion` imzası; `HasStandardConversion` açıklaması)
  - src/BuildingBlocks/Measurements/UnitConverter.cs (yalnız `RefuseStoredConversion` uygulaması ve `HasDefinedConversion` reddi)
  - src/Host/Experience/Recipes/UnitConversionLoaderHostedService.cs (yalnız reddedilen satır için `RefuseStoredConversion` çağrısı)
  - tests/BuildingBlocks/Measurements/DimensionSafeUnitTests.cs (alias satırları, reddetme ve koli/paket/porsiyon testleri)
  - tests/Host/Experience/Recipes/UnitConversionLoaderRetryTests.cs (yalnız reddedilen kayıt testi)
  - tests/Modules/Production/StockEffects/ProductionStockEffectsDatabaseTests.cs (yalnız porsiyon verimli reçete ve portion partisi testi)
  - tests/Modules/Recipes/Versioning/RecipeVersionDatabaseTests.cs (yalnız koli/box ve porsiyon/portion kayıt testi)

Migration, csproj, lock dosyası ve paket değişmez. Yeni dosya eklenmez. Yeni DI kaydı, yeni endpoint, yeni istemci metni ve
ApiConventions allowlist değişikliği yoktur. Kapsam dışı dosya gerekirse yürütme durur ve yeni plan commit'i açılır.

## In scope

1. `StandardUnits.CanonicalCodes`: `porsiyon`→`portion`, `paket`→`pack`, `koli`→`box` eklenir. `adet`→`piece` korunur.
2. `HasDefinedConversion`: kanonik özdeş çift true (mevcut kural); koli/paket ile piece/adet arası kural gerektirmeye devam eder.
3. `RefuseStoredConversion(from, to)`: yükleyici bir kayıtlı satırı reddettiğinde o kanonik çift (iki yön) çalışma zamanında
   tanımsız sayılır. Refuse edilen çiftte `HasDefinedConversion` false döner, kural olsa bile.
4. `UnitConversionLoaderHostedService`: `ContradictoryUnitConversionException` veya `InvalidUnitConversionFactorException` yakalanan her satır
   için `RefuseStoredConversion` çağrılır (mevcut 5910 logu korunur).
5. Testler:
   a. Kırmızı: `("porsiyon","portion",true)`, `("paket","pack",true)`, `("koli","box",true)`; `("koli","adet",false)`, `("koli","piece",false)`,
      `("paket","piece",false)` kalır. Eski `false` beklentileri (porsiyon/portion, paket/pack, koli/box) kırmızı olarak düzeltilir.
   b. `Convert(1,"porsiyon","portion")==1`, `Convert(1,"koli","box")==1`.
   c. Refuse edilen özdeş kanonik çift (`koli`→`box` 12 ile reddedilmiş) `HasDefinedConversion` false.
   d. Yükleyici: `koli`→`box` 12 kayıtlı satırı reddedilir, `HasDefinedConversion("koli","box")` false, `box`→`koli` de false.
   e. Yükleyici: `koli`→`piece` 12 ile `box`→`piece` 24 çakışması: ikinci satır reddedilir ve çift refuse edilir.
   f. Üretim DB testi: yield `porsiyon`, parti birimi `portion` → tamamlanır, stok doğru düşer (409 yok).
   g. Kayıt DB testi: ingredient `koli` ve tracking `box` kuralsız kaydedilir (`HasConversionRule` true).
6. Mutasyon (en az 3, `cp` yedeği, geri alma, `cmp`): M1 `porsiyon` alias kaldırılır; M2 `koli`→`box` alias kaldırılır; M3 `koli` `piece` ile
   eşlenir (koli/adet kuralsız sızıntı); M4 `RefuseStoredConversion` etkisiz bırakılır.
7. Tüketici denetimi (kanıt `evidence/V1-RMD-1260/consumer-audit.txt`): `HasDefinedConversion`, `HasStandardConversion`, `Convert`, `CanConvert`,
   `TryConvert` çağrıları ve `RecipeLifecycleService` kanonik karşılaştırması. Her biri için etki ve test referansı.
8. Kanıt: `evidence/V1-RMD-1260/` altında kırmızı, yeşil, mutasyon, diff, allowlist, consumer-audit, plan-audit ve consistency-audit
   çıktıları; `RESULT.md`, `REVIEWS.md`. İncelemeler: `qa-backend` ve `qa-test-kalitesi` (salt okunur, iki inceleme).

## Out of scope

- Veritabanı satırlarının temizlenmesi veya değiştirilmesi (migration yok). Reddedilen satırlar loglanır; düzeltme yönetici işi.
- Stok, fire, sayım ve satın alma yollarındaki `CanConvert` 1:1 kabulü (V1-RMD-1258 residual R4b, değişmez).
- Kayıtlı kuralların tekilleştirilmesi (R4a) ve açılış sırası; reddetme bunun yerine güvenli yanıttır.
- Trendyol Go intake ve istemci birim metinleri.

## Dependencies

- V1-RMD-1258

## Acceptance evidence

1. Kırmızı: yeni ve değişen testler düzeltme öncesi başarısız (`evidence/V1-RMD-1260/red-*.log`).
2. Yeşil: Measurements, StockEffects, Versioning, Host Recipes (loader testleri dahil), arch testleri exit 0 (`evidence/V1-RMD-1260/green-*.log`).
3. M1-M4 kırmızı; `cp` yedeği ve `cmp` ile geri alındı (`evidence/V1-RMD-1260/mutation-*.log`).
4. `consumer-audit.txt`; allowlist diff; `plan_audit_tool.py validate` ve `consistency_audit.py` temiz; `REVIEWS.md` içinde iki inceleme PASS.

## Handoff

- V1-RMD-1259
