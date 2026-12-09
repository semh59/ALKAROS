# V1-RMD-1280 sonuç kanıtı

Başlangıç commit'i (`--base`): f1225f0d6 (InProgress baseline). Kod commit'i: fd6642e81.

## Değişiklik

- `IDailyMenuRepository.UpdateAsync(menu, expectedRowVersion, ct)`: okunan sürüme koşullu yazma.
- `PostgresDailyMenuRepository.UpdateAsync`: `WHERE ... AND row_version = $9`; 0 satır = `DailyMenuConcurrencyException`.
- `DailyMenuService` Open/Close: mutasyon öncesi `RowVersion` okunup geçirilir.
- `Exceptions.cs`: `DailyMenuConcurrencyException : DailyMenuException`.
- `ApiErrorCatalog.cs`: 409 `CONCURRENCY_CONFLICT`, Türkçe mesaj.
- Testler: `AStaleOpenCannotReopenAMenuClosedByAnotherManager` (DB), fake imza, katalog satırı.
- Hash listesi: `fixed-files-sha256.txt`.

## Kırmızı, yeşil, mutasyon

| Kontrol | Sonuç | Kanıt |
|---|---|---|
| Kırmızı: stale yazma kabul ediliyor (kod öncesi) | exit 1, Value is null (istisna yok), DB'de Open'a dönüş | `red-stale-open-database.log` |
| Yeşil: Menu lifecycle tam | exit 0, 15/15 | `green-menu-lifecycle.log` |
| Yeşil: Host error catalog tam | exit 0, 239/239 | `green-host-errors.log` |
| M1 SQL'de sürüm koşulu kaldırıldı (`$9 = $9`) | exit 1, 1 başarısız / 5; cp geri alma + cmp eşit | `mutation-1-no-version-predicate.log` |
| M2 servis post-mutation sürümü geçirdi | exit 1, 2 başarısız / 5; cp geri alma + cmp eşit | `mutation-2-open-expected-postmutation.log` |

Build: iki test projesi `-m:1 -p:UseSharedCompilation=false` exit 0. Sonra `dotnet clean` ve `dotnet build-server shutdown`.

## Takip notları (düşük, bu görevde yapılmadı)

- Silinmiş kayıt 0 satır ile 409 dönüyor; servis önce okuyup 404 verdiği için pratikte etkisiz.
- Domain fake'i sürüm koşulunu uygulamıyor; servis okuma sırası için servis düzeyinde test yok.
