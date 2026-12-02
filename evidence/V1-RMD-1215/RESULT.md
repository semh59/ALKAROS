# V1-RMD-1215 sonuç

Baseline: 5644d4768 (InProgress). Plan commit: 29061e55f.

## Değişen yollar (allowlist, Sınırlı ek dahil)

- src/Clients/PosTerminal/src/features/kitchen-operations/models.ts: `unconfirmedDeliveryText` sabiti (Türkçe, operatör eylemi dahil).
- src/Clients/PosTerminal/src/features/kitchen-operations/KitchenOperationsWorkspace.tsx: belirsiz teslimat kartı artık `crashReason` yerine sabiti gösterir; import eklendi.
- src/Clients/PosTerminal/src/features/kitchen-operations/KitchenOperationsWorkspace.test.tsx: yeni test.

Plan sapması (dar): plan `printerDeliveryReasonText(reason)` yardımcısı diyordu. Parametre kullanılmadığı için (kullanılmayan kod yasağı) yardımcı yerine sabit yazıldı; davranış aynı: ham metin hiçbir koşulda ekrana çıkmaz.

## Davranış

- Ham yazıcı mesajı (İngilizce, yazıcı adresi içerebilir) ekrana basılmaz; yalnız log/veritabanında kalır.
- Gösterilen metin: "Yazıcıdan teslim onayı alınamadı. Fiş çıktıysa Reddet, çıkmadıysa Gerekçeli onay seçin." (kart düğmeleriyle uyumlu; inceleme bulgusu üzerine eylem cümlesi eklendi).

## Kanıtlar

- Kırmızı: red-vitest.txt: yeni test 1 başarısız (ham İngilizce gösteriliyordu), 76 geçti.
- Yeşil: final-vitest.txt: 77/77, exit 0 (son metinle).
- Mutasyonlar (sed + cmp geri alma; mutation-log.txt hepsi restored):
  - M1 ham crashReason gösteriliyor → kırmızı (mut-M1-raw-reason-shown.txt, 1 başarısız)
  - M2 sabit boş metin → kırmızı (mut-M2-empty-text.txt, 1 başarısız)
- Client build gate: client-build-gate.txt, exit 0 (lint --max-warnings=0, tsc ve vite build gate'in kapsamı).

## Kalan riskler

- Kartta gösterilen ticket kimliği (`compactId`) ham ID; fiş numarası değil (kapsam dışı, ayrı UX işi).
- "YAZICI KURTARMA" etiketi teknik terim (mevcut, değiştirilmedi).
- Yazıcı kağıt bitti durumu artık ekranda ayrı gösterilmiyor; ayrıntı yalnız log'da (ürün kararı gerekir).
