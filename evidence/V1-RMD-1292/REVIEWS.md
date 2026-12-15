# V1-RMD-1292 bağımsız incelemeler (commit 37f1e6c56; mesaj düzeltmesi sonra, VoidSent 47/47)

## qa-backend (salt okunur)
Yüksek/orta bulgu yok. BillStatus adları BillState enum adlarıyla birebir (Paid, PartiallyPaid). Comp yolunda da aynı istisna; mesaj COMP_BELOW_COLLECTED yönlendirmesiyle tutarlı. Kod ve durum değişmedi; istemci BILL_NOT_MODIFIABLE'ı koda göre bağlamıyor.
- Düşük (doğrulanamadı): tam iade hesabı iptal ederse (Cancelled) yeni mesaj eşleşmiyor; genel mesaja düşüyor. Açık.

## qa-uctan-uca-akis (salt okunur)
Ana akış (Paid ve PartiallyPaid, void reddi, kalem Active kalır, mesaj istemcide görünür) doğru. Açık bulgular:
- Yüksek (açık, ayrı görev): tam nakit iade sonrası hesap Cancelled oluyor; aynı void tekrar "Hesap bu durumda değiştirilemez" ile reddediliyor, mesajın işaret ettiği adım akışı tamamlamıyor. Kalemin iptal yolu bu akışta belirsiz.
- Orta (açık): kart/EFT iadesi AwaitingManualRefund; iade tamamlanana kadar mesaj "iade edin" diyor ama hesap Paid kalıyor. Mesaj bu ayrımı yansıtmıyor.
- Orta (açık, ayrı görev): garson rolünde PaymentsRefundRequest yok; WaiterPwa mesajı toast olarak gösteriyor, iade yönlendirmesi yok.
- Orta (açık): Allocated ve PartiallyAllocated durumları genel mesaja düşüyor.
- Düşük (açık): testte yalnız Paid ve PartiallyPaid için mesaj sınanıyor (metin PartiallyPaid için de sınandı; Allocated sınanmadı).

Kapsam: 1292 yalnız ödenmiş hesap mesajını hedefliyordu; yukarıdaki açık bulgular ayrı görevlerdir.
