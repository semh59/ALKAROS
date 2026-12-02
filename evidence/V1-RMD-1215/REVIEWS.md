# V1-RMD-1215 bağımsız incelemeler (salt okunur)

## 1. qa-ux-tasarim

- Orta: sabit sabit kartın üstündeki V1-RMD-293 yorum bloğunun arasına girmişti. Düzeltildi (sabit yorum bloğunun üstüne taşındı).
- Orta: metin operatöre ne yapacağını söylemiyordu. Düzeltildi: "Fiş çıktıysa Reddet, çıkmadıysa Gerekçeli onay seçin." (kart düğmeleriyle aynı adlar).
- Düşük (kabul, kapsam dışı): kartta ticket kimliği ham ID olarak görünüyor (compactId); fiş numarası ayrı işe bırakıldı.
- Düşük (kabul, kapsam dışı): "YAZICI KURTARMA" eyebrow etiketi ve "Süpervizör gerekli" mevcut metinler değiştirilmedi.
- Düşük: crashReason alanı veri modelinde duruyor; başka ekranda gösterimi yok (grep ile doğrulandı).

## 2. qa-test-kalitesi

- Bulgu yok. Regex sızıntıyı yakalıyor; M1 ve M2 kırmızı; yorumlarda görev kimliği yok.
- Not: test metni literal; sabit değişirse test kırılır (beklenen davranış).

## Ek test güçlendirmesi (inceleme sonrası)

- `expect(...).not.toContain(englishReason)` eklendi: ham mesajın tamamı kontrol ediliyor.
