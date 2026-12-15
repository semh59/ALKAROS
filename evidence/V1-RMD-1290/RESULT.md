# V1-RMD-1290 sonuç

- Bulgu doğrulandı: /comp yolu BillHasPaymentInFlightAsync kontrol ediyor (OrderManagementEndpoints.cs:1213); sent-item void yolu etmiyordu.
- Kırmızı (3fbeb6ff5): AVoidWhileAPaymentOfTheBillIsStillPending... Expected Conflict, Actual OK (`red-filtered.log`).
- Yeşil: `green-filtered.log` 1/1; VoidSent tüm proje `regression-voidsent.log` 46/46; Comp tüm proje `regression-comp.log` 38/38.
- Mutasyon 1 (kontrol devre dışı, `if (false && ...)`): `mutation1.log` 1 başarısız; RESTORED_OK.
- Mutasyon 2 (kontrol ters, `if (!await ...)`): `mutation2.log` 1 başarısız; RESTORED_OK.
- Değişen kaynak: SentItemVoidStore.cs (EnsureKeepsMoneyAsync içinde kilitten sonra kontrol; mevcut CompWhilePaymentInFlightException yeniden kullanıldı), OrderManagementEndpoints.cs (409 COMP_PAYMENT_IN_FLIGHT mesajı genelleştirildi: "işlem yapılamaz"; kod değişmedi).
- Not: exception adı Comp içeriyor; kod sabit tutuldu, yeni görev gerekmez.
