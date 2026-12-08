# V1-RMD-1260 sonuç kaydı

Kapsam: Türkçe birim eşanlamlıları (porsiyon, paket, koli) kanonik kodlara eşlenir; mevcut veritabanı kuralları ikinci yazımla saklanmışsa çelişki çalışma zamanında reddedilir. Plan: `plan/v1/remediation/V1-RMD-1260-turkish-unit-aliases-canonical-and-stored-conflicts.md`.

## Değişiklikler (liste: `allowlist-diff.txt`, 8 dosya; tam diff: `diff.patch`)

- `StandardUnits.CanonicalCodes`: porsiyon->portion, paket->pack, koli->box, adet->piece. Koli/paket->piece/adet kuralı yoktur.
- `UnitConverter`: reddedilen dönüşüm `Convert` ve `TryConvert` ile `HasDefinedConversion` içinde geçersizdir. `RefuseStoredConversion` yazım ve kanonik çifti reddeder; özdeş yazım (box->box) ve fiziksel çift (kg->g) reddedilmez.
- Düzeltme (`RegisterConversion`) aynı kanonik çiftin tüm reddedilmiş yazımlarını temizler (koli->piece reddi box->piece düzeltmesiyle açılır).
- `UnitConversionLoaderHostedService`: çelişkili satırlar (5910 loglanır) yükleme bittikten sonra reddedilir.
- Sipariş ve üretim tüketim kuralları: yeni eşanlamlılar kanonik karşılaştırmada kabul edilir (bkz. `consumer-audit.txt`).

## Tüketici etkisi (CTO kararı: sayısal değişim kabul)

Yazım eşanlamlısıyla saklanan kurallar artık kanonik karşılaştırmada geçerli. Örnek: koli->adet 12 kuralı reddedilir; kayıt koli->piece olarak çözülmezse 5 koli 60 yerine 5 olarak düşmez (ayrıntı `consumer-audit.txt`). Bu bir davranış değişikliğidir; yönetici raporunda belirtilmeli.

## Kalan riskler (residual)

- R9: kayıt anındaki `RecipeLifecycleService.HasConversionRule` reddi yok sayar. Reçeteye reddedilmiş bir çift kaydedilebilir; çalışma zamanında atlanır ve uyarı loglanır. Kapsam dışı (yüzeyde yok), ayrı görev.
- Reddedilmiş veritabanı satırları temizlenmez; düzeltme yönetici işidir. Migration yok.
- R4a/R4b/R5/R6/R7/R8 (V1-RMD-1258 kayıtlarından devir) açık.
- Düzeltme, reddedilen yazımı sadece yeniden başlatma olmadan temizler; test var (`ACorrectionUnderAnotherSpellingFreesTheRefusedSpellingsOfThatPair`).

## Test sonuçları (son kod, her proje ayrı süreçte)

- Measurements 63 (önceki 62 + yeni çapraz yazım testi).
- Host Recipes 28.
- StockEffects 16.
- Versioning 42.
- CostSnapshots 16.
- ApiConventions 17.
- Build: her proje 0.

## Mutasyonlar (son kod, her biri kırmızı ve `cmp` ile geri alındı)

- M6 (`ClearRefusal` reddedilmiş sözlükleri temizlemez): 3 kırmızı. `final5-M6.log`.
- M7 (kanonik çift temizliği kaldırılır): 2 kırmızı. `final5-M7.log`.
- M8 (özdeş/fiziksel çift atlaması kaldırılır): kırmızı. `final2-M8.log`.
- M9 (`Convert` reddi yok sayar): 2 kırmızı. `final4-M9.log`.
- M10 (çapraz yazım temizliği kaldırılır): 1 kırmızı. `final4-M10.log`.
- M1–M5: önceki turlarda kırmızı (`final3-M1..M6` kayıtları).

## Kanıt dosyaları

`evidence/V1-RMD-1260/`: kırmızı/yeşil günlükler, mutasyon günlükleri ve `restored-*.log`, `consumer-callers.txt`, `consumer-audit.txt`, `diff.patch`, `allowlist-diff.txt`, `REVIEWS.md`.
