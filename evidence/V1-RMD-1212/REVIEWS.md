# V1-RMD-1212 bağımsız incelemeler

## qa-test-kalitesi (salt okunur)
- Kritik/yüksek bulgu yok.
- Düzeltildi: ham kayıt testi yalnız dosya sayısına bakıyordu; artık gönderilen baytların içeriğiyle karşılaştırılıyor.
- Düzeltildi: mutant kanıtları yalnız test çıktısıydı; artık cmp ve exit code satırları içeriyor.
- Düzeltildi: kırmızı kanıtı ara durum olarak yeniden adlandırıldı ve RESULT.md'de açıkça etiketlendi.
- Kabul edilen açık (RESULT.md riskleri): durum bitlerinin .NET tarafında uçtan uca sınanmaması, fault modlarının TCP üzerinden ürünle denenmemesi, LF-only varyantının test edilmemesi, bazı parser yollarının sınanmaması, durum tablosunun ürünle elle eşleştirilmesi.

## qa-entegrasyon-cihaz (salt okunur)
- Düzeltildi: HTTP durum sayfası 0.0.0.0 yerine 127.0.0.1'e bağlandı; TCP adresi için --host eklendi (varsayılan 0.0.0.0, Docker erişimi için).
- Kabul edilen açık (RESULT.md): n=4 sorgusu, sessiz/gecikmeli yanıt modu, tek bağlantı kısıtı, bit sırası ve ESC t numaraları (Bixolon 37 / Star 12) cihazda doğrulanacak.
- Not: device-browser-test-plan.md'de DLE/857/ESC arama sonucu 0; bu, V1-RMD-1213'ün çapraz bağlantı işinde ele alınacak.
