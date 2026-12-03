# V1-RMD-1251 sonuç: Blocked (yüzey eksiği)

- Başlangıç commit'i (InProgress baseline): `4676df490`.
- Durum: Blocked. Çalışma ağacı `git stash push -u` ile temizlendi; kod, testler ve kanıtlar stash'te. Stash mesajı:
  "V1-RMD-1251 backend, UI and evidence (blocked: RecipesModule surface gap)".

## Engel

- `src/Modules/Recipes/RecipesModule.cs` 1251 yazılabilir yüzeyinde değil. Yeni `IStockTrackingUnitReader` bağımlılığı
  modül kompozisyonunda kayıtlı değil; migrate komutu `Unable to resolve service for type ...IStockTrackingUnitReader`
  ile exit 2 veriyor (yeniden üretildi). Düzeltme modül kaydını (ve gerekirse `HostComposition` kaydını) gerektiriyor.
- Kapsam genişletme kullanıcı kararı gerektirir; bu oturumda uygulanmadı.

## Stash'te bulunan iş (özet)

- Kayıt kontrolü: `AddIngredientToDraftAsync`, `CreateNextVersionDraftAsync`, `ActivateVersionAsync`,
  `LockVersionForOperationalUseAsync` (422 `UNIT_RULE_MISSING`, Türkçe `UserMessage`).
- `GET /api/v1/management/recipes/unit-gaps`, allowlist girdisi, `IStockTrackingUnitReader` Host adaptörü.
- `HasStandardConversion` (Measurements), istemci `listUnitGaps`, eksik listesi paneli, metinler, testler.

## Kanıtlar (mevcut, stash içinde)

| Kontrol | Sonuç | Dosya |
|---|---|---|
| Kırmızı (pre-fix stub'larla) | Measurements 1/24, Recipes Versioning 5/31, Host Recipes 2/21, ApiConventions 1/17 (unit-gaps allowlist yok), UI 3/17 | `red-*.log`, `red-arch-apiconventions.log`, `red-ui-recipes.log` |
| Yeşil | Measurements 24/24, Versioning 31/31, Host Recipes 21/21, ApiConventions 17/17, ModuleBoundaries 31/31, StockEffects 11/11, UI 17/17 | `green-*.log` |
| Mutasyon | M1 (ekleme kontrolü atlandı) 1 kill; M2 (sayma 1:1) 1 kill; M3 (aktif kural tablosu yok sayıldı) 2 kill | `mutation-M1.log`, `mutation-M2.log`, `mutation-M3.log` |
| Client gate (base `4676df490`) | exit 0 (lint, tsc, vite build) | `client-build-gate.log` |
| Consistency audit | clean | `consistency-audit.log` |
| Kapsam | 17 değişen dosya, ihlal 0 | `allowlist-diff.txt`, `diff.patch` |

Notlar:
- Kırmızı stub'lar: `RecipeLifecycleService.EnsureUnitRulesAsync` içinde `lines.Count >= 0`; `FindIngredientUnitGapsAsync`
  sonunda `.Where(_ => false)`; `UnitConverter.HasStandardConversion` içinde yalnız `fromDef.Dimension == toDef.Dimension`
  (count dahil). Hepsi yedekten `cp` ile geri alındı, `cmp` ile doğrulandı.
- Kırmızı dosyaları ayrı ayrı; `red.log` birleşik dosya değil.
- UI'de 422 testi (`shows the server's Turkish reason ...`) baseline'da zaten geçiyor: hata yolu sunucu mesajını olduğu gibi
  gösterdiği için bir koruma (guard) testi; kırmızı değil.
- İlk M1 denemesi analyzer (CA1859) yüzünden derlenmedi ve eski binary'yi koştu; sonuç geçersiz sayıldı. Loglanan M1
  derlenen mutanttır (ekleme çağrısı `Array.Empty` ile boş denetim).
- Elle senaryo (kabul 5) çalıştırılmadı.
- İnceleme: `qa-veritabani` ve `qa-backend` tur 1 FAIL (`REVIEWS.md`). Tur 2 yapılmadı.

## Açık bulgular (inceleme, düzeltilmedi)

- B2: stok kalemi bulunamazsa satır sessizce atlanıyor; FK yok (plan bilinçli kapsam dışı; ayrı görev).
- B3: `HasConversionRule` birim kodlarını kırpmıyor.
- B4: Active sürümü yeniden etkinleştirme artık 422 dönüyor (kontrol yalnız Draft için olmalı).
- B5: `GetAllVersionsAsync` N+1 sorgu.
- B6, B7: ters yön/büyük-küçük harf ve HTTP kayıt-yeniden-okuma testleri eksik.
- UI: ipucu "aşağıdaki" diyor, panel dönüşüm tablosunun altında (yön yanlış); dolu liste testi satırları ölçmüyor;
  kötü satır silinince eksik listesi yenilenmiyor; `unitGapUnit`/`unitGapItem` mevcut `unit`/`ingredient` anahtarlarıyla
  yinelenebilir.

## Bağımlı görev

- V1-RMD-1252 (1248 yerine) 1251 Done'a bağlı; 1251 Blocked olduğu için başlatılmadı. Stash'teki 1252 hazırlığı yok.
