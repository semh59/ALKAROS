# V1-RMD-1233 sonuç kaydı

Başlangıç baseline: 33ac83b6d (InProgress baseline). Hash'ler: sha256-final.txt.

## Değişen yollar (allowlist ile karşılaştırma, allowlist-diff.txt)
- src/Host/DualScreen/DualScreenApplication.cs (yalnız /api/v1/qr gövde sınırı bloğu)
- src/Host/Experience/NfcOrdering/NfcOrderingStore.cs (yalnız PlaceOrderAsync modifier adedi kontrolü)
- tests/Host/Experience/NfcOrdering/NfcOrderingHttpTests.cs (iki yeni test metodu)
- tests/Host/MigrationComposition/DualScreen/RelayRequestBodyLimitTests.cs (yeni dosya, 4 test)
- evidence/V1-RMD-1233/** (kanıt)
- plan/v1/remediation/V1-RMD-1233-...md (yalnız Status satırı)

Allowlist dışında değişiklik yok.

## Kırmızı
- F0169/F0171 (RelayRequestBodyLimitTests): 1 başarısız, 2 başarılı (red-body-limit-tests.txt; o sırada probe yolu 404 veriyordu, test sonradan echo endpoint'e bağlandı).
- F0192 (NfcOrderingHttpTests.AnExtraQuantityOverTheLineLimitIsRejectedAsAValidationError): 1 başarısız, 30 başarılı (red-nfc-tests.txt).

## Yeşil (son ağaç)
- NfcOrdering: 31/31, exit 0 (final-green-nfc-all.txt)
- RelayRequestBodyLimitTests: 4/4, exit 0 (final-green-body-limit.txt)
- AccessHardeningTests: 17/17, exit 0 (green-access-hardening.txt)
- QrOrdering Host: 35/35, exit 0 (green-qrordering.txt)
- ProductionExperienceCompositionTests 9/9 (green-production-composition.txt), TunnelRouteIsolationTests 12/12 (green-tunnel-isolation.txt), TableQrManagementHttpTests 10/10 (green-table-qr-management.txt)
- Build: 0 uyarı, 0 hata (build-final-*.txt)

Not: DualScreen ve diğer sınıflar tek tek filtreli çalıştırıldı, bellek kuralı gereği.

## Mutasyon (cp yedeği, geri alma, cmp; son testlerle)
- M1: chunked kontrolü atlanır (ContentLength null ise true). 1 başarısız, 3 başarılı (mutation-m1-final.txt). Geri alındı, cmp eşit.
- M2: NFC modifier adedi kontrolü kaldırılır. 1 başarısız, 30 başarılı (mutation-m2-final.txt). Geri alındı, md5 fix değeriyle eşit.
- M3: `request.Body = buffered;` silinir. 1 başarısız, 3 başarılı (mutation-m3-body-not-restored.txt). Geri alındı, cmp eşit.

## İnceleme
- qa-guvenlik-yetki: PASS (ilk turda 1 ön-var olan bulgu, kapsam dışı, aşağıda).
- qa-test-kalitesi: ilk turda FAIL (4 bulgu), düzeltmeler sonrası PASS.
Ayrıntı: REVIEWS.md.

## Bilinen kapsam notları / ayrı görev adayları
- /api/v1/nfc/... yollarında 8 KB gövde sınırı yok; eklenmedi (kapsam dışı, rapor bulgusu).
- ASP.NET rota eşleşmesi büyük/küçük harf duyarsızsa /API/V1/QR/... yolu origin/sınır kapısını atlayabilir (ön-var, güvenlik incelemesi bulgusu 1). Doğrulanmadı; ayrı görev gerekir.
- Eşzamanlılık/atomiklik testi bu görevde yok.
- Sapma: okuma sınırı MaxPayloadBytes + en fazla bir 1 KB parça (plan "+1 bayt" diyordu); ReadAsync RequestAborted almıyor. Üretim kodu değiştirilmedi.
