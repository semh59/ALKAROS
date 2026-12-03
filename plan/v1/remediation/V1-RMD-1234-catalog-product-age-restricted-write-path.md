# V1-RMD-1234 - Ürünün "18 yaş sınırlı" bayrağının katalog yönetiminden yazılabilmesi

- Task ID: V1-RMD-1234
- Status: Blocked
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

F0027 doğrulandı: `catalog.products.is_age_restricted` kolonu (migration 084, varsayılan false) yalnız okunuyor; `src/` ve `database/` içinde yazan katalog yolu, API alanı ve PosTerminal ekranı yoktur. Sonuç: 18+ ürün hiç işaretlenemez ve mutfak bilet uyarısı (`KitchenOperationsWorkspace.tsx`, bilet kalemi `IsAgeRestricted`) hiç çıkmaz. Ürün sahibinin 18+ bayrağı kararına uygun olarak: mevcut `POST /api/v1/management/catalog/products/{productId}/details` uç noktasına (yönetici yetkisi, ürün düzenleme ile aynı) isteğe bağlı `IsAgeRestricted` alanı eklenir; null gönderilirse saklı değer korunur (`AllowsHalfPortion` ile aynı desen). Ürün ekranında düzenleme formuna "18 yaş sınırlı" işaretleme kutusu eklenir. Bayrağın mutfak yolu zaten `KitchenOrderSubmissionDispatcher.ResolveAgeRestrictedProductIdsAsync` ile okunduğu için değişmez; bu görevde yazma yolu ve uçtan uca doğrulama (API yazar → sipariş → mutfak bileti bayrağı) kanıtlanır.

## Owned surface

- `evidence/V1-RMD-1234/**`
- `plan/v1/remediation/V1-RMD-1234-catalog-product-age-restricted-write-path.md` (yalnız Status ve Assignee satırları)
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/Modules/Catalog/ProductCatalog/Product.cs (V1-RMD-076 sahipliğinde; yalnız `IsAgeRestricted` özelliği, kurucu parametresi ve `WithIsAgeRestricted`)
  - src/Modules/Catalog/ProductCatalog/PostgresProductRepository.cs (V1-RMD-076 sahipliğinde; yalnız `is_age_restricted` kolonunun okunması ve yazılması)
  - src/Host/Experience/Catalog/CatalogManagementContracts.cs (V1-RMD-800 sahipliğinde; yalnız `ProductV1` ve `UpdateProductDetailsV1`)
  - src/Host/Experience/Catalog/CatalogManagementStore.cs (V1-RMD-059 sahipliğinde; yalnız `UpdateProductDetailsAsync` ve ürün eşlemesi)
  - src/Clients/PosTerminal/src/features/catalog/models.ts (V1-RMD-437 sahipliğinde; yalnız ürün tipindeki alan ve güncelleme tipi)
  - src/Clients/PosTerminal/src/features/catalog/CatalogWorkspace.tsx (V1-RMD-368 sahipliğinde; yalnız ürün formu ve kaydetme çağrısı)
  - src/Clients/PosTerminal/src/features/catalog/CatalogWorkspace.age-restricted.test.tsx (yeni dosya; bu görevin istemci testleri)
  - tests/Host/Experience/Catalog/CatalogManagementHttpTests.cs (V1-RMD-119 sahipliğinde; yalnız yeni test metotları)
  - tests/Host/Experience/Catalog/ALKAROS.Host.Experience.Catalog.Tests.csproj ve tests/Host/Experience/Catalog/packages.lock.json (değişmesi beklenmez)
  - tests/Modules/Catalog/ProductCatalog/PostgresRepositoryTests.cs (V1-RMD-076 sahipliğinde; yalnız yeni okuma-yazma testi)
  - tests/Modules/Kitchen/TicketLifecycle/KitchenOrderSubmissionDispatcherTests.cs (V1-RMD-137 sahipliğinde; yalnız bayrağı açık ürünün mutfak biletinde işaretlendiğini doğrulayan yeni test)

## In scope

1. Kırmızı testler (düzeltme öncesi başarısız olmalıdır):
   - Host: `POST .../products/{id}/details` ile `IsAgeRestricted: true` gönderilir → yanıt `IsAgeRestricted == true` ve veritabanı kolonu true; alan null gönderilirse saklı değer korunur; `false` gönderilince temizlenir.
   - Repository: yazılan bayrak aynı ürün okunduğunda geri gelir (PostgresRepositoryTests).
   - Kitchen: bayrağı açık ürün için `KitchenOrderSubmissionDispatcher` oluşturduğu bilet kaleminde `IsAgeRestricted == true` üretir.
   - İstemci: "18 yaş sınırlı" kutusu düzenleme formunda işaretli gelir ve kaydetmede `ageRestricted` boolean olarak gönderilir (Vitest, CatalogWorkspace.age-restricted.test.tsx).
