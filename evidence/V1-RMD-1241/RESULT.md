# V1-RMD-1241 sonucu

- Görev: fark raporunun "Fark %" sütunu backend'in döndürdüğü oranı (0,25) 100 ile çarpıp gösterir (%25). Önceden "%0.25" basılıyordu.
- Kök neden: backend oranı (`PostgresMenuInventoryReportingService.cs:584`) ondalık olarak döndürür; istemci (`StockSection.tsx:139`) ölçek dönüşümü yapmıyordu. Test fixture'ı 25 kullanıyordu, hata gizleniyordu.
- Karar: düzeltme istemcide; backend sözleşmesi değişmedi.
- Plan commit: `b4b1b8a8c` (1240 ve 1241 birlikte). InProgress baseline: `6727134fd`.

## Değişiklik

- `StockSection.tsx`: "Fark %" hücresi `row.variancePercentage * 100` ile biçimleniyor.
- `StockSection.test.tsx`: fixture 0.25 oldu; "%25" hücre testi eklendi.

## Sonuçlar

- Kırmızı: `red-client.txt`, yeni test başarısız (1 başarısız, 16 başarılı).
- Yeşil: `green-client-management-stock.txt` 17/17; `green-lint.txt`, `green-typecheck.txt` exit 0 (çıkış kodu kayıtlı).
- Client build gate (`--base 6727134fd`): exit 0 (`client-build-gate.txt`).
- Mutasyon: M1 (ölçek kaldırıldı) 1 başarısız, cmp eşit geri alındı; M2 (`%` öneki kaldırıldı) 1 başarısız, cmp eşit geri alındı. İlk M2 denemesi uygulanamadı, log geçersizdi; yeniden yapıldı ve üzerine yazıldı.
- Allowlist: yalnız iki istemci dosyası, plan durum satırları ve `evidence/V1-RMD-1241/`.
- Plan-audit: 0 hata, 0 uyarı. Consistency-audit: clean. Task-scope: OK.
- İncelemeler: qa-backend bulgu yok; qa-frontend kritik/yüksek yok, kanıt eksiği (çıkış kodu) kapatıldı. Ayrıntı `REVIEWS.md`.

## Artık kalanlar

- Negatif oran `%-25` ve `%-0` biçimi (biçimleme kuralı, ayrı görev).
- `null` ve negatif oran için test yok (kabul koşulu istemiyor).
- Rapor tarih aralığı UTC gün sınırlarıyla gönderiliyor (`stockApi.ts:61`), iş günü 06:00 İstanbul sınırıyla uyumsuz; doğrulanmadı, ayrıca bakılmalı.
