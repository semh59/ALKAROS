# V1-RMD-1263 - incelemeler

Her inceleme salt okunurdur (kod okuma; build ve test koşmadı). Sonuçlar tur sırasıyla.

## Tur 1 (ilk kod)

- qa-backend: FAIL.
  - Modifier teorik tüketim kaydı lokasyonsuz kalemde yazılıyordu. Düzeltildi (`RecordModifierTheoreticalConsumptionAsync` atlıyor).
  - Ön kilit geçişinin yorumu eski davranışı anlatıyordu. Düzeltildi.
  - Günlük menü sayacı lokasyonsuz satışta sayılmıyor. Residual: `portion_reservations` stok kalemi ve lokasyon ister; şema değişikliği gerekir, takip görevi.
  - Müşteri çevrimiçi yayın lokasyonsuz kalemde 0 yayımlıyor. Residual: yüzey dışı, ayrı takip görevi.
  - Void ve iade testleri yok. Düzeltildi (void 8a, 8b ve modifier atlama testleri eklendi). İade testi residual: iade stok satırlarını void testleriyle aynı hareket tablosundan okur.
- qa-frontend: FAIL.
  - İkinci kopya etiket "Modifier eşlemesi" İngilizce sözcük. Düzeltildi ("Seçenek eşlemesi").
  - Konum atamasından sonra eksik listesi yenilenmiyordu. Düzeltildi (yenileme her eylemde).
  - Satır anahtarı çakışabilirdi. Düzeltildi (stockItemId eklendi).
  - Ürün adı yok. Residual (modüller arası okuma).
  - Modül mesajlarında "lokasyon". Düzeltildi ("konum").
- qa-test-kalitesi: FAIL.
  - 8a, 8b, modifier atlama, karma arbiter ve HTTP ret testleri yoktu. Eklendi.
  - Eşleme silmeyi anlatan XML yorumu yanlış teste bağlıydı. Tur 2'de düzeltildi.

## Tur 2

- qa-backend: PASS. Düşük notlar: yorum yerleşimi (düzeltildi), lock özeti (düzeltildi). Teorik kaydın yokluğu testte assert edilmiyor: residual.
- qa-test-kalitesi: PASS. Düşük notlar: yorum yerleşimi (düzeltildi); plan metninde M1-M4 yazıyordu (M5 eklendi).
- qa-frontend: FAIL.
  - Telemetri kimliği `stocksection.10` iki kez kullanılmıştı; `buttonKeys.test.ts` bunu reddediyor. Düzeltildi (`.14`); `buttonKeys` ve StockSection testleri yeşil.
  - Lokasyon formu üstte açılıyor, kaydırma yok. Düzeltildi (ref ve `scrollIntoView`).
  - Plan metni "lokasyon" istediği için başlık ve buton kalıntı sayıldı.

## Tur 3

- qa-frontend: PASS. Düşük not: kaydırma odağı forma taşımıyor (residual); `stockApi.ts` içindeki arayüz iki import arasındaydı (taşındı).
