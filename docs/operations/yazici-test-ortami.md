# Fiş yazıcısı test ortamı (kurulumcu için)

Bu belge, fiş yazıcısı ve çekmeceyi ALKAROS'a bağlamadan önce yazıcının çalışıp çalışmadığını adım adım denemek için hazırlanmıştır. Ön koşul bilgisi gerekmez; komutları Windows'ta **Komut İstemi** veya **PowerShell** içinde, proje klasöründe (`D:\PROJECT\ALKAROS`) çalıştırın.

Önemli: Bu araçlar yazıcıya ham TCP (genelde 9100 portu) üzerinden ESC/POS baytları gönderir. ALKAROS da aynı yolu kullanır. Simülatör ve sınama aracı yalnız deneme içindir; canlı işletmede kullanılmaz.

## 1. Simülatörle bu bilgisayarda deneme

Gerçek yazıcı olmadan, ALKAROS'un gönderdiği baytları görebilirsiniz.

1. Bir pencerede simülatörü başlatın:

   ```
   node tools/printer-lab/printer-sim.mjs --port 9100
   ```

   Ekranda "Yazıcı simülatörü dinliyor: TCP 0.0.0.0:9100" yazısı çıkar. Durum sayfası yalnız bu bilgisayarda açılır: `http://127.0.0.1:9101/`.

2. Başka bir pencerede sınama aracını çalıştırın:

   ```
   node tools/printer-lab/printer-check.mjs 127.0.0.1:9100 --drawer
   ```

   Beş adımın sonucu Türkçe olarak yazılır: `GEÇTİ` veya `KALDI` ve ne yapmanız gerektiği. Simülatör penceresinde "ÇEKMECE AÇILDI" ve "KAĞIT KESİLDİ" olayları görünür.

3. Arıza davranışını denemek için simülatörü `--fault paper-out` (kağıt bitti), `cover-open` (kapak açık), `offline` veya `error` ile başlatıp sınama aracını yeniden çalıştırın. Sonuç `KALDI` olmalıdır.

**Docker'daki ALKAROS sunucusundan simülatöre erişmek için**: Sunucu konteyner içinde çalışıyorsa adres `host.docker.internal:9100` olur. Simülatörü bu erişim için `--host 0.0.0.0` ile başlatın (varsayılan zaten `0.0.0.0`). Windows ilk çalıştırmada güvenlik duvarı izni sorarsa **özel ağ** için izin verin. Bu izin yalnız deneme süresi için gerekir; denemeden sonra simülatörü kapatın. Simülatörde kimlik doğrulama yoktur: aynı ağdaki herkes yazabilir ve fiş içeriğini görebilir. Canlı yazıcı ile aynı anda çalıştırmayın.

Kayıtlar `tools/printer-lab/out/` klasöründe tutulur: `events.log` (olaylar) ve `raw/` (ham baytlar). Bu klasör git'e eklenmez.

## 2. Gerçek yazıcıda

### 2.1 IP adresini bulma

Yazıcının kendi durum fişini yazdırın (çoğu yazıcıda yazıcı üzerindeki FEED tuşunu açılışta basılı tutmak veya yazıcı kılavuzundaki "durum yazdırma" adımı). Fişte IP adresi yazılıdır. Adresi bu bilgisayardan kontrol edin:

```
ping 192.168.1.50
```

Yanıt yoksa yazıcı başka bir ağda ya da kapalıdır.

### 2.2 Sabit IP veya DHCP rezervasyonu

Yazıcının adresi yeniden başlatmada değişirse ALKAROS yazıcıya ulaşamaz. Modeminizde (router) yazıcının MAC adresine sabit bir IP tanımlayın (DHCP rezervasyonu) ya da yazıcının kendi ağ ayarından sabit IP verin.
### 2.3 Sınama aracını gerçek yazıcıya karşı çalıştırma

```
node tools/printer-lab/printer-check.mjs 192.168.1.50:9100 --drawer
```

Adım adım ne yapılır:

| Adım | Sınanan | GEÇTİ ise | KALDI ise |
|---|---|---|---|
| [1/5] Bağlantı | TCP bağlantısı ve süre | Yazıcı ağda, port açık | Adresi, portu (genelde 9100), yazıcının açık olduğunu kontrol edin |
| [2/5] Durum | Kâğıt, kapak, çevrimdışı bilgisi | Yazıcı hata bildirmiyor | Yazılan nedeni giderin (kâğıt, kapak, hata ışığı) ve tekrar çalıştırın |
| [3/5] Test fişi | Türkçe harfler, 42 sütun, kalın satır, kesme | Fiş çıktı; kâğıda bakın | Gönderilemediyse adres ve port; fiş bozuksa §3'e bakın |
| [4/5] Çekmece | Çekmece darbesi | Darbe gönderildi; çekmecenin açıldığını gözle kontrol edin | Kablo, anahtar ve pin için §3 ve §5'e bakın |
| [5/5] Özet | Yapılan adımların sayısı | — | 1 veya daha fazla KALDI varsa yukarıdaki adımlara dönün |

