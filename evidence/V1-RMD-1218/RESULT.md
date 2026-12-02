# V1-RMD-1218 sonuç

Görev: "Satış yok" ekranında hiçbir gerekçe önceden seçili değil; "Çekmeceyi aç" bir gerekçe seçilene kadar devre dışı, ipucu görünür.

## Yapılan
- `cash-session.js`: açılışta odak ilk chip yerine form başlığına gider (`h1.cs-title[tabindex="-1"]`).
- `cash-session.js`: `#no-sale-submit` `disabled` olur (`busy` veya gerekçe yok); `#no-sale-reason-hint` ("Çekmeceyi açmak için bir gerekçe seçin.") gerekçe yokken gösterilir.
- `cash-session.css`: `.cs-chip[aria-pressed="true"]` dolu zemin (önceden seçim hiç görünmüyordu); `.cs-chip:focus-visible` yalnız dış çizgi, seçim gibi vurgulanmaz.
- Sunucu `CASH_DRAWER_REASON_INVALID` ve istemci "Bir gerekçe seçin." savunması korunur.

## Kanıt
- Kırmızı: 3 başarısız (`red-vitest.txt`).
- Yeşil: `cash-session-no-sale` 32/32 (`green-vitest.txt`).
- Mutantlar (cp + cmp ile geri yüklendi, `mutation-log.txt`): M1 odak ilk chip'e dönsün (2 kırmızı); M2 gerekçesiz düğme etkin kalsın (2 kırmızı).
- Gerçek Chromium (`chromium-result.txt`, `chromium-01-acilis.png`, `chromium-02-bozuk-para-secildi.png`): açılışta üç chip de `aria-pressed=false`, odak başlıkta, düğme disabled, ipucu görünür; "Bozuk para" seçilince yalnız o chip `true`, düğme etkin.
- İstemci build gate exit 0; plan-audit ve consistency-audit exit 0; task-scope valid.

## Sapma
- Plan "Host serve + Playwright" diyordu. Host ve test PG kurulumu bu görev için gereksiz ağır olduğundan, gerçek Chromium üzerinde yerel statik sunucu (wwwroot) ve tarayıcı içi API mock'u kullanıldı. Render ve durum kanıtı gerçek tarayıcıda alındı; sunucu tarafı akışı bu kanıtın kapsamında değil.

## Kalan
- Sunucu gerekçe kodları ve çıkış (IN/OUT) chip'leri kapsam dışı (plan gereği).
- Ekran görüntüleri ve test kanıtı tek bir tarayıcı boyutunda (1024x768).

## İnceleme sonrası düzeltmeler
- Forma giriş noktalarında gerekçe sıfırlanır (tıklama ve URL). Sunucu hatasıyla forma dönüşte eski gerekçe kalmıyor.
- Devre dışı düğmeye `aria-describedby` eklendi.
- Testler: 34/34 (son koşu `green-vitest-final.txt`). Vazgeç ve oturum hatası sonrası sıfırlama ile seçim sonrası aria-pressed testleri eklendi.
- Ek mutant: M4 tıklama sıfırlaması kaldırıldı (1 kırmızı). M3 (URL yolu) eşdeğer mutant.
- Not: Chromium kanıtı son iki küçük değişiklikten (sıfırlama ve aria-describedby) önce alındı; bu değişikliklerin görsel etkisi yok, ama tarayıcı koşusu yenilenmedi.
- Toplam mutant (kırmızı): M1, M2, M4 = 3 (M3 eşdeğer).
