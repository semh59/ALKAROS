# V1-RMD-1288 sonuç

Baz: 8a7188d1a (InProgress). Fix: aca69c979. Değişen yollar: src/Host/Experience/Billing/BillMoneyGuard.cs (EnsureLineChangeKeepsCollectedAsync), src/Host/Experience/Orders/SentItemVoid/SentItemVoidStore.cs (kontrol ve BuildWasteLine), src/Host/Experience/Orders/OrderManagementEndpoints.cs (ikram yolu devri, mesajlar), tests/Host/Experience/Orders/VoidSent/SentItemVoidMoneyHttpTests.cs (yeni), tests/Host/Experience/Orders/VoidSent/ALKAROS.Host.Experience.Orders.VoidSent.Tests.csproj (beş migration).

## Kırmızı
- red-filtered.log (fikstür düzeltildikten sonra, kod değişmeden): 4 test, 1 geçti (kontrol), 3 başarısız, hepsi davranış farkı:
  - garson iptali: beklenen Conflict, gerçek Accepted (grant açıldı)
  - sabit indirimli iptal: beklenen Conflict, gerçek OK
  - tahsilatlı iptal: beklenen Conflict, gerçek OK
- Önceki kırmızı (a8ddda9bd, blocked-surface-proof.txt): csproj'da migration eksik olduğu için 42P01 hataları; bu fixture hatasıydı, V1-RMD-1288'de düzeltildi.

## Yeşil
- green-final-filtered.log: 4/4 geçti.
- regression-comp-filtered.log: ALKAROS.Host.Experience.Orders.Comp.Tests (OrderCompOn ve OrderManagementCompHttpTests sınıfları): 38/38 geçti.
- regression-voidsent-filtered.log: OrderManagementVoidSentHttpTests ve SentItemVoidMoney: 45/45 geçti.
- Bellek: whole-project koşusu yapılmadı; Comp ve VoidSent projeleri filtreli sınıf koşularıyla çalıştırıldı (bellek 3.19 GB iken).

## Mutasyonlar (cp yedek, değişiklik, test, cp geri alma, cmp)
- Mutasyon 1 (BillMoneyGuard: tahsilat kontrolü `if (false && ...)`): mutation1-test.log, 2 başarısız (öldü). cmp: RESTORED_OK.
- Mutasyon 2 (BillMoneyGuard: indirim hesabına boş liste): mutation2-test.log, 1 başarısız (öldü). cmp: RESTORED_OK.

## Açık sınırlar
- Ödeme iadesi kapsam dışı (V1-RMD-1284).
- ApiErrorCatalog.Default değişmedi: void ve ikram uç noktaları kendi Map fonksiyonunu kullanır.
- COMP_BELOW_COLLECTED ve COMP_PAYMENT_IN_FLIGHT kodları void yanıtında da döner (API sözleşmesi, mesajlar nötr).

## Açık takip (REVIEWS.md)
- Void yolunda sonuçlanmamış ödeme kontrolü yok (ikram yolu var).
- Ret durumunda onaylı grant Granted kalıyor.
- Paid hesapta void mesajında iade yönlendirmesi yok.
