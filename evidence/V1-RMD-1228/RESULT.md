# V1-RMD-1228 sonuç

- Baseline: edbbda3b0 (InProgress, yalnız plan dosyası).
- Değişen yol: `docs/operations/yazici-test-ortami.md` yalnız satır 66. Eski cümle: "₺ davranışı bilinen bir üründür (bkz. §3)". Yeni cümle: "₺ `TL` olarak basılır (bkz. §3)".
- Doğrulama:
  - Önce tarama (`doc-scan-before.txt`): satır 66 eski ifadeyi içeriyordu.
  - Sonra tarama (`doc-scan-after.txt`): "bilinen bir üründür" eşleşmesi yok (grep çıkış kodu 1); satır 66 yeni metni gösteriyor.
  - `diff.txt`: tek satır değişikliği.
  - Atıf: §3 "Bilinen cihaz farkları" başlığı altındaki satır 89 ₺ → TL davranışını anlatıyor, `bkz. §3` doğru.
  - Kod tutarlılığı: `EscPosEncoding.ToPrintable` ₺'yi TL'ye çevirir ve `Encode` bunu kullanır.
  - `plan-audit-validate.txt`: 0 hata, 0 uyarı. `consistency-audit.txt`: clean.
- Kalan risk: yok bu belge için. Gerçek yazıcı çıktısı donanımda doğrulanmadı; belge yalnız kod davranışını anlatır. ASCII harf eşlemesi (EscPosEncoding.cs:23) Ç→C, ç→c biçiminde büyük/küçük harfi korur, sorun değildir.