`--drawer` verilmezse [4/5] ATLANDI yazılır; bu bir hata değildir.

Test fişinde beklenen: `ÇĞİÖŞÜ çğıöşü`, `İ ve ı ayrımı`, 42 sütun çizgisi, kalın satır, sonra kâğıt kesilir. Fişte ₺ işareti yoktur; ₺ davranışı bilinen bir üründür (bkz. §3).

Komutun çıkış kodu: hata yoksa 0, en az bir KALDI varsa 1.

### 2.4 ALKAROS'ta adres girme

1. ALKAROS'a yönetici olarak girin, **Yönetim > Ayarlar**'a gidin.
2. "Kasa yazıcısı adresi" satırında **Düzenle**'ye basın ve `192.168.1.50:9100` yazın. Ana bilgisayar adı da kabul edilir (örn. `host.docker.internal:9100`); ad, yazıcıya bağlanılırken özel ağ adresine (10.x.x.x, 172.16–31.x.x, 192.168.x.x) çözülmelidir, aksi halde bağlantı yapılmaz. Sunucu bu bilgisayarda Docker dışında çalışıyorsa simülatör için `127.0.0.1:9100` veya `localhost:9100` kabul edilir; sunucu Docker içindeyse `127.0.0.1` konteynerin kendisidir, bu durumda `host.docker.internal:9100` yazın. Port 1 ile 65535 arasında olmalıdır. Hatalı biçimde Türkçe uyarı çıkar ve kaydedilmez.
3. Gerekçe yazıp kaydedin: "Ayar kaydedildi." görünmelidir.
4. "Kasa çekmecesini yazıcıdan aç" ayarını Evet yapın. Ayrıntılı adımlar için [Cihaz ve tarayıcı test planı](../qa/device-browser-test-plan.md), "Kasa çekmecesi" bölümü.

Bu adres yalnız kasa yazıcısı ve çekmece içindir. Mutfak yazıcılarının adres ayarı bu belgenin kapsamında değildir.

## 3. Bilinen cihaz farkları

- **Kod sayfası numarası**: ALKAROS, Türkçe karakterleri yazıcıya kod sayfası 857 ile gönderir. Numara komutu, sunucu başlatılırken seçilen yazıcı ailesine göre değişir:
  - Epson (varsayılan): `ESC t 13`
  - Bixolon: `ESC t 37`
  - Star: `ESC GS t 12`
  Yazıcınız farklı bir numara istiyorsa Türkçe harfler bozuk çıkar. Bu durumda yazıcı kılavuzundaki "Türkçe" veya "PC857" kod sayfası numarasını bulun ve geliştiriciye bildirin. Xprinter ve diğer markalar için bu belgede numara yazılmamıştır; test sonucunu "bana bildir" tablosuna yazın.
- **Yazıcı ailesi seçimi**: Ürünün ham TCP yolu, yazıcı ailesini sunucu başlatılırken `ALKAROS_PRINTER_PROFILE` ortam değişkeninden okur (`Epson`, `Bixolon`, `Star`, `Ascii`); değer yoksa `Epson` kullanılır. Mutfak yazıcılarında profil, yazıcı kaydındaki profil alanından gelir. Kasa yazıcısı yalnız çekmece darbesini gönderir ve profil kullanmaz.
- **Sınama aracının kod sayfası sınırı**: `printer-check` Türkçe test fişini her zaman Epson tablosuyla (`ESC t 13`) gönderir; Bixolon ve Star için numara seçeneği yoktur. Bu yazıcılarda fiş bozuk çıkabilir; bu, ürünün kendi numarasını sınadığı anlamına gelmez. `--profile ascii` tablo komutu göndermez ve Türkçe harfleri sadeleştirir.
- **Ascii profili**: Yazıcınız Türkçe kod sayfasını desteklemiyorsa bu profili kullanın. Ç, Ğ, İ, Ö, Ş, Ü ve küçük karşılıkları sırasıyla c, g, i, o, s, u olarak basılır; diğer ASCII dışı karakterler `?` olur.
- **₺ işareti**: Kod sayfası 857'de ₺ işareti yoktur. Ürün ₺ yerine `?` basar, Epson ve Ascii profillerinde de aynıdır. Sınama fişi ₺ içermez. Bu, düzeltilmesi bekleyen bir üründür ve yazıcı modelinden bağımsızdır.
- **Çekmece pini**: ALKAROS çekmeceyi `ESC p 0` ile sürer; standartta bu komut çekmecenin 2. pinidir. 5. pin için ürün ayarı yoktur.
- **Durum yanıtı yoksa**: Yazıcı durum sorusuna yanıt vermezse `printer-check` [2/5] adımını KALDI gösterir. Ürün bu durumda da fiş basmaya devam eder; yalnız kâğıt ve kapak bilgisi alınamaz.
- **Kâğıt genişliği**: Sınama fişi 42 sütun varsayar (80 mm yazıcı). 58 mm yazıcıda satırlar kayabilir.
- **Adres biçimi**: Ana bilgisayar adı harf, rakam, nokta ve tire içermelidir. IPv6 adresi kabul edilmez. Ad, bağlantı anında çözülür: çözülen tüm adresler özel IPv4 olmalıdır; loopback (`localhost` hariç) veya halka açık bir adrese çözülen ad reddedilir ve yazıcıya bağlanılmaz (çekmece açılmaz). `localhost` istisnadır; IP yazıldığında özel IPv4 veya bu bilgisayar (`127.x.x.x`) kabul edilir; halka açık adresler ve `169.254.x.x` reddedilir. Bu kural halka açık adreslere bağlanmayı engeller; sunucunun kendi portlarına veya yerel ağdaki başka bir cihaza ham bayt gönderilmesini engellemez, bu yüzden canlıda `127.0.0.1` ya da `localhost` kullanmayın. Ad biçimi: etiketler boş olamaz, tireyle başlayıp bitemez, `0x` ile başlayamaz; son etiket tamamen rakam olamaz; en çok 253 karakter.
- **Zaman sınırları**: Sınama aracı bağlantıyı 5 saniye bekler; ürün çekmece darbesini en fazla 1 saniye bekler. Yavaş bir yazıcıda araç GEÇTİ, ürün "Çekmece açılamadı; elle açın ve yazıcı bağlantısını kontrol edin." diyebilir.

