# V1-RMD-1223 bağımsız incelemeler (salt okunur)

## qa-test-kalitesi
- Orta: yanıt veren bir cihaz olursa test yeşil kalabilir veya darbe gider; yanıtsız ama hızlı reddeden bir ağda zaman sınırı sınanmaz. Karar: kabul; RESULT.md'de kalan risk. Plan değişikliği gerektirmez (adres ortam varsayımı).
- Düşük: gerekçe yorumu eksikti. Karar: eklendi, tek test yeniden koşuldu (yeşil).
- Doğrulandı: M1 ve M2 bu testi düşürdü; yeşil 35/35.

## qa-guvenlik-yetki
- Kritik/yüksek/orta yok. Üretim kodu değişmedi (diff yalnız test dosyası). Test CI'da bu adrese bağlanma denemesi yapar; halka açık hedef yok.
- Düşük (bilinen): yerel ağda 10/8'de cihaz varsa 5 baytlık darbe. Kabul; RESULT.md'de.
- Düşük: plandaki "garanti edilen" ifadesi yumuşatılmalı. Karar: RESULT.md kalan riski açıkça yazıyor.
