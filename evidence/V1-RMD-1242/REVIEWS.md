# V1-RMD-1242 incelemeler (salt okunur qa-* denetçileri)

## Tur 1 (ilk tasarım: delta 0 için de TryApply çağrısı)

- qa-backend: orta bulgu. Delta 0 iken satır yoksa sıfırlık bakiye satırı oluşuyor; stok konumu 409 kuralı ve kritik stok raporu bu satırı görüyor. Karar: düzeltildi; sıfır-delta yolu kilit + commit edilmiş yeniden okuma oldu, satır oluşmuyor. Sıfır-satır testi eklendi.
- qa-test-kalitesi: kilit yolu test edilmiyor; yarış testinde hook iki okumada da tetikleniyor. Karar: düzeltildi (hook yalnız bir kez; kilit bekleme testi eklendi).

## Tur 2 (son tasarım)

- qa-backend: bulgu yok. Kilit sonrası ikinci okuma commit görür (READ COMMITTED); delta != 0 davranışı değişmedi; ölü kod yok. Not: havuz tükenmesi çıkarımı (aynı kalıp `InventoryAdjustmentService` içinde zaten var) ve kilitsiz yazıcılar kapsam dışı olarak kaydedildi.
- qa-test-kalitesi:
  1. Kilit testinde `Task.Delay(300)` deterministik değil. Düzeltildi: sayımın kilitte beklediği `pg_locks` üzerinden görülene kadar yoklanıyor (en fazla 250 x 20 ms).
  2. Sayımın gerçekten beklediği doğrulanmıyor. Düzeltildi (aynı yoklama).
  3. `RESULT.md` eski tasarımı anlatıyordu. Düzeltildi (yeniden yazıldı, iterasyon kanıtları ayrıldı).
  4. Plan In scope 2 ile son kod uyuşmuyor. Düzeltilemedi: plan gövdesi baseline sonrası değişmez. Sapma RESULT.md'de kayıtlı.
  5. Kilit testinde hareket/sayım yazılmadığı doğrulanmıyor. Düzeltildi (üç assert eklendi).
  6. Kilitsiz yazıcılar. Kapsam dışı, residual.
  7. Mevcut zayıf testler (`Task.Delay(50)`, `count(*)` `NotBeNull`). Kapsam dışı, residual.

Not: Tur 2 test-kalitesi bulguları sonrası yapılan test değişikliği (pg_locks yoklaması) için ayrı bir denetçi turu koşulmadı; yeşil koşu (14/14) ve M2 kırmızısı ile doğrulandı.
