# V1-RMD-1217 sonuç

Görev: yazıcı adresi tek doğrulama kuralı (mutfak formu ve çekmece ayarı).

## Yapılan
- `CashDrawerSettings.IsValidPrinterHost` tek kural: IP biçimi (dört oktet, baş sıfır yok, IPv4 ve özel aralık 10.x / 172.16-31.x / 192.168.x) veya ana bilgisayar adı (harf, rakam, iç tire; `localhost` yok; `0x` ile başlayan ya da sayısal son etiketli değer yok; en fazla 253 karakter).
- `TryParseAddress` (çekmece) ve `KitchenOperationsStore.RequirePrivateAddress` (mutfak) aynı kuralı kullanır. Mutfak formu alan sınırı olarak 45 karakter uygular (mevcut alan sınırı).
- İstemci `printerInputError` (`models.ts`, `isHostName`) aynı kuralın aynasıdır.
- Form etiketi ve ipucu metni ana bilgisayar adını da kapsayacak şekilde güncellendi.

## Kanıt
- Kırmızı (ilk tur): C# ayar testleri 7 başarısız; TS 5 başarısız.
- Son yeşil koşular (`round3-*`):
  - Ayar test projesi tamamı: 121/121.
  - Ayar HTTP (`ThePrinterAddressAcceptsHostAndPortOnly`): 5/5.
  - Mutfak HTTP (`KitchenOperationsHttpTests`): 94/94.
  - TS yazıcı girdisi (`printerInputError.test.ts`): 34/34.
- Mutantlar (her biri dosya yedeğinden geri yüklenip `cmp` ile doğrulandı):
  - C#: M1 özel aralık kapalı (4 kırmızı, ilk tur); M2 etiket kontrolü kapalı (2 kırmızı, ilk tur); R2-M1 özel aralık kapalı (10 kırmızı); R2-M2 etiket kontrolü kapalı (3 kırmızı); R2-M3 0x kontrolü kapalı (1 kırmızı); R2-M4 sayısal son etiket kapalı (1 kırmızı); M5 baş sıfır kontrolü kapalı (1 kırmızı).
  - TS: TS-M1 uzunluk sınırı 45 yerine 46 (1 kırmızı); TS-M3 baş sıfır kabulü (1 kırmızı).
  - Not: TS-M2 (regex'i bozan sözdizimi hatası) derlenemedi, anlamsal kill sayılmaz; TS-M3 onun yerine geçti. C# M5'in ilk denemesi desen eşleşmediği için uygulanmadı; doğru desenle yeniden koşuldu (`mut4-M5-test.txt`).
- İstemci build gate: exit 0. plan-audit: 0 hata, 0 uyarı. consistency-audit temiz. task-scope valid.

## İnceleme sonucu ve bilinçli karar
- Güvenlik incelemesi (iki tur): ana bilgisayar adı DNS ile halka açık ya da loopback adrese çözülebilir (ör. özel bir alan adı), kayıt anında çözümleme yok. Bu, plan gereği ana bilgisayar adını sözdizimiyle kabul etmenin sonucudur. Kapatmak için bağlanma anında çözümleme ve çözülen IP denetimi gerekir; bu ürün kararıdır (host adı kabulü), kapsam dışıdır. **Açık risk, PO kararı bekliyor.**
- Güvenlik incelemesi (ikinci tur): yeni Yüksek bulgu yok. Düşük bulgu olan baş sıfırlı oktetler (`010.0.0.1`) kapatıldı (kod, test, TS aynası).
- Test incelemesi: `printer.local` ret testi çelişkisi (düzeltildi); 45/46 ve 253 sınır testleri, TS aralık ve tire durumları eklendi.

## Kalan (düşük)
- Mutfak formu 45, çekmece 253 karakter sınırı uygular (iki alan farklı sınırla kalır; güvenlik etkisi yok).
- Doğrulayıcı mesajı ("adres:port biçiminde olmalı") özel olmayan IP için özel ağ şartını anlatmıyor. Metin değişikliği bu görevin kapsamı dışında bırakıldı.
- Ana bilgisayar adı DNS çözümlemesi (yukarıda, PO kararı).
