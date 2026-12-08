# V1-RMD-1258 incelemeleri

Salt okunur, bağımsız incelemeler (qa-backend, qa-test-kalitesi). Her tur için bulgu, karar ve sonuç.

## Tur 1 (1256 round-2 bulgularından devralındı)

- R1 (qa-backend #1, yüzey boşluğu): `RecipeLifecycleService.HasConversionRule` ham karşılaştırma. Düzeltildi: kanonik karşılaştırma.
- R2 (qa-test-kalitesi #8): stok 10->8 doğrulaması eksikti. Düzeltildi.
- R3: `LogWarning` içeriği doğrulanmıyordu. Düzeltildi (`CapturingLoggerProvider`).
- Alias çelişki atlatması (`_registeredSpellings` üzerine yazma): düzeltildi (`TryAdd`).
- Ölü `innerException` parametresi: kaldırıldı.
- Reddedilen (qa-test-kalitesi #3, maliyet anlık görüntüsü kayıtlı kural testi): planın kabul koşulunda yok; M3 zaten mevcut testle öldürülüyor.

## Tur 2 (CTO kararı sonrası, son kod ilk hali)

- qa-backend FAIL:
  - Bilinmeyen birimde aynı çift `Convert` hatası (`UnknownUnitException`): düzeltildi. `Convert` artık aynı birimde birim aramasından önce döner; test `ConvertReturnsTheQuantityUnchangedForTheSameUnknownUnitOnBothSides`.
  - Plan madde 2 ("bilinmeyen birim, aynı kodlar dahil, false") ile CTO kararı çelişiyor: CTO kararı (özdeş birim kuralsız çalışır) uygulandı, reddedildi. Gerekçe: koordinatör kararı plan metnini geçersiz kılar; plan metni ayrı plan commit'inde güncellenmeli (scope notu).
  - Üretim 422 kolu ve `ProductionUnitRuleMissingException` plan "yalnız" sınırının dışında: koordinatör talebiyle eklendi; plan metni güncellenmedi, scope notu.
  - Ölü iki parametreli `InvalidProductionStockEffectException` kurucusu: kaldırıldı.
  - Kanıt metni (RESULT) test adı ve sayıları uyuşmuyordu: RESULT yeniden yazıldı.
  - Üretim çıktısının parti biriminde bakiyeye eklenmesi (önceden var): residual R8.
- qa-test-kalitesi FAIL:
  - Yüksek: `Convert` aynı bilinmeyen birimde hata veriyordu: düzeltildi (yukarıda).
  - Orta: bilinmeyen birim + kayıtlı kural test edilmiyordu: birim testi eklendi (`AnOperatorRuleBetweenAnUnknownUnit...`) — tur 3'te düzeltildi.
  - Düşük: `ProductionStockEffectsDatabaseTests` yalnız birimleri varlık olarak kontrol ediyordu: refusal testi `UserMessage` içeriğini doğruluyor; yer değiştirme riski kabul edildi.

## Tur 3 (son kodun ara hali)

- qa-backend FAIL:
  - Kayıtlı kural bilinmeyen birimde false: düzeltildi (`HasDefinedConversion` kayıtlı çifti önce kontrol eder; test `AnOperatorRuleBetweenAnUnknownUnit...`, kırmızı kanıt `round5-red-unknown-rule.log`).
  - Eşanlamlı çelişki hatasının 422 eşlemesi yok (`RecipeCatalogMappingEndpoints`): yüzey dışı, residual R5.
  - Eşanlamlı DB satırları, açılış sırası: residual R4a.
  - Gereksiz ham karşılaştırma `ProductionStockEffectService` ~600: residual R6 (sonucu bozmuyor).
- qa-test-kalitesi FAIL:
  - Yüksek: kayıtlı kural + bilinmeyen birim, aynı tur 3 bulgusu: düzeltildi.
  - Orta: kayıt anında (save-time) bilinmeyen birimli kuralın DB testi yok: residual R7; çalışma zamanı kuralı birim testiyle kapsanır, kayıt yolu `HasConversionRule` ayrı kanonik testle kapsanır.
  - Düşük: production HTTP 422 yalnız katalog testinde: kabul edildi; katalog testi tam metni doğrular.

## Tur 4 (son kod, tüm düzeltmeler sonrası)

- qa-test-kalitesi: PASS. Kapsam: aynı birim (bilinen/bilinmeyen), iki yönlü kural, kuralsız farklı birimler (üretim, parti, maliyet, reçete kaydı, sipariş), üretim reddi ve 422, sipariş uyarısı; M1-M6 kırmızı.
- qa-backend: PASS. Kabul edilen kalıntılar dışında kusur yok. Ek not (ürün kararı, kod kusuru değil): `ProductionSection.tsx:151` parti birimini varsayılan `portion` alıyor; verim birimi `porsiyon` olan bir reçetede parti tamamlama artık 409 `BATCH_UNIT_MISMATCH` döner (HEAD 1:1 geçiyordu). CTO kuralı (farklı birim, kural yok -> ret) gereği; PO kararı gerekiyor: `porsiyon`/`portion` kuralı ya da varsayılan birimin verim birimine göre seçilmesi. Ayrı görev olarak açılmalı.

## Sonuç

- Son tur iki bağımsız incelemede PASS (qa-test-kalitesi, qa-backend).
- Açık kalanlar RESULT.md residual listesinde (R4a, R4b, R5, R6, R7, R8) ve yukarıdaki PO notu.
