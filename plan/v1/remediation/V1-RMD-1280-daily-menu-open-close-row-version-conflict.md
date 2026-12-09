# V1-RMD-1280 - Günlük menü aç/kapat güncellemesinde satır sürüm koşulu ve 409 çakışma yanıtı

- Task ID: V1-RMD-1280
- Status: InProgress
- Assignee: claude-code-session_019vXeYXaBqRzc452EPJbuxS
- Work type: remediation
- Surface state: Existing

## Goal

Günlük menü açma ve kapatma (`DailyMenuService.OpenDailyMenuAsync` / `CloseDailyMenuAsync`) kaydı okuyup bellekte
durum değiştirdikten sonra `PostgresDailyMenuRepository.UpdateAsync` ile yazar; güncelleme `row_version` koşulu
içermez. İki eşzamanlı yönetici aynı sürümü okursa, kapanmış bir menü ikinci yöneticinin eski kopyasıyla yeniden
açılabilir. Güncelleme okunan sürüme koşullanır; kaybeden yazma `DailyMenuConcurrencyException` fırlatır ve API
409 `CONCURRENCY_CONFLICT` ile Türkçe mesaj döner. Desen: `PostgresProductRepository` ve
`PostgresCashSessionRepository` (`WHERE ... AND row_version = @expected_row_version`).

## Owned surface

- `plan/v1/remediation/V1-RMD-1280-daily-menu-open-close-row-version-conflict.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1280/**`
- Sınırlı ek — aşağıdaki yollar başka görevlerin sahipliğindedir; bu görev yalnız listelenen değişikliği yapar (geri-tik olmadan):

  - src/Modules/Menu/DailyMenuLifecycle/IDailyMenuRepository.cs (V11-MNU-001 sahipliğinde; yalnız `UpdateAsync(DailyMenu, int expectedRowVersion, CancellationToken)` imzası)
  - src/Modules/Menu/DailyMenuLifecycle/PostgresDailyMenuRepositories.cs (V11-MNU-001 sahipliğinde; yalnız günlük menü `UpdateAsync` SQL'i: `AND row_version = $9` ve 0 satırda `DailyMenuConcurrencyException`; item repository'ye dokunulmaz)
  - src/Modules/Menu/DailyMenuLifecycle/DailyMenuService.cs (V11-MNU-001 sahipliğinde; yalnız Open ve Close içinde mutasyon öncesi `RowVersion` okunup `UpdateAsync`'e geçirilmesi)
  - src/Modules/Menu/DailyMenuLifecycle/Exceptions.cs (V11-MNU-001 sahipliğinde; yalnız `DailyMenuConcurrencyException : DailyMenuException` sınıfı)
  - tests/Modules/Menu/DailyMenuLifecycle/DailyMenuLifecycleDomainTests.cs (V11-MNU-001 sahipliğinde; yalnız `FakeDailyMenuRepository.UpdateAsync` yeni imzası)
  - tests/Modules/Menu/DailyMenuLifecycle/DailyMenuLifecycleDatabaseTests.cs (V11-MNU-001 sahipliğinde; yalnız eşzamanlı Open/Close kayıp yazma testi)
  - src/Host/Composition/Errors/ApiErrorCatalog.cs (V1-RMD-1134 sahipliğinde; yalnız `DailyMenuConcurrencyException` için 409 `CONCURRENCY_CONFLICT` kolu)
  - tests/Host/Errors/ApiErrorCatalogTests.cs (V1-RMD-1134 sahipliğinde; yalnız yeni hata için katalog satırı)

## In scope

1. Kırmızı (DB testi, kodu değiştirmeden önce): aynı Draft menü iki kopyayla okunur; A açar ve kapatır; B'nin eski kopyası açmayı dener. Mevcut kodda B yazması kabul edilip menü `Open` durumuna döner (test bunu yakalar).
2. `IDailyMenuRepository.UpdateAsync` okunan sürümü alır; SQL `row_version = expected` koşulu içerir; 0 satır = `DailyMenuConcurrencyException` (kayıp yazma).
3. Yeşil: kayıp yazma 409 hatası verir, DB durumu Closed kalır; sıralı Open/Close ve domain testleri geçer; fake repository yeni imzaya uyarlanır.
4. Hata kataloğu: `DailyMenuConcurrencyException` -> 409 `CONCURRENCY_CONFLICT`, Türkçe mesaj: "Günlük menü başka bir işlem tarafından değiştirildi. Sayfayı yenileyip tekrar deneyin."
5. Mutasyonlar (cp yedek, değişiklik, test, cp geri alma, cmp): (a) SQL'den `row_version` koşulunu kaldır, (b) servis `RowVersion` değerini mutasyon sonrası değer olarak geçirsin.

## Out of scope

- Ürün kalemi (`DailyMenuItem`) güncellemeleri ve item repository'si.
- Şema ve migration (`row_version` sütunu zaten var).
- Önyüz değişikliği; 409 mesajı mevcut hata gösterim yolunda çıkar.
- Oluşturma (`CreateDailyMenuAsync`) yolu.

## Dependencies

- V11-MNU-001
- V1-RMD-1134

## Acceptance evidence

- Kırmızı: `evidence/V1-RMD-1280/red-*.txt`; eşzamanlı kayıp yazma testi, kodu değiştirmeden önce, menüyü yeniden açık durumda gösterir (exit code kayıtlı).
- Yeşil: `ALKAROS.Menu.DailyMenuLifecycle.Tests.csproj` ve `ALKAROS.Host.Errors.Tests.csproj` `dotnet test --no-build` exit 0; gerçek çıktı `evidence/V1-RMD-1280/` altında.
- Mutasyonlar: (a) ve (b) için hedefli testler kırmızı; cp geri alma ve cmp eşit.
- `evidence/V1-RMD-1280/RESULT.md` ve `REVIEWS.md`: `qa-veritabani` ve `qa-backend` bağımsız salt okunur incelemeleri, gerçek çıktıdan.
- `python tools/plan-audit/plan_audit_tool.py validate` çıktısı, "Validation errors" satırı dahil.
- Semih senaryosu: iki yönetici aynı günlük menüyü aynı anda kapatıp açmaya çalışır; kapatılmış menü açık görünmez, ikinci istek 409 mesajı alır.

## Handoff

- None
