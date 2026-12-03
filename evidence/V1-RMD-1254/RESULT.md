# V1-RMD-1254 sonuç kaydı

Görev: V1-RMD-1253 yerine (CTO kararları 2026-12-03, üçü onaylı). Plan commit: `a665c3608`. InProgress baseline: `dfb39544a`.
Uygulama: `stash@{0}` ("V1-RMD-1253 backend, UI and evidence (blocked: scope decision)") `git stash apply` ile
geri yüklendi (stash silinmedi). Kırmızı kanıt: `evidence/V1-RMD-1253/red-*.log` (1253 turunda üretildi, değiştirilmedi).

## Kararların uygulanması

- Karar 1 (kopya, silinmiş stok kalemi): `RecipeLifecycleService.EnsureUnitRulesAsync(copying: true)` eksik kalemli satırı
  reddetmeden geçirir; etkinleştirme ve kilit `StockItemMissingForIngredientException` ile reddeder. Birim kuralı eksik
  (stok kalemi var) kopya `IngredientUnitRuleMissingException` ile reddedilir.
- Karar 2 (bilinmeyen birim): `UnknownUnitException` → 400, kod `UNKNOWN_UNIT`, mesaj `Birim tanınmıyor`.
  Not: kod adı `UNKNOWN_UNIT` plan metnindeki (commit `a665c3608`) değerdir; CTO onayı yalnız mesajı kapsadı. Stash'teki
  `VALIDATION_FAILED` + uzun mesaj bu turda plan değerine çevrildi.
- Karar 3 (B7): aynı malzeme ekleme yeniden deneme 200 döner; test 200 bekler.

## Doğrulama (çalışma ağacı, son kod)

| Kontrol | Sonuç |
|---|---|
| Host build (`ALKAROS.Host.csproj`) | exit 0, 0 uyarı, 0 hata |
| Migrate (boş DB `alkaros_mig_1254_r1`) | exit 0, 235 uygulandı (`green-migrate.log`) |
| Measurements | exit 0, 25/25 |
| Recipes.Versioning | exit 0, 38/38 |
| Host.Experience.Recipes | exit 0, 24/24 |
| Production.StockEffects | exit 0, 11/11 |
| Architecture ApiConventions | exit 0, 17/17 |
| Architecture ModuleBoundaries | exit 0, 31/31 |
| Host.Tests composition (HostConstructability, HostModuleReachability, MigrationComposition) | exit 0, 16/16 |
| OnlineOrdering DefaultCatalog (ChannelReport değil; TrendyolGo, Yemeksepeti, OnlinePlatformCredential) | exit 0, 65/65 |
| Reconciliation ChannelReportHttpTests | exit 0, 2/2 |
| Experience.Composition ProductionExperienceCompositionTests | exit 0, 9/9 |
| Vitest management-recipes (tek fork) | exit 0, 19/19 |
| oxlint `--max-warnings=0` src | exit 0 |
| tsc --noEmit | exit 0 |
| clientBuildGate `--base dfb39544a` | exit 0 (`client-build-gate.log`) |

Loglar: `evidence/V1-RMD-1254/` (`green-*.log`, `build-*.log`).

## Mutasyonlar (son koda karşı, cp yedeği + cmp geri alma)

| Kod | Mutasyon | Sonuç |
|---|---|---|
| M1 | `AddIngredientToDraftAsync` kural kontrolü boş listeyle atlanır | kırmızı: 2 başarısız (Recipes.Versioning) |
| M2 | `HasStandardConversion` Count boyutunu kabul eder | kırmızı: 1 başarısız (Measurements) |
| M3 | Kayıtlı kural tablosu yok sayılır (`rules.Take(0)`) | kırmızı: 4 başarısız (Recipes.Versioning) |
| M4 | Eksik stok kalemi reddi kaldırılır (`continue`) | kırmızı: 2 başarısız (Recipes.Versioning) |

Son tur (birinci qa-backend FAIL bulgularının düzeltmesinden sonra) M1-M4 son kodda yeniden koşuldu:
M1 2, M2 1, M3 4, M4 2 başarısız. Düzeltme sonrası yeşil: `fix1-green-recipes-versioning.log` 38/38,
`fix1-green-apiconventions.log` 17/17, `fix1-green-host-recipes.log` 24/24. Düzeltmeler `evidence/V1-RMD-1254/REVIEWS.md` Tur 1'de.

Her mutasyon sonrası dosya yedekten geri alındı ve `cmp` ile doğrulandı. Mutasyon logları: `mutation-M*-build.log`, `mutation-M*.log`.
İlk M1 denemesi derleme hatası (CA1859) verdi; geçersiz sayıldı ve derlenebilir varyantla yeniden koşuldu.

## Kapsam

- `git diff --name-only` ile 19 değişen yol; hepsi 1254 Owned surface içinde (`evidence/V1-RMD-1254/allowlist-diff.txt`).
- Diff: `evidence/V1-RMD-1254/diff.patch`.
- Migration, csproj, paket değişmedi. Yeni dosya eklenmedi.
- Varsayılan stok lokasyonu kuralı uygulanmadı.

## Açık kalanlar

- Elle tarayıcı senaryosu çalıştırılmadı (kanıtta "çalıştırılmadı").
- UI: hata metni sunucunun Türkçe `UserMessage` alanından gelir (`panel`/`errorText`); istemcide ayrı kod eşlemesi eklenmedi.
- `qa-veritabani` PASS kaydı: 1253 turunda sözlü bildirildi; `evidence/V1-RMD-1253/` içinde yazılı karşılık bulunamadı.
