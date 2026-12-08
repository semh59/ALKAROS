# V1-RMD-1256 incelemeleri

Salt okunur qa incelemeleri: `qa-backend` ve `qa-test-kalitesi`. Her tur sonunda FAIL bulgular düzeltildi; bu kayıt tur sırasını ve sonucu verir.

## Tur 1 (ilk diff, düzeltmeden önce)

- `qa-backend`: FAIL. Bulgular: Türkçe `UserMessage` eksik (plan §5); kayıtlı kurallarda eşanlam yayılmıyor; yorumda görev ID'si; Count çağrı yolları kapsam dışı (not).
  Düzeltme: `StockUnitRuleMissingException.UserMessage` (birim kodlarıyla, Türkçe); `UnitConverter` tüm girişlerde kanonik anahtar (`Normalize`); görev ID'leri kaldırıldı; test `ARuleForOneAliasAppliesToItsSynonym`.
- `qa-test-kalitesi`: FAIL. Bulgular: Türkçe mesaj; maliyet refusal testinde `FallbackItemCosts` yok (M3 kırmızılığı yanlış sebepten); TableDraft yalnız kayıt sayısı; log testsiz; `final-orders-tabledraft` kilitlenmesi; mutasyon kanıtında cp/cmp kaydı yok; box/koli birimleri paylaşılan veritabanında başka kuralla çakışma riski; eşanlam faktör 1 testi yok.
  Düzeltme: `FallbackItemCosts` eklendi; TableDraft Theory miktar (4.0 / 0) doğruluyor; `box` yerine `porsiyon`; factor-1 testi; mesaj güncellendi; TableDraft sınıfı üç ad grubunda koşuldu (57+14+21). Log testi: kapsam dışı/kalan (aşağıda).

## Tur 2 (ilk düzeltmelerden sonra)

- `qa-backend`: FAIL.
  1. `RecipeLifecycleService.HasConversionRule` (satır 58-63) ham kod karşılaştırması yapıyor; alias kayıtlı kural kayıt anında reddedilir, çalışma zamanında kabul edilir. Yönü güvenli (fazla ret), ama kayıt ve çalışma zamanı aynı değil. Dosya bu görevin Owned surface'inde değil → **surface gap, görev Blocked**.
  2. `koli->adet=12` ve `koli->piece=24` birlikte kabul ediliyordu (son kayıt sessizce kazanıyordu). Düzeltildi: `UnitConverter._registeredSpellings`; farklı yazımla farklı faktör `ContradictoryUnitConversionException`; testler `AnAliasSpellingWithADifferentFactorIsRefusedInsteadOfReplacingTheRule`, `AnAliasSpellingWithTheSameFactorIsAccepted`. Kalan sınır: DB'de iki satır zaten varsa açılışta hangisinin yükleneceği sıraya bağlı; ikinci satır `LogRejectedConversion` ile reddedilir (sessiz değil). Kalıcı tekilleştirme POST/DB tarafında gerekir (kapsam dışı).
  3. Ölü koşul `from == to ||` kaldırıldı (erken dönüş zaten var).
- `qa-test-kalitesi`: FAIL (çoğu kanıt tazeliği). Bulgular ve durum:
  - Mutasyon/kırmızı logları eski ağaçtan → M1-M6 yeniden koşuldu (`mutation5-*.log`), her biri cp yedeğiyle geri alınıp `cmp` ile doğrulandı; geri alma sonrası kaynaklar yeniden derlenip yeşil doğrulandı (`restored-*.log`).
  - Sürümler bayat (diff, RESULT) → yeniden üretildi.
  - Yeşil koşular 09:44 sonrası değişiklikten önceydi → tüm etkilenen projeler son ağaçta yeniden koşuldu (`final5-*.log`).
  - Stok düşümünün ürün eşlemesinden değiştiği (10 → 8) teorik kayıt testinde doğrulanmıyor → **kalan açık** (aşağıda).
  - LogWarning içeriği testsiz → **kalan açık**.

## Açık kalan bulgular (kabul edilmedi; görev Blocked)

1. Surface gap: `RecipeLifecycleService.HasConversionRule` alias-anahtarlı kuralları görmüyor (Tur 2, backend #1). Düzeltme bu dosyayı ve kayıt/yükleme tekilliğini gerektirir; plan değişikliği ve Semih onayı gerekir.
2. Teorik kayıt testi stok düşümünü (ürün eşlemesi, 10→8) doğrulamıyor (plan madde 4, test-kalitesi #8).
3. `LogWarning` içeriği için test yok (logger yakalama altyapısı yok).
4. Stok hareketi/sayım/fire/satın alma `CanConvert` Count yolları (kapsam dışı, ayrı görev).

## Sonuç

İki tur, her turda iki bağımsız inceleme. Tur 2'de her iki inceleme FAIL. Kalan açıklar kapsam dışıdır veya plan değişikliği gerektirir; bu nedenle görev Done yapılmadı. Görev Blocked olarak stash'e alındı.
