# V1-RMD-1262 sonuç kaydı

Kapsam: kayıt anında (`RecipeLifecycleService.HasConversionRule`) reddedilmiş çelişkili kayıtlı birim çifti dönüşüm kuralı sayılmaz (R9); V1-RMD-1260 üçüncü tur düzeltmelerinin bağımsız incelemesi. Plan: `plan/v1/remediation/V1-RMD-1262-save-time-refused-unit-pairs-are-not-rules.md`.

## Değişiklikler (liste: `allowlist-diff.txt`, 5 dosya; tam diff: `diff.patch`)

- `IUnitConverter.IsRefusedConversion(from, to)` ve uygulaması (`UnitConverter`): mevcut `IsRefused` yardımcısının genel hali. Yazım ve kanonik çift kontrolü aynıdır.
- `RecipeLifecycleService.HasConversionRule`: kayıtlı kural yalnız reddedilmemişse sayılır. Kayıt, kopya, etkinleştirme, kilit ve boşluk listesi aynı yardımcıyı kullandığı için hepsi tutarlı davranır.
- Testler: DB testleri (R9 red-green), `IsRefusedConversion` ve düzeltme yönü testleri (inceleme bulgusu için).

## Test sonuçları (son kod, her proje ayrı süreçte)

- Recipes Versioning: 44 yeşil (red2: 2 yeni test kırmızı, 42 yeşil).
- Measurements: 68 yeşil (önceki 62 + 1260 turu 3 testi + bu görevin 5 testi).
- Kırmızı kayıtları: `red-versioning.log` (ilk deneme; mevcut bir testle aynı birim çiftini paylaştığı için düzeltildi), `red2-versioning.log` (son red).

## Mutasyonlar (son koddan sonra, her biri kırmızı ve `cmp` ile geri alındı)

- M1 (`HasConversionRule` reddetme kontrolü kaldırılır): Versioning 2 kırmızı. `mutation-M1.log`, `restored-M1.log`.
- M2 (`ClearRefusal` içinde ters yazım temizliği kaldırılır): yeşil kaldı. Eşdeğer mutant: aynı kayıt kanonik çift döngüsü tarafından zaten temizleniyor (`UnitConverter.cs` ClearRefusal). Davranış değişmediği için test gerekmez. `mutation-M2.log`.
- M3 (kanonik temizlikte ters yön koşulu kaldırılır): Measurements 1 kırmızı. `mutation-M3.log`.
- M4 (`RefuseStoredConversion` ters kanonik ekleme kaldırılır): Measurements 1 kırmızı. `mutation-M4.log`.
- M5 (kanonik temizlik koşulu her düzeltmede doğru: `canonical == canonical`): ilk halde yeşil kaldı; bunun için `box→piece` düzeltmesinin `koli→box` (özdeş kanonik) reddini açmadığını sınayan `AnUnrelatedCorrectionKeepsARefusedSameUnitSpelling` testi eklendi; M5 kırmızı. `mutation-M5.log`.
- İlk M5 denemesi (`if (true)`) derleme hatası verdi (`canonical` kullanılmıyor); geçersiz sonuç olarak kayda alınmadı (`mutation-M5-build.log`).

## Bağımsız inceleme (qa-backend, 1260 turu 3)

Sonuç: FAIL (3 bulgu). Ayrıntı `REVIEWS.md`. Bulgu 1 (düzeltme geri alınıyor) residual R10 olarak açık; bulgu 2 testleri kapatıldı; bulgu 3 residual R11.

## Kalan riskler (residual)

- R10: Yönetici `box→piece 24` düzeltmesi kaydedilir; eski `koli→piece 12` satırı DB'de kalırsa yeniden başlatmada iki satır da çelişki olarak reddedilir. Güvenli yönde başarısız olur (dönüşüm yapılmaz, reçete kaydı reddedilir); ancak düzeltme kalıcı değildir. Çözüm DB/yönetim kararı gerektirir: çelişen eski satırın düzeltilmesi veya silinmesi. Bu görevin yüzeyi (`UnitConversionRepository`, `POST /unit-conversions`) dışında.
- R11: `UnitConversionLoaderHostedService` içinde EventId 5910 log testi yok. Test dosyası `UnitConversionLoaderRetryTests.cs` bu görevin yüzeyinde değil.
- R9 tamamen kapatıldı: kayıt anı, boşluk listesi ve çalışma zamanı aynı kuralı kullanır.
- Önceki residuallar (R4a/R4b/R5-R8 V1-RMD-1258 kaynaklı) değişmedi.

## Kanıt dosyaları

`evidence/V1-RMD-1262/`: kırmızı/yeşil günlükler, mutasyon ve geri alma günlükleri, `diff.patch`, `allowlist-diff.txt`, `REVIEWS.md`.
