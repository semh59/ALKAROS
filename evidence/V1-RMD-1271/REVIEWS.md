# V1-RMD-1271 bağımsız incelemeler

İki salt okunur inceleme: qa-guvenlik-yetki (V1-RMD-1269 turunda, kilit tasarımı ve bu değişikliğin
kapsadığı yerel kilit açığı) ve qa-frontend (V1-RMD-1271 değişikliği, tam kapsam). Kod yazmadılar.

## qa-frontend (V1-RMD-1271 değişikliği)
- Kritik (düzeltildi): sign-out başarısız olsa da işaret siliniyordu; çevrimdışı kilit + "Şifreyle giriş"
  + yenileme cihazı kilitsiz açabiliyordu. Düzeltme: işaret yalnız logout başarılıysa (ya da 401)
  silinir. Test: "keeps the mark when the sign-out itself fails" ve "clears the mark once the sign-out succeeds".
- Orta (kabul edildi, kalan risk): kilit POST'u açmadan hemen sonra işlenirse sunucu oturumu kilitleyebilir;
  sonraki çağrı 423 alır ve PIN ekranı yeniden açılır. Kilit yönünde güvenli (fail closed); kullanıcıya
  ek bir PIN istemi çıkar. Tarayıcıda gerçek yarış testi yapılmadı.
- Düşük (düzeltildi): 423 yanıtı kilit isteği için başarı sayılmıyordu; sunucu zaten kilitliyken 15 sn'de bir
  yeniden deniyordu. Düzeltme: 423 başarı kabul edilir.
- Düşük (düzeltildi): yeniden deneme zamanlayıcısı birikebiliyordu. Düzeltme: tek kimlik (`lockRetryTimer`),
  açmada temizlenir.
- Düşük (düzeltildi): açılış sonrası `start()` sonucu gözetmiyordu. Düzeltme: yalnız `yes` ise `start()`.
- Düşük (düzeltildi): yorum kodla çelişiyordu. Düzeltildi.
- Düşük (kalan, V1-RMD-1269'dan gelen): kilit perdesinin arkasında veri yüklenebiliyor. Kapsam dışı; kayıtlı.
- Temiz: çevrimdışı kilit + yenileme (kilit kalır), `submitPin` yalnız başarıda siler, Türkçe metin,
  `sw.js` v24.
- Doğrulanamadı: gerçek tarayıcıda çevrimdışı senaryosu (E2E çalıştırılmadı).

## qa-guvenlik-yetki (V1-RMD-1269 turu, bu değişikliğin temeli)
- Yüksek (bu görevde kapandı): kilit POST'u başarısızsa ekran kilitlenmiyordu. Düzeltme V1-RMD-1269'da yapıldı
  (yerel kilit önce gösterilir); bu görevde yenileme boyunca işaret ile tamamlandı.
- Orta (kalan risk): kilitten önce açılmış hub soketleri bildirim almaya devam eder. Kapsam dışı; kayıtlı.
- Düşük (kalan risk): PIN kilitlenmesi yalnız kasiyer oturumunu iptal eder; yöneticinin ayrı PIN'i yok. Kayıtlı.
- Temiz: yol varyasyonları, çerez silme, Host yeniden başlatma, yanlış PIN, eski token, Türkçe 401.
