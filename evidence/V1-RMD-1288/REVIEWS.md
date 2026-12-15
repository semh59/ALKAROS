# V1-RMD-1288 bağımsız incelemeler (salt okunur)

## qa-backend (kod okuma; testler bu incelemede koşulmadı)

- Kontrol sırası: bulgu yok. Kontrol SaveAsync, stok ve mutfak yazmalarından önce; hata durumunda transaction geri alınır.
- EnsureVoidableAsync transaction'ı commit etmez, dispose geri alır. Kilit sırası comp yoluyla aynı.
- BuildWasteLine: alanlar eski kodla birebir.
- Comp yolunda sıra değişikliği: davranış kaybı yok.
- Mesajlar Türkçe; COMP_BELOW_COLLECTED kodunu ayrıştıran istemci yok (src/Clients'ta 0 sonuç).
- B1 (Orta, açık): void yolu ödeme-yolda (Pending/Unknown/ReconciliationRequired) kontrolünü yapmıyor; comp yapıyor (CompWhilePaymentInFlightException). Ödeme sonradan onaylanırsa tahsisat, ceiling kontrolü nedeniyle reddedilir; bu da tahsil edilmiş ama eşleşmemiş bir ödeme durumu yaratabilir. Bu görevin planı (tahsil edilmiş tutar ve indirim) dışında; takip görevi gerekir. Değiştirilmedi.
- Doğrulanamadı: SentItemVoidMoneyHttpTests bu incelemede koşulmadı (koşu RESULT.md'de).

## qa-uctan-uca-akis (kod okuma; testler bu incelemede koşulmadı)

- (a) Kasiyer iptali: kontrol yazmalardan önce, ret durumunda hiçbir yazma kalmıyor. Bulgu yok.
- (b) Garson iptali: EnsureVoidableAsync grant açılmadan önce çalışıyor. Bulgu yok.
- (c) Açık, takip: onaylı grant, gerçek iptal kontrolde reddedilirse Granted kalıyor. Grant servisinde tüketme kavramı yok. Bu değişiklikle yeni bir durum (önceden kontrol yoktu); takip görevi gerekir.
- (d) Idempotency: kayıtlı sonuç kontrolden önce dönüyor. Bulgu yok.
- (e) Ödemeli hesap mesajı: Paid hesapta void BILL_NOT_MODIFIABLE döner; iade yönlendirmesi yok. Eski davranış, takip notu.
- Açık, takip: sonuçlanmamış ödeme (Pending/Unknown/ReconciliationRequired) kontrolü void yolunda yok (B1 ile aynı). Ayrı görev gerekir.
- İade ile çelişki: doğrulanamadı; V1-RMD-1284 kapsamı.
