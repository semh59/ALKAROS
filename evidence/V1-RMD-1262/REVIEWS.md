# V1-RMD-1262 incelemeleri

## Tur 1: qa-backend, V1-RMD-1260 üçüncü tur düzeltmeleri (commit a14b8a1b9, salt okunur)

Sonuç: FAIL (3 bulgu). Her bulgunun karşılığı:

1. Orta, gerçek kusur (`UnitConverter.cs` ClearRefusal/Upsert, `box→piece 24` ve eski `koli→piece 12` satırı birlikte): yönetici düzeltmesi kabul edilir, ama eski çelişen satır DB'de kalır. Yeniden başlatmada yükleyici iki satırı da reddeder ve çift kapanır. Durum: güvenli yönde başarısız (dönüşüm yapılmaz), kalıcı değil. Karar: residual R10 (`RESULT.md`). Bu görevin yüzeyi dışında (DB satırı ve `POST /unit-conversions`); kendi başına düzeltilmedi. Açık karar: çelişen eski satırın yönetici tarafından düzeltilmesi veya silinmesi.
2. Test boşluğu (mutasyonlar): 
   - Yazım temizlik satırının silinmesi (M2): eşdeğer mutant, döngü aynı yazımı zaten temizliyor. Test gerekmez.
   - Ters yön kanonik koşulunun silinmesi (M3): `ACorrectionInTheReverseCanonicalDirectionFreesTheRefusedPair` eklendi; M3 kırmızı.
   - Kanonik koşulun tümden kalkması (M5): ilk halde yeşil kaldı; `AnUnrelatedCorrectionKeepsARefusedSameUnitSpelling` eklendi; M5 kırmızı.
   - Ters kanonik ekleme (M4): `ARefusedCanonicalPairIsRefusedInBothDirections` eklendi; M4 kırmızı.
   - Ters yazım düzeltmesi: `ACorrectionInTheReverseSpellingFreesTheRefusedSpelling` eklendi (M2 için yararlı değil, davranış testi olarak kaldı).
   - Bağlantısız reddin korunması: `AnUnrelatedRefusalSurvivesACorrection` eklendi.
3. Test boşluğu: EventId 5910 için log testi yok. Residual R11. Test dosyası bu görevin yüzeyinde değil; kendi görevi olmadan eklenmedi.
4. Not (tepsi→tepsi, `Convert` ve `HasDefinedConversion` başarılı, `TryConvert` ve `CanConvert` false): bu, 1260 kararındaki özdeş birim kuralıyla uyumlu; `Convert` aynı birim için kimlik döndürür. Değişiklik yok.
5. Not (reçete kaydı reddi dikkate almıyor): bu görevde R9 olarak kapatıldı.

## Tur 2: yazar (bu görev)

- R9 kırmızı (`red2-versioning.log`): iki yeni test (kayıt reddi, boşluk listesi) kırmızı.
- R9 yeşil: Versioning 44 yeşil; Measurements 68 yeşil.
- M1-M5 sonuçları `RESULT.md` içinde.

## Bağımsız yeniden inceleme

Bu görevin değişiklikleri (R9 ve yeni testler) için ayrı bağımsız inceleme yapılmadı. Değişiklik, kendi kırmızı/yeşil testleri ve M1-M5 mutasyonları ile kapsandı. Tur 1 bulgularından gerçek kusur olan R10 bu görevde düzeltilmedi (residual).
