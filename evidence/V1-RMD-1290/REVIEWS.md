# V1-RMD-1290 bağımsız incelemeler (commit 6f6eb1a7d)

## qa-backend (salt okunur)
Bulgu yok (yalnız düşük gözlemler). Sıra: kilit, kontrol, sonra yazma; istisna transaction'ı commit etmeden bırakıyor. BillHasPaymentInFlightAsync tek EXISTS; yanlış pozitif yok. billContext null iken atlama doğru. Comp yolu değişmedi.
- Düşük: void'de in-flight kontrolü, fazla tahsilat kontrolünden önce; comp'ta sonra. İkisi de 409 ve güvenli, yalnız tutarsız.
- Düşük: istisna adı Comp içeriyor; kod sabit tutuldu, davranışı etkilemiyor.

## qa-uctan-uca-akis (salt okunur)
Ana senaryo doğru: 409 COMP_PAYMENT_IN_FLIGHT, kalem Active, mutfak bileti, stok, audit yazılmıyor. Ekranlar sunucunun Türkçe mesajını gösteriyor.
- Orta (açık, kapsam boşluğu): test yalnız Pending'i sınıyor. Unknown ve ReconciliationRequired aynı predicate ile kapsanıyor ama testle kanıtlı değil. Ayrı test görevi gerekir.
- Düşük (açık, önceden bilinen): yönetici onayı verilmiş iptal 409 alırsa onay anahtarı siliniyor; yeniden denemede yeni onay isteniyor. Ayrı görev.
- Düşük (fırsat): 409 mesajı kullanıcıya ne yapacağını söylemiyor. Ayrı görev.
- Düşük (açık): billContext null iken kontrol atlanıyor; hesap tutarı değişmediği için kabul edilebilir.

Açık maddeler bu görevin kabul koşullarını karşılamıyor ve ayrı görev olarak kaydedilir.
