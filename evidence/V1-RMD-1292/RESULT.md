# V1-RMD-1292 sonuç

- Bulgu doğrulandı: ödenmiş hesapta waste yolu BILL_NOT_MODIFIABLE döndürüyor (SentItemVoidStore.cs:218-219), mesaj genel ("Hesap bu durumda değiştirilemez.") ve iade adımını söylemiyor.
- Kırmızı (aa533f436): AVoidOnAPaidBill... Sub-string "önce ödemeyi iade edin" bulunamadı (`red-filtered.log`).
- Yeşil: `green-filtered.log` 1/1; VoidSent tüm proje `regression-voidsent.log` 47/47; Comp tüm proje `regression-comp.log` 38/38.
- Mutasyon 1 (durum eşlemesi "Open" yapıldı): `mutation1.log` 1 başarısız; RESTORED_OK.
- Mutasyon 2 (ödenmiş arm kaldırıldı): `mutation2.log` 1 başarısız; RESTORED_OK.
- Değişen kaynak: OrderManagementEndpoints.cs (BillStatus Paid/PartiallyPaid için yeni mesaj; kod BILL_NOT_MODIFIABLE ve 409 aynı). Mevcut testler yalnız kodu doğruluyor (tüketici taraması).
- İnceleme sonrası düzeltme: PartiallyPaid için "Hesap ödenmiş" yerine "Hesapta ödeme alınmış" (aynı mesaj testi). VoidSent 47/47 (`regression-voidsent2.log`).
