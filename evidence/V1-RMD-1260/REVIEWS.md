# V1-RMD-1260 incelemeleri

Salt okunur, bağımsız incelemeler (qa-backend, qa-test-kalitesi). Her tur için bulgu ve sonuç.

## Tur 1 ve 2

- Yazım reddi box->box ve kg->g gibi özdeş/fiziksel çiftleri de reddediyordu (tüm box hareketlerini bloke ediyordu). Düzeltildi: özdeş yazım ve fiziksel çift atlanır. Test ve M8 eklendi.
- Reddedilmiş çift `TryConvert`, `Convert` ve `CanConvert` üzerinden hâlâ dönüşüyordu. Düzeltildi: `TryConvert` false, `Convert` istisna, `HasDefinedConversion` reddi kullanır.
- Tüketici denetimi "sayısal etki yok" diyordu; yanlıştı. Düzeltildi: sayısal değişim belgelendi (koli->adet örneği).
- Test kalitesi: kanonik temizlik, sonraki satır sıralaması ve `CanConvert` iddiaları eksikti. Eklendi; M7 kırmızı.

## Tur 3

- qa-test-kalitesi: FAIL. `ARefusedCanonicalCollisionIsUndefinedForEverySpelling` içinde `Convert(1,"koli","piece")` istisnası iddia edilmiyordu. Düzeltildi: iddia eklendi (`DimensionSafeUnitTests.cs`). Kalan not: box->piece düzeltmesi koli->piece reddini açık bırakıyordu; test karşılığı yazıldı (aşağıda).
- qa-backend: FAIL. Bulgu: `ClearRefusal` yalnız aynı yazımın reddini temizliyordu; box->piece düzeltmesi koli->piece reddini kaldırmıyordu, yeniden başlatmaya kadar geçerli dönüşüm reddedilmiş kalıyordu. Düzeltildi: `ClearRefusal` aynı kanonik çiftin tüm reddedilmiş yazımlarını temizler (özdeş yazım hariç). Test: `ACorrectionUnderAnotherSpellingFreesTheRefusedSpellingsOfThatPair`. M10 eklendi; kırmızı.
- qa-backend'in ikinci bulgusu: `consumer-audit.txt` çapraz yazım yolunu test ettiğini söylüyordu. Düzeltildi: metin test kapsamını doğru tanımlıyor.

## Tur 4 (bu tur, yazar tarafından)

- Tur 3 bulguları kod ve test değişikliğiyle kapatıldı; M6, M7, M9, M10 yeni kodda kırmızı, `cmp` ile geri alındı.
- Measurements, Host Recipes, StockEffects, Versioning, CostSnapshots, ApiConventions yeşil.

## Açık

- Tur 4 değişiklikleri bağımsız reviewer'a yeniden verilmedi. Değişiklikler iki FAIL bulgusunun doğrudan karşılığı ve testle kapsanmış; yeniden inceleme gerekirse ayrı çağrılmalı.
- Kalan riskler `RESULT.md` içinde (R9 ve reddedilmiş satırların temizliği).
