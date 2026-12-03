# V1-RMD-1242 sonuç

Kök neden: `RecordPhysicalCountAsync` doğrulamayı yalnız `delta != 0` dalında yapıyordu. Delta 0 iken okuma ile işlem arasında gelen bir satış bakiyeyi düşürür; sayım kaydı yazılır, hata oluşmazdı (V1-RMD-741 bu boşluğu bırakmıştı).

Son tasarım (`src/Modules/Inventory/PhysicalCounts/PhysicalCountService.cs`):
- delta 0: satır kilidi (`AcquireOnHandLockAsync`) alınır, commit edilmiş bakiye yeniden okunur (satır yoksa 0). Bakiye satırı oluşturulmaz.
- delta != 0: hareket eklenir, `TryApplyGuardedOnHandDeltaAsync` uygulanır.
- Her iki dalda sonuç sayılan miktara eşit değilse `PhysicalCountBalanceGuardFailedException` (işlem geri alınır).

Plan sapması (dürüst kayıt): plan "In scope 2" delta 0 için de `TryApplyGuardedOnHandDeltaAsync` çağrılmasını öngörüyordu. Uygulamada bu, ilk incelemede bulunan yan etkiyi (satırı olmayan kalemde 0'lık bakiye satırı açılması; stok konumu 409 kuralı ve kritik stok raporu bu satırı görür) doğurduğu için kullanılmadı. Plan gövdesi baseline sonrası değiştirilemediğinden bu sapma yalnız burada kayıtlıdır.

Kanıt (gerçek exit code):
- `iteration1/red.log`: düzeltme öncesi 1 başarısız (yeni yarış testi, "no exception was thrown"), 11 başarılı.
- `green.log`: `ALKAROS.Inventory.PhysicalCounts.Tests` 14/14, exit 0 (PostgreSQL port 55432).
- `iteration1/build-host-inventory.log`, `iteration1/host-physical-count.log`: Host envanter testleri `PhysicalCount` filtresiyle 3/3, exit 0 (ilk iterasyonda koşuldu; son servis değişikliğinden sonra yeniden koşulmadı, bkz. residual).
- `mutation-m1.log`: sıfır-delta karşılaştırması kapalı -> yarış testi kırmızı, exit 1; cp ile geri alındı, cmp aynı.
- `mutation-m2.log`: sıfır-delta satır kilidi kaldırılınca `AZeroCountWaitsForAnUncommittedMovementAndRollsBackWhenItCommits` kırmızı (bekleme görülmedi), exit 1; cp ile geri alındı, cmp aynı.
- `task-scope.txt`: OK, exit 0. `plan-audit.txt`: 0 hata, 0 uyarı, exit 0. `consistency-audit.txt`: clean, exit 0.
- `diff.patch`, `sha256.txt`: iki dosya.

Kalan sınırlar:
- Host envanter testleri son kod değişikliğinden sonra yeniden koşulmadı; yalnız servis ve Module testi değişti, çağrı sözleşmesi aynı.
- Kilitsiz yazıcılar (`PostgresStockBalanceRepository` bazı yazma yolları) sıfır-delta yolunda beklenmez; kapsam dışı.
- Mevcut bazı testler zayıf (`Task.Delay(50)`, `count(*)` `NotBeNull`); kapsam dışı.
- `actual-vs-theoretical` ve iş günü penceresi V1-RMD-1243 kapsamındadır.
