# V1-RMD-1251 incelemeleri (tur 1, düzeltmeden önce)

Bağımsız, salt okunur incelemeler: `qa-veritabani` ve `qa-backend`. Her iki inceleme de VERDICT FAIL verdi.

## qa-veritabani: VERDICT FAIL

- KRİTİK (B1): `src/Modules/Recipes/RecipesModule.cs:37` `IRecipeLifecycleService`'i kaydediyor, ama yeni
  `IStockTrackingUnitReader` bağımlılığı yalnız Host'taki `RecipeCatalogMappingEndpoints.cs` içinde kayıtlı. Migrate/compose
  yolu (`HostComposition.Run`, `ValidateOnBuild = true`) çözümlemede çöküyor: `Unable to resolve service for type
  'ALKAROS.Recipes.Versioning.IStockTrackingUnitReader'`, exit 2. Yeniden üretildi. Düzeltme `RecipesModule.cs` ve
  `HostComposition` dosyalarını gerektiriyor; ikisi de 1251 yüzeyinde değil.
- Orta (B2): `RecipeLifecycleService.cs` stok kalemi bulunamazsa satırı atlıyor; `058` migration'ında
  `ingredient_item_id` için FK yok. Plan bu durumu kapsam dışı bırakmış; ayrı görev gerekir.
- Düşük (B3): `HasConversionRule` birim kodlarını kırpmıyor; `HasStandardConversion` kırpıyor. `" koli "` gibi bir değer
  kural tanımlı olsa da 422 alır.
- Düşük (B5): `GetAllVersionsAsync` sürüm başına ek sorgu yapıyor (N+1), planın "ek SQL yok" tercihiyle çelişiyor.
- Doğrulananlar: dört kayıt yolunda kontrol doğru yerde; tek kaynak kuralı; SQL parametreli; iki yön ve büyük/küçük harf
  doğru; sürüm bulunamazsa 400, sessiz kabul yok.

## qa-backend: VERDICT FAIL

- KRİTİK (B1): aynı migrate/compose kırılması, ayrıca `HostModuleReachabilityTests` ve `HostComposition.Run` kullanan
  testler kırılır; `ALKAROS.Host.Tests` yeşil kümede değil, bu yüzden kanıtta yakalanmamış.
- Orta (test): `RecipesSection.test.tsx` dolu liste testi satırları ölçmüyor; yalnız başlık ve "Pizza"/"adet" metinleri
  var, satır eşlemesi bozulsa geçer.
- Düşük: ipucu metni "aşağıdaki" diyor, panel dönüşüm tablosunun altında (yön yanlış).
- Düşük: kötü satır silinince yalnız `reloadVersions` çağrılıyor; eksik listesi yenilenmiyor.
- Düşük (B4): zaten Active olan eski sürümü yeniden etkinleştirmek artık 204 yerine 422 döner; kontrol yalnız Draft için
  olmalı.
- Düşük (B6, B7): ters yön kuralı ve büyük/küçük harf için test yok; HTTP testi kuralı tanımlayıp kaydı yeniden denemiyor.
- Doğrulananlar: port ve DI, Türkçe `UserMessage`, `GET /unit-gaps` yetkisi, istemci rotası, satır anahtarı benzersiz,
  allowlist gerekçesi.

## Karar

Görev, yüzey eksiği nedeniyle (B1: `src/Modules/Recipes/RecipesModule.cs`) Blocked olarak durduruldu. Diğer bulgular
(B2-B7, ipucu yönü, tekrarlı metin anahtarları, test güçlendirmeleri) bu turda düzeltilmedi; Blocked görev yeniden
açıldığında ele alınacak. İkinci tur inceleme yapılmadı.
