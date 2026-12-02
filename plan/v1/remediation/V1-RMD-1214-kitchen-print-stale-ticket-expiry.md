# V1-RMD-1214 - Mutfak yazdırma: 2 saatten eski fişler yazıcıya gönderilmez

- Task ID: V1-RMD-1214
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Planned

## Goal

Yazıcı ilk tanımlandığında kuyrukta biriken eski mutfak fişleri yazıcıya gönderilmez. Mutfak fişinin oluşturulma zamanından (`kitchen.kitchen_tickets.created_at`) itibaren 2 saatten eski ve henüz gönderilmemiş yazdırma işleri `Expired` (Süresi geçti) durumuna alınır; yazıcıya gönderilmez, mutfak/yönetim ekranında görünür. Yeni oluşan fişler normal basılır. Ürün kararı: Semih, 2026-12-02 tarihli kasa denemesinde (97 eski fiş) "2 saatten eski basılmasın" dedi.

Pencere fiş zamanına bağlanır, iş kaydı zamanına değil; yazıcı sonradan tanımlanınca yeni iş kayıtları taze görünse bile eski fişler basılmaz. Zaman `TimeProvider` ile okunur; `Thread.Sleep` yoktur.

## Owned surface

- `evidence/V1-RMD-1214/**`
- `database/migrations/V1/V1-RMD-1214/236-print-jobs-expired-status.up.sql`
- `database/migrations/V1/V1-RMD-1214/236-print-jobs-expired-status.down.sql`
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - tests/Host/Experience/KitchenOperations/KitchenPrintDispatchHostedServiceTests.cs (yalnız yeni süre testleri; bu dizin V1-RMD-082 sahipliğinde, yeni dosya ayrı csproj gerektirir)
  - src/Modules/Kitchen/PrintQueue/PrintJob.cs (yalnız `Expire` geçişi)
  - src/Modules/Kitchen/PrintQueue/PrintQueueEnums.cs (yalnız `Expired` değeri)
  - src/Modules/Kitchen/PrintQueue/IPrintQueueRepository.cs (yalnız `ExpireStaleJobsAsync`)
  - src/Modules/Kitchen/PrintQueue/PrintQueueService.cs (yalnız `ExpireStaleJobsAsync` servis çağrısı)
  - src/Modules/Kitchen/PrintQueue/PostgresPrintQueueRepository.cs (yalnız Expired SQL'i ve durum eşlemesi)
  - src/Host/Experience/KitchenOperations/KitchenPrintDispatchHostedService.cs (yalnız pencere sabiti, TimeProvider, sweep çağrısı)
  - src/Host/Experience/KitchenOperations/KitchenOperationsStore.cs (yalnız `GetFailedPrintJobsAsync` durum filtresi)
  - src/Clients/PosTerminal/src/features/kitchen-operations/models.ts (yalnız `printJobStatusLabels` içine `Expired` satırı)
  - src/Clients/PosTerminal/src/features/kitchen-operations/KitchenOperationsWorkspace.tsx (yalnız süresi geçen iş için panel gösterimi; bağımlılık yok)
  - src/Clients/PosTerminal/src/features/kitchen-operations/KitchenOperationsWorkspace.test.tsx (yalnız süresi geçen iş etiketi testi)
  - database/MigrationComposition/order.json (yalnız `236` girdisi)
  - src/Host/Composition/Migrations/MigrationManifest.cs (yalnız `PhaseBMax`)
  - tests/Host/MigrationComposition/Manifest/ManifestTests.cs (yalnız migration id listesi, sayı ve son girdi)
  - docs/UI_STYLE_GUIDE.md (yalnız §2 terim tablosuna `Expired` satırı)

## In scope

1. Migration 236: `kitchen.print_jobs` durum kısıtına `Expired` eklenir (088 deseni: DROP CONSTRAINT, ADD CONSTRAINT). Down dosyası `Expired` satırlarını `Cancelled`'a çevirip eski kısıtı geri koyar.
2. `PrintJobStatus.Expired` (değer 9) ve `PrintJob.Expire(reason, now)`: yalnız `Pending` ve `Failed` durumlarından geçer; diğer durumlarda `InvalidPrintJobTransitionException`.
3. `IPrintQueueRepository.ExpireStaleJobsAsync(cutoff, now)` (Postgres): `UPDATE kitchen.print_jobs pj SET status='Expired' ... FROM kitchen.kitchen_tickets t WHERE t.id = pj.ticket_id AND pj.status IN ('Pending','Failed') AND t.created_at < @cutoff`. Kesim fişin `created_at` değeriyle karşılaştırılır.
4. `IPrintQueueService.ExpireStaleJobsAsync` bu metodu çağırır; `KitchenPrintDispatchHostedService` döngüde bridge'den sonra, dispatch'ten önce çağırır.
5. Pencere tek sabit: `KitchenPrintDispatchHostedService.StaleTicketWindow = TimeSpan.FromHours(2)`, XML doc ile belgeli. Zaman `TimeProvider` ctor parametresi (varsayılan `TimeProvider.System`) ile okunur.
6. `KitchenOperationsStore.GetFailedPrintJobsAsync` filtresi `('Failed','DeadLetter','Expired')` olur; süresi geçen işler panelde görünür.
7. `printJobStatusLabels`: `Expired: "Süresi geçti"`; `docs/UI_STYLE_GUIDE.md` §2 tablosuna aynı satır.
8. Yeniden yazdırma: Failed/DeadLetter/Expired için mevcut bir "yeniden yazdır" eylemi yok (yalnız Unknown teslimat kararı var). Yeni eylem eklenmez; RESULT.md'de risk olarak kaydedilir.
9. Testler (`KitchenPrintDispatchHostedServiceTests.cs` içinde yeni test metotları, gerçek Postgres): (a) 97 eski fiş senaryosu: üç saat önce oluşturulmuş açık fişler, sonra yazıcı kaydedilir, bridge + sweep + dispatch çalışır; fake transport çağrı sayısı 0, durum `Expired`; ardından yeni fiş basılır (1 gönderim). (b) Sınır: 1 saat 59 dakika basılır, 2 saat 1 dakika `Expired`. (c) Domain: `Leased`, `Printing`, `Printed`, `AwaitingOperatorReview` için `Expire` reddedilir. (d) Zaman yalnız `TimeProvider` ile ilerler.
10. Mutasyon (`cp` yedeği + `cmp` ile geri alma, en az 2 mutant): M1 kesim `t.created_at` yerine `pj.created_at` → 97 testi kırmızı; M2 `StaleTicketWindow` 3 saat → sınır testi kırmızı; M3 sweep çağrısının kaldırılması → 97 testi kırmızı.
11. Migration 236 ileri/geri/ileri kanıtı boş veritabanında.

## Out of scope

- Manuel yeniden yazdırma eylemi (yoksa eklenmez).
- Yazıcı sürücüsü, ESC/POS biçimi, TCP taşıma kodu (`TcpEscPosPrinterTransport.cs`).
- Ekran metinlerindeki İngilizce uyarılar (V1-RMD-1215).
- Yazıcı adresi doğrulaması (V1-RMD-1217).

## Dependencies

- None

## Acceptance evidence

1. Kırmızı: 97 eski fiş testi ve sınır testi, uygulama değişikliği yokken exit code 0 değildir (`evidence/V1-RMD-1214/red-*.txt`).
2. Yeşil: `dotnet test --no-build --filter` ile `KitchenPrintDispatchHostedServiceTests` (yeni ve mevcut metotlar) exit code 0; `KitchenOperationsWorkspace.test.tsx` vitest exit code 0.
3. Derleme: `dotnet build` exit code 0; `src/Clients/PosTerminal/**` değiştiği için `node tools/client-build-gate/clientBuildGate.js --base <başlangıç commit'i>` exit code 0.
4. Migration 236 up/down/up boş veritabanında exit code 0.
5. Mutasyon M1, M2, M3 kırmızı; her biri `cmp` ile geri alınmış.
6. Manuel senaryo: yazıcıyı kapalı tut, iki fiş ver, üç saat sonra (test saatinde) yazıcıyı tanımla; eski fiş "Süresi geçti" görünür, yazıcıya gönderilmez; yeni fiş basılır.
7. Allowlist diff kontrolü, plan-audit ve consistency-audit temiz; iki bağımsız qa incelemesi `evidence/V1-RMD-1214/REVIEWS.md`.

## Handoff

- None
