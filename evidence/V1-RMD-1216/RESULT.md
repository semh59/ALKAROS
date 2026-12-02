# V1-RMD-1216 sonuç

Baseline: 12f4942e4 (InProgress). Plan commit: 29061e55f.

## Değişen yollar (allowlist, Sınırlı ek dahil)

- src/Clients/Cashier/wwwroot/payments/cash-session/cash-session.js: `DRAWER_NOT_OPENED` sabiti; `state.error = DRAWER_NOT_OPENED + warning`.
- src/Clients/Cashier/wwwroot/payments/split-payment/split-payment.js: aynı adlı sabit; drawer-notice aynı metni kullanır.
- tests/Clients/StaticApps/split-payment-drawer-notice.test.js: NOTICE yeni metin.
- tests/Clients/StaticApps/cash-session-no-sale.test.js: birleşik hata metni (uyarı dahil) tek `toContain`.
- docs/qa/device-browser-test-plan.md, docs/operations/yazici-test-ortami.md (3 yer), docs/operations/pilot/kasiyer-hizli-baslangic.md (22. satır): yeni metin.

Metin: "Çekmece açılamadı; elle açın ve yazıcı bağlantısını kontrol edin."

Not: `plan/v1/remediation/V1-RMD-1139-...` (başka görev) eski ifadeyi ("Çekmece açılamadı, elle açın") tutuyor; bu görevin sahipliğinde değil, değiştirilmedi.

## Kanıtlar

- Kırmızı: red-vitest.txt: 3 başarısız (eski metin).
- Yeşil: green-vitest.txt: 26/26, exit 0.
- Mutasyonlar (cp + cmp geri alma; mutation-log.txt hepsi restored):
  - M1 split sabiti eski metin → 2 kırmızı (mut-M1-split-old-wording.txt)
  - M2 cash sabiti eski metin → 1 kırmızı (mut-M2-cash-old-wording.txt)
  - M3 uyarı eki atılır (`state.error = DRAWER_NOT_OPENED`) → 1 kırmızı (mut-M3-warning-dropped.txt)
- Grep: grep-after.txt (plan ve evidence dışında yalnız yeni metin).
- Client build gate: client-build-gate.txt, exit 0 (son kod ile).

## Kalan riskler

- Split ekranında uyarı bilgi notu (role=status), cash ekranında hata alanı; metin aynı, kanal farklı (önceden de böyleydi).
- Eski metin V1-RMD-1139 plan dosyasında kaldı (başka görev).
