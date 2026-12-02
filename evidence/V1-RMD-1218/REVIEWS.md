# V1-RMD-1218 incelemeler (salt okunur, iki bağımsız qa)

## qa-frontend
- Orta (kabul, düzeltildi): Sunucu oturum/çekmece hatasıyla forma dönüldüğünde gerekçe kalıyor, "Satış yok" yeniden açılınca önceden seçili geliyordu. Düzeltme: gerekçe, forma giriş noktalarında (tıklama ve URL ile açılış) sıfırlanır. Test: "starts with no reason again after a lost session sent the cashier off the form". Mutant M4 (tıklama sıfırlaması kaldırıldı) kırmızı.
- Düşük (kabul, düzeltildi): Devre dışı düğmeye `aria-describedby="no-sale-reason-hint"` eklendi (gerekçe yokken).
- Doğrulananlar: açılışta odak başlıkta, seçim yokken aria-pressed hepsi false, chip seçimi notu silmiyor, klavye doğal, metinler Türkçe, hata yenilemesinde gerekçe korunuyor.
- Düşük (kabul): `'Bir gerekçe seçin.'` savunma dalı UI'dan ulaşılamaz; zararsız, savunma olarak bırakıldı.

## qa-test-kalitesi
- Orta (kabul, düzeltildi): Vazgeç sonrası sıfırlama sınanmıyordu. Test "forgets the chosen reason when the form is cancelled..." eklendi.
- Düşük (kabul, düzeltildi): Seçim sonrası aria-pressed durumu (true, false, false) testte yok; eklendi.
- Düşük (kabul): "refuses to send" testindeki POST=0 kontrolü jsdom'da disabled tıklamayı zaten eler; disabled assert'i asıl kanıt, kalan kontrol zararsız.
- Düşük (kabul): Odak halkası (`.cs-chip:focus-visible`) jsdom ile ölçülemez; Chromium kanıtı ölçmüyor. Kayıt: görsel doğrulama ekran görüntüsüyle sınırlı.
- Düşük (kabul): `h1.cs-title` tarayıcı varsayılan odak halkası; görsel etki ekran görüntüsünde doğrulanamadı.
- Mutant kapsamı: M1 (odak ilk chip, 2 kırmızı), M2 (gerekçesiz düğme açık, 2 kırmızı), M4 (tıklama sıfırlaması kaldırıldı, 1 kırmızı). M3 (URL yolu sıfırlaması) eşdeğer mutant: sayfa yüklemesinde durum zaten boş başlar.
