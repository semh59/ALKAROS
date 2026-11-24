# V1-RMD-1202 qa
1. qa-backend: bulgu yok (Cashier.tsx Idle'i zaten temizler; hata yutma dogru). Birakildi (dusuk): yayin route terminaline gider, talebin kendi terminaline degil (baska terminalden onayda ekran 5 sn yoklamayla guncellenir); bildirimde iptal belirtecinin yayilmasi; ekran koruyucu fetch'i bildirim sirasinda da calisir.
2. qa-test-kalitesi: uygulandi: anyBillCancelled=false testi + D12 mutanti (killed). Birakildi (dusuk): 6999 ms siniri, yayin hata yolunun diger uclar icin denenmesi.
