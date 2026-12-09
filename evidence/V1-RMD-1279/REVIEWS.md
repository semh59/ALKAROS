# V1-RMD-1279 bağımsız incelemeler

Başlangıç commit'i: 19c94a003. Kod commit'i: f1312c04f.

## qa-mevzuat-uyum (kural uyumu)

- Sonuç: bulgu yok (düzeltme gerektiren kusur yok).
- VKN algoritması (`CustomerTaxIdentity.IsValidVkn`) doğrulandı; null için `?? ""` güvenli.
- Yan etki yok: değişiklik yalnız `TaxIdKind == Vkn` dalında.
- Geçersiz VKN üç yolda reddediliyor: `PostgresSellerProfileStore.SaveAsync`, `InvoiceSettingsEndpoints` (400 VALIDATION_FAILED), `PostgresOrderInvoiceDraftService` (önceki kayıtlı profil).
- Ayrı not (bu görev kapsamı dışı, takip edilecek): satıcı TCKN'sinde de sağlama basamağı kontrolü yok (`SellerProfile.cs` 33-34). Yalnız 11 hane regex ile kontrol ediliyor. Ayrı görev olarak ele alınacak.

## qa-test-kalitesi (test gücü)

- Sonuç: bulgu yok.
- `1234567891` 10 hane ve rakam kontrolünü geçer; sağlama kontrolü kaldırılırsa `SellerProfileTests` ve HTTP testi kırılır.
- Ters çevirme mutasyonunda geçerli VKN'li olumlu testler kırılır.
- Geçerli VKN (`1234567890`) olumlu testte mevcut; algoritma elle doğrulandı.
- Düşük not: `1234567890` ağırlık dalını çalıştırmıyor; bu IsValidVkn'in kendi testlerinin sorumluluğu.
- Düşük not: satıcı TCKN sağlama kontrolü yok (yukarıdaki ayrı not ile aynı).
