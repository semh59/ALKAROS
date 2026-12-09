# V1-RMD-1280 bağımsız incelemeler

Başlangıç commit'i: f1225f0d6. Kod commit'i: fd6642e81.

## qa-veritabani (SQL ve eşzamanlılık)

- Sonuç: bulgu yok (düzeltme gerektiren kusur yok).
- `WHERE daily_menu_id = $8 AND row_version = $9` ve `SET row_version = $6` doğru; tek UPDATE atomik, aynı menüde yazma yarışı kalmıyor.
- `daily_menus` için başka UPDATE yok.
- Düşük: 0 satır artık silinmiş kaydı da 409 olarak veriyor. Servis kaydı önce okuyup 404 verdiği için pratikte etkisiz; düzeltme isteğe bağlı.
- Düşük: eşzamanlılık testi sıralı simülasyon; tek UPDATE atomik olduğu için yeterli. Servis düzeyinde ayrı test yok (takip notu).

## qa-backend (servis ve imza)

- Sonuç: bulgu yok.
- `RowVersion` okuma sırası `menu.Open`/`menu.Close` öncesinde doğru; domain guard'ları değişmedi.
- İmza iki uygulayıcıyla (Postgres ve test fake'i) tutarlı; çağrıcılar tam.
- 409 eşlemesi ve Türkçe mesaj doğru.
- Düşük: test fake'i `expectedRowVersion` parametresini kullanmıyor; servis okuma sırasını yakalayan servis testi yok (takip notu).
