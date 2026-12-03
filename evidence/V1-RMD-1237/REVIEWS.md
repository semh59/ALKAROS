# V1-RMD-1237 incelemeleri

Bağımsız salt okunur iki inceleme (qa-backend, qa-frontend). Bulgular ve karar:

## qa-frontend

- Kritik/Yüksek bulgu yok.
- Oluşturma formunda kutu yok, düzenlemede kayıtlı değer gösteriliyor, kaydetmede `isAgeRestricted` gönderiliyor (sorun değil).
- Orta: kutu 24px girdi ve `aria-describedby` yok. Aynı stil "Yarım porsiyon" kutusunda da var. Karar: bu görevin allowlist'i dışında (`catalog.css`), artık kalan olarak kaydedildi.
- Orta: eski formun bayrağı ezmesi (sürüm kontrolü yok). Görevden önce de var. Karar: artık kalan.
- Düşük: oluşturmada bayrak yok (plan kararı, kapsam dışı). Düşük: NFC siparişi bayrakla otomatik kabul edilmiyor; açıklama metni bunu söylemiyor. Karar: artık kalan.
- Düşük: test `id` ile kutuyu buluyor, oluşturma testi yalnız metin yokluğuna bakıyor. Karar: artık kalan.

## qa-backend

- Kritik/Yüksek bulgu yok. `With*` yöntemleri, repository SELECT/INSERT/UPDATE ve liste indeksleri doğrulandı.
- Düşük (düzeltildi): mutfak testi yalnız işaretli kalemi doğruluyordu. İşaretsiz ikinci bir ürün eklendi ve `IsAgeRestricted == false` assert'i konuldu. Yeşil: `green-kitchen-ticketlifecycle-tests.txt` 32/32.
- Orta (artık kalan): plan "düzeltme öncesi kırmızı" Host ve repository için istiyor. Bu iki test, düzeltmeyle aynı anda yazıldı; ayrı bir düzeltme-öncesi koşu alınmadı. Kırmızılık yerine M1, M2 ve M3 mutasyonları kanıtlandı (`mutation-m1.txt`, `mutation-m2.txt`, `mutation-m3.txt`; her biri cmp ile geri alındı). Kırmızı istemci koşusu `red-client.txt` olarak kayıtlı.
- Orta (düzeltildi): 084 eklenen dokuz test projesinin yeşil kanıtı yoktu. Dokuzu da build+test edildi, `green-*.txt` dosyaları eklendi (toplam 8 csproj, hepsi 0 başarısız).
- Doküman sapması: plan "API → sipariş → mutfak" zincirinin uçtan uca kanıtlanacağını söylüyor. Mutfak testi bayrağı ham SQL ile yazıyor; zincir Host testi (kolon true) ile mutfak testi birlikte kapanıyor. Karar: artık kalan.

Sonuç: qa-frontend için Kritik/Yüksek yok; qa-backend için Kritik/Yüksek yok. Düzeltilen bulgular: mutfak testi zayıflığı, eksik yeşil kanıtlar. Kalan bulgular yukarıda artık kalan olarak işaretli.