2. Düzeltme: `Product` aggregate'i alanı taşır; `PostgresProductRepository` okur ve yazar; `CatalogManagementStore.UpdateProductDetailsAsync` null-korur desenini izler; `ProductV1` alanı döner.
3. İstemci: `CatalogWorkspace.tsx` kutuyu ekler; etiket "18 yaş sınırlı" (Türkçe); kısa açıklama Türkçe; aynı düzenleme yetkisi (ürün düzenleme ekranı yöneticiye özel ise o kısıt korunur).
4. Yeşil: `ALKAROS.Host.Experience.Catalog.Tests` tamamı, `ALKAROS.Modules.Catalog`/ProductCatalog repository testleri, `ALKAROS.Modules.Kitchen` TicketLifecycle testleri, `tests/Architecture/ApiConventions` ve `tests/Architecture/ModuleBoundaries`; PosTerminal `CatalogWorkspace*` vitest ve `KitchenOperationsWorkspace.test.tsx`; exit code 0.
5. İstemci build kapısı: `node tools/client-build-gate/clientBuildGate.js --base <görev başlangıç commit'i>` exit code 0 (`evidence/V1-RMD-1234/`).
6. Mutasyon (cp yedeği, geri alma, cmp; en az 2):
   - M1: `UpdateProductDetailsAsync` içinde bayrak uygulaması kaldırılır → Host ve repository testleri kırmızı.
   - M2: kutu `ageRestricted` değerini gönderilmeyecek şekilde kaldırılır → istemci testi kırmızı.
7. Kanıt: `evidence/V1-RMD-1234/` altında kırmızı, yeşil, mutasyon, diff, allowlist, client build gate, plan-audit ve consistency-audit çıktıları; SHA256 özeti.

## Out of scope

- Yeni ürün oluşturma formuna (`POST /products`) bayrak eklenmesi; yalnız düzenleme yolu kapsamdadır, oluşturulan ürün varsayılan olarak false kalır.
- `is_age_restricted` kolonu için migration (084 zaten mevcut).
- Mutfak ekranı, fiş formatı ve NFC sipariş yolu (bu zaten `IsAgeRestricted` okuyor).
- Kimlik doğrulama ve yaş kontrolünün kendisi (ürün sahibi kararı: yalnız bayrak).
- Eski faturalanmış veya bilet kalemlerinin geriye dönük işaretlenmesi (bilet anlık görüntüsüdür, V1-RMD-137).

## Dependencies

- None

## Blocker

- Owned surface eksik (baseline öncesi doğrulandı): 216 (`allows_half_portion`) okuyup 084 (`is_age_restricted`) yüklemeyen 8 test csproj ve 4 elle migration listeleyen `.cs` dosyası; ürün listesi SELECT yolu; `Product.With*` yöntemlerinde bayrak aktarımı; `CatalogProduct` tipini kullanan iki istemci test fixture'ı. Bu eksiklikler committed görev gövdesine eklenemez.
- Yerine `V1-RMD-1237` (tam yüzey) açıldı; bu görev yürütülmez. Açılma koşulu: ancak yüzeyi tamamlanmış yeni bir plan ile yeniden planlanırsa çalıştırılır; 1237 kapandığında bu görev kapatılır.

## Acceptance evidence

1. Kırmızı: Host, repository, kitchen ve istemci testleri düzeltme öncesi başarısız (`evidence/V1-RMD-1234/red-*.txt`).
2. Yeşil: yukarıdaki test sınıfları exit code 0 (`evidence/V1-RMD-1234/green-*.txt`).
3. Client build gate exit code 0 (`evidence/V1-RMD-1234/client-build-gate.txt`).
4. Mutasyon M1 ve M2 kırmızı; cp yedeği ve cmp ile geri alındı (`evidence/V1-RMD-1234/mutation-*.txt`).
5. Allowlist diff, `plan_audit_tool.py validate` ve `consistency_audit.py` temiz; iki bağımsız qa incelemesi (`qa-frontend`, `qa-backend`) `evidence/V1-RMD-1234/REVIEWS.md` içinde.
6. Semih senaryosu: yönetici ürünü düzenleyip "18 yaş sınırlı" işaretler; o ürün siparişe girdiğinde mutfak biletinde uyarı görünür.

## Handoff

- None
