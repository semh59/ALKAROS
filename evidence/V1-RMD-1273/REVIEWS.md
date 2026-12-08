# V1-RMD-1273 incelemeleri (salt okunur)

Her iki inceleme de yalnız okuma ve git komutlarıyla yapıldı; build veya test çalıştırılmadı.

## qa-backend

- Kural kopyalanmadı; masa taslağı (`TableDraftService.cs:155`) ve kasa (`DualScreenStore.Orders.cs:363`) ile aynı çağrı.
  Aynı `ArgumentOutOfRangeException`, 400 `VALIDATION_FAILED`, "İstek doğrulanamadı." (`OrderManagementEndpoints.cs:1476`).
- Denetim sipariş kilidinden sonra, kayıt, stok ve audit'ten önce; yeni kilit yok; red durumunda hiçbir şey commit edilmiyor.
- Kodda hata bulunmadı.
- Bulgu 1 (kanıt, orta): tam proje koşusu o an bitmemişti. Sonradan bitti: 423/423 (`green/test-full-project.log`). Kapandı.
- Bulgu 2 (test, düşük): ret testi audit kaydının yazılmadığını doğrulamıyor. Denetim yazımdan önce çalışıyor ve test satır
  sayısı ile stoğu doğruluyor. Kabul edildi, ek assertion eklenmedi (tam proje koşusu değişmeden kalsın diye). Açık risk: düşük.

## qa-uctan-uca-akis

- Engelleyici bulgu yok.
- Düşük: `DualScreenStore.cs:370-382` ve `TableDraftService.cs:479-482`. Aktif seçeneği olmayan zorunlu grup kasiyere
  nedenini göstermeden reddediliyor. Bu görev kapsamında değil; ayrı katalog görevi gerekir.
- Ürün kararı: `Cashier.tsx:758` isteğe bağlı gruplu ürünü de reddediyor; sunucu kabul ediyor. Değişmedi.
- İstemci reddi (`Cashier.tsx:758-762`, `needsOptions`), sunucu hata metni (`api.ts:146`, `Cashier.tsx:554`): kullanıcıya ham kod
  veya İngilizce metin gösterilmiyor.
- Grupsuz ve isteğe bağlı gruplu ürün testleri `KitchenlessAddHttpTests.cs`'de; tekrar kaydı red durumunda yazılmıyor
  (`OrderCommandReplayStore.cs:52-53`); çevrimdışı kuyruk mutfaksız ekleme için yok (`Cashier.tsx:716`).
