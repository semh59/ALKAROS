# V1-RMD-1214 sonuç

Baseline: 562ed214c (InProgress). Plan commit: 29061e55f.

## Değişen yollar (allowlist = plan Owned surface)

- database/migrations/V1/V1-RMD-1214/236-print-jobs-expired-status.{up,down}.sql (yeni)
- database/MigrationComposition/order.json (236 girdisi, phaseBRange.max 236)
- src/Host/Composition/Migrations/MigrationManifest.cs (PhaseBMax 236)
- src/Modules/Kitchen/PrintQueue/{PrintQueueEnums,IPrintQueueRepository,PrintQueueService,PostgresPrintQueueRepository}.cs
- src/Host/Experience/KitchenOperations/{KitchenPrintDispatchHostedService,KitchenOperationsStore}.cs
- src/Clients/PosTerminal/src/features/kitchen-operations/models.ts (Expired etiketi)
- src/Clients/PosTerminal/src/features/kitchen-operations/KitchenOperationsWorkspace.test.tsx (test)
- tests/Host/Experience/KitchenOperations/KitchenPrintDispatchHostedServiceTests.cs (4 yeni test)
- tests/Host/MigrationComposition/Manifest/ManifestTests.cs (236, sayı 235, son tablo)
- docs/UI_STYLE_GUIDE.md (Expired satırı)

Not: `PrintJob.cs` nihai diff'te yok (domain Expire metodu QA sonrası kaldırıldı; ölü kod olduğu için).

## Davranış

- Sweep (`ExpireStaleJobsAsync`): kesim `kitchen_tickets.created_at < now - 2 saat`; yalnız Pending ve Failed işler `Expired` olur.
- Dispatch sırası: bridge → RecoverExpiredLeases → ExpireStaleJobs → ProcessEligibleJobs. Recover önce, çünkü süresi dolmuş Leased işi Pending'e döndürüp aynı turda göndermeyi engeller (QA bulgusu, düzeltildi; M5 ile kanıtlı).
- Pencere: `KitchenPrintDispatchHostedService.StaleTicketWindow` (2 saat), tek sabit, XML doc'lu.
- Zaman: `TimeProvider` ctor parametresi (varsayılan TimeProvider.System).
- Yeniden yazdırma: Failed/DeadLetter/Expired için yeniden yazdırma eylemi yok; eklenmedi.

## Kanıtlar

- Kırmızı derleme: red-build.txt, exit 1, 8 hata (Expired, DispatchPassAsync yok).
- Dispatch yeşil: final-green-kitchen.txt (Kitchen filtresi): 100/100 geçti, exit 0. Dispatch sınıfı 9/9 (build-2 / green-dispatch-2).
- Manifest: green-manifest-tests.txt 17/17 (Host.Tests, ManifestTests) exit 0 (PhaseBMax düzeltmesinden sonra).
- Vitest: final-green-vitest.txt 76/76, exit 0.
- Migration 236 ileri/geri/ileri: migration-236-up-down-up.txt (boş DB, 088 durum listesiyle; tam şema yerine minimal tablo).
- Mutasyonlar (cp yedeği + cmp geri alma, hepsi restored: mutation-log-2.txt):
  - M1 sweep kesimi iş created_at (pj) → kırmızı 4 test (mut-M1-job-created-at-test.txt)
  - M2 pencere 3 saat → kırmızı 3 test (mut-M2-window-3h-test.txt)
  - M3 sweep çağrısı kaldırıldı → kırmızı 3 test (mut-M3-no-sweep-test.txt)
  - M4 durum filtresi genişletildi (Printed/Leased/AwaitingOperatorReview) → kırmızı 1 test (mut-M4-any-status-test.txt)
  - M5 sweep recover'dan önce → kırmızı 1 test (mut-M5-sweep-before-recover-test.txt)
  - M6 Expired etiketi silindi → vitest kırmızı 1 test (mut-M6-expired-label-vitest.txt)
- Mutasyon sonrası final derleme ve koşu: yukarıdaki final-* dosyaları (mutantlar geri alındıktan sonra).

## Kalan riskler

- Süresi geçen fişler mutfak panosunda açık fiş olarak kalır (fiş durumu değişmez, yalnız yazdırma işi Expired olur). Operatör bunları elle kapatmalı; otomatik kapanış yok.
- Expired işi yeniden yazdırmanın yolu yok; operatör mutfak fişini başka yolla vermelidir.
- Sunucu tarafında GetFailedPrintJobsAsync'in 'Expired' filtresini kilitleyen test yok (yalnız UI etiketi testli).
- "İkinci geçişte Expired işin yeniden gönderilmemesi" ayrıca test edilmedi (durum filtresi ve claim koşulu üzerinden dolaylı).
- Yazıcı yeni tanımlandığında test, gerçek 97 fişle değil, iki fişle (biri 2s30 eski) kilitleniyor; senaryo mantığı aynı.
- ALKAROS.Kitchen.PrintQueue.Tests projesine dokunulmadı; migration 236 orada elle seçilmiş migration listesinde yok (o testlerde Expired kullanılmıyor).