## 4. Sonucu bana bildir

Aşağıdakiler yalnız gerçek yazıcıda ölçülebilir. Her biri için gördüğünüzü yazıp geliştiriciye iletin.

| Konu | Nasıl kontrol edilir | Bildirilecek bilgi |
|---|---|---|
| Kâğıt kesme | Test fişinin sonunda kâğıt kesiliyor mu (tam ya da yarım) | Kesildi / kesilmedi, kesme tipi |
| Çekmece pini ve anahtar | Çekmece kablosu hangi çıkışta, anahtar konumu açık mı, darbe açıyor mu | Açıldı / açılmadı, kullanılan çıkış |
| Kod sayfası baskısı | Test fişinde `ÇĞİÖŞÜ çğıöşü` ve `İ`/`ı` doğru mu | Doğru / bozuk, bozuk harfler |
| Kalın ve iki kat boyut | Test fişindeki "TEST FISI" ve "KALIN" satırları | Doğru / bozuk (ürün şu an bu komutları göndermez) |
| Kâğıt genişliği ve sarma | Satırların 42 sütunda sarılıp sarılmadığı | 58 mm mi 80 mm mi, satır sarıldı mı |
| Tek bağlantı | [3/5] ile [4/5] adımları arasında bağlantı reddedildi mi | Reddedildi / reddedilmedi |
| Durum yanıtı | [2/5] adımındaki "Ham değerler" satırı (n=1..4) | Değerler, gecikme hissi (yanıt geç mi geldi) ve yazıcı modeli |
| Yazıcı modeli ve kod sayfası | Yazıcı kılavuzundaki model adı ve Türkçe kod sayfası numarası | Model adı ve numara |

## 5. Sorun giderme

- **`ping` yanıt veriyor ama sınama aracı KALDI diyor**: Ping yalnız yazıcının ağda olduğunu gösterir. Ham port (genelde 9100) kapalı olabilir; yazıcı ayarından "ham yazdırma" veya RAW portu açın.
- **`printer-check` GEÇTİ ama ürün çekmeyi açmıyor**: Sınama aracı ürünün adres kuralını denetlemez; ad özel IPv4'e çözülmüyorsa ürün bağlanmaz ve çekmece açılmaz. Adresi IP olarak yazıp yeniden deneyin.
- **Çekmece açılmıyor, ekranda "Çekmece açılamadı; elle açın ve yazıcı bağlantısını kontrol edin." yazıyor**: Yazıcı kapalı, adres ya da port yanlış, ya da sunucu yazıcının ağına erişemiyor. Sunucu bilgisayarından `printer-check` komutunu çalıştırın; orada da KALDI çıkıyorsa sorun ağdadır.
- **Çekmece kablosu takılı ama açılmıyor**: Kablo yazıcının çekmece (DK) çıkışında olmalı. Çekmece anahtarı açık konumda olmalı. Yazıcının bu komutu desteklediğini kılavuzdan kontrol edin.
- **Fişte Türkçe harfler bozuk**: §3'teki kod sayfası numarasını kontrol edin. Yazıcı ailesi yanlış seçiliyse sunucunun `ALKAROS_PRINTER_PROFILE` değerini geliştiriciyle birlikte değiştirin.
- **Fiş yerine anlamsız karakter çıkıyor**: Yazıcının ESC/POS modunda olduğunu kontrol edin (yazıcı kılavuzu, "ESC/POS emülasyonu").
- **Sınama aracı "yanıt yok" diyor ama fiş basıyor**: Yazıcı durum sorgusunu desteklemiyor olabilir. ALKAROS bu durumda da çalışır; sonucu "bana bildir" tablosuna yazın.
- **Simülatör açılmıyor, "EADDRINUSE" hatası**: 9100 veya 9101 portunu başka bir program kullanıyor. `--port 9200 --http 9201` gibi başka portlar seçin ve sınama aracında aynı portu kullanın.
