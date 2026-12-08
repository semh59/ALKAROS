# V1-RMD-1275 incelemeleri (salt okunur)

Her iki inceleme de yalnız okuma ve git komutlarıyla yapıldı; build veya test çalıştırılmadı, dosya yazılmadı.

## qa-uctan-uca-akis

**Karar: ONAY.** Engelleyici bulgu yok.

- Kural tanımlama zinciri bağlı: Reçeteler formu -> `POST /api/v1/management/recipes/unit-conversions` -> paylaşılan `IUnitConverter`; açılışta `UnitConversionLoaderHostedService` kayıtlı kuralları yükler. `koli -> adet` kuralı eşanlamlıları da kapsar.
- Mal kabul API'si: kuralsız koli 422 döner ve stok yazılmaz; kurallı 1 koli 12 adet işlenir (yeşil testler 5/5).
- Mal kabul ekranı sipariş satırını her zaman takip birimiyle oluşturur (`PurchasingSection.tsx:87`), ekrandan koli girilemez. Bu nedenle Semih senaryosu ekrandan değil yalnız API ile doğrulandı; kayıt buna göre yazılmalı.
- Hata metni: istemci `UNIT_RULE_MISSING` için özel kod tutmaz; `management/http.ts` sunucunun Türkçe mesajını aynen gösterir. Ham kod veya İngilizce sızıntı yok.
- Fire ekranı takip birimini gönderir (`StockSection.tsx:110`); 422 aynı mesajla döner.
- Stok düzeltme ve stok hareketi servisleri için HTTP çağıran yok (yalnız tanım ve DI); bu nedenle ekran yolu yok.
- Sipariş tüketimi bu diff'te değişmedi. İade ve iptal regresyonu 423/423.
- Kalan risk: iptal kaynaklı fire `CanConvert` ile kalır (`PostgresCrossChannelPortionArbiter.cs:76` takip birimini yazdığı için olasılık düşük).
- Not (önceden var, bu diff'ten değil): `IPurchasingService.cs:248` kuralsız ve tanınmayan birimde `UnknownUnitException` fırlatır; satın alma hata eşlemesi bunu yakalamaz, yanıt 500 olur. Ayrı görev.
- Not (önceden var): `RecipeManagementEndpoints.cs:104-105` kuralı önce belleğe, sonra veritabanına yazar; kayıt başarısız olursa kural yeniden başlatmaya kadar geçerli kalır. Ayrı görev.
- Doğrulanamayan: mal kabul yetkisi olan kullanıcının Reçeteler ekranına erişimi; ekranlar canlı denenmedi.

## qa-backend

**Karar: ONAY.** Hata veya regresyon bulunmadı. Build ve test çalıştırılmadı.

- Dört yazma yolunda ret, ilk yazımdan önce: mal kabul `IPurchasingService.cs:246`, hareket `StockMovementService.cs:64`, düzeltme `InventoryAdjustmentService.cs:77`, fire `WasteRecordingService.cs:111-114`. Çok satırlı mal kabulde kısmi yazma yok.
- `CanConvert` ile `HasDefinedConversion` arasındaki tek fark kuralsız farklı Count birimleridir; eşanlamlı, aynı birim, aynı boyut ve operatör kuralı çalışmaya devam eder.
- Sipariş tüketimi bu dört metodu çağırmıyor; `OrderStockConsumptionService.cs:364` zaten `HasDefinedConversion` kullanıyordu. İptal kaynaklı fire tek üretim çağrısı `PostgresCrossChannelPortionArbiter.cs:215` üzerinden transaction'lı overload'u kullanır ve `CanConvert` dalına gider (bilinçli). Reversal yolu birim çevirici kullanmıyor.
- Hata eşlemesi: `ApiExceptionHandler` üzerinden `Default` kolu `IncompatibleUnitDimensionException` yakalar; `src/Host` içinde `UnitException` için başka kol yok. Fire ucu kendi haritasında `IncompatibleWasteUnitException` için 422 döner.
- Notlar (engel değil): `RecordMovementAsync` ve `AdjustInventoryAsync` için `src` içinde HTTP çağıranı yok; bu iki yoldaki değişiklik bugün canlı akışı etkilemiyor. Sipariş ekranı takip birimini gönderdiği için mal kabulde kullanıcı koli seçemiyor; senaryo API ile doğrulandı.
