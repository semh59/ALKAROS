# V1-RMD-1237 - Ürünün "18 yaş sınırlı" bayrağının katalog yönetiminden yazılabilmesi (tam yüzey)

- Task ID: V1-RMD-1237
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

V1-RMD-1234'ün yerine geçer. 1234 baseline öncesinde yüzey eksikliği nedeniyle (216 okuyup 084 yüklemeyen test projeleri, liste okuma yolu, istemci fixture tipleri, `With*` bayrak aktarımı) değiştirilemez; 1234 Planned olarak bırakılır.

F0027 doğrulandı: `catalog.products.is_age_restricted` kolonu (migration 084, varsayılan false) yalnız okunuyor; `src/` ve `database/` içinde yazan katalog yolu, API alanı ve PosTerminal ekranı yoktur. Sonuç: 18+ ürün hiç işaretlenemez ve mutfak bilet uyarısı (`KitchenOperationsWorkspace.tsx`, bilet kalemi `IsAgeRestricted`) hiç çıkmaz. Ürün sahibinin 18+ bayrağı kararına uygun olarak: mevcut `POST /api/v1/management/catalog/products/{productId}/details` uç noktasına (yönetici yetkisi, ürün düzenleme ile aynı) isteğe bağlı `IsAgeRestricted` alanı eklenir (JSON adı `isAgeRestricted`); null gönderilirse saklı değer korunur (`AllowsHalfPortion` ile aynı desen). Ürün listesi (`GET`) bayrağı döndürür; düzenleme formu bu listeden dolar. Ürün ekranında yalnız düzenleme modunda "18 yaş sınırlı" işaretleme kutusu gösterilir.

Bayrağın mutfak yolu zaten `KitchenOrderSubmissionDispatcher.ResolveAgeRestrictedProductIdsAsync` ile okunduğu için değişmez; bu görevde yazma yolu ve uçtan uca doğrulama (API yazar → sipariş → mutfak bileti bayrağı) kanıtlanır.

## Owned surface

- `evidence/V1-RMD-1237/**`
- `plan/v1/remediation/V1-RMD-1237-catalog-product-age-restricted-write-path-full-surface.md` (yalnız Status ve Assignee satırları)
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/Modules/Catalog/ProductCatalog/Product.cs (V1-RMD-076 sahipliğinde; yalnız `IsAgeRestricted` özelliği, kurucu parametresi, `WithIsAgeRestricted` ve mevcut tüm `With*` yöntemlerinin bayrağı taşıması; aksi halde Suspend/Restore bayrağı sessizce false yapar)
  - src/Modules/Catalog/ProductCatalog/PostgresProductRepository.cs (V1-RMD-076 sahipliğinde; yalnız `is_age_restricted` kolonunun okunması ve yazılması)
  - src/Host/Experience/Catalog/CatalogManagementContracts.cs (V1-RMD-800 sahipliğinde; yalnız `ProductV1` ve `UpdateProductDetailsV1`)
  - src/Host/Experience/Catalog/CatalogManagementStore.cs (V1-RMD-059 sahipliğinde; yalnız `UpdateProductDetailsAsync`, ürün listesi SELECT ve satır okuma, `ToDto(Product)`)
  - src/Clients/PosTerminal/src/features/catalog/models.ts (V1-RMD-437 sahipliğinde; yalnız `CatalogProduct` ve `CatalogProductDetailsInput` alanları ile ürün create tipindeki `Omit` listesi)
  - src/Clients/PosTerminal/src/features/catalog/CatalogWorkspace.tsx (V1-RMD-368 sahipliğinde; yalnız ürün formu ve kaydetme çağrısı)
  - src/Clients/PosTerminal/src/features/catalog/CatalogWorkspace.age-restricted.test.tsx (yeni dosya; dizin V1-RMD-076 wildcard'ı altında, bu görevin istemci testleri)
  - src/Clients/PosTerminal/src/features/catalog/CatalogWorkspace.test.tsx (katalog ekranı görevleri sahipliğinde; yalnız ürün fixture'ına `isAgeRestricted: false`, tip denetimi için)
  - src/Clients/PosTerminal/src/features/catalog/CatalogWorkspace.half-portion.test.tsx (V1-RMD-803 sahipliğinde; yalnız ürün fixture'ına `isAgeRestricted: false`, tip denetimi için)
  - tests/Host/Experience/Catalog/CatalogManagementHttpTests.cs (V1-RMD-119 sahipliğinde; yalnız yeni test metotları)
  - tests/Host/Experience/Catalog/ALKAROS.Host.Experience.Catalog.Tests.csproj (mevcut test projesi sahibi; yalnız `084-catalog-products-age-restricted.up.sql` `None Include` satırı, çünkü bu proje migration'ları elle listeler ve 084 yoktur)
  - tests/Modules/Catalog/ProductCatalog/PostgresRepositoryTests.cs (V1-RMD-076 sahipliğinde; yalnız yeni okuma-yazma testi ve `EnsureAgeRestrictedColumn` yardımcısı, `EnsureHalfPortionColumn` deseni)
  - tests/Modules/Kitchen/TicketLifecycle/KitchenOrderSubmissionDispatcherTests.cs (V1-RMD-137 sahipliğinde; yalnız bayrağı açık ürünün mutfak biletinde işaretlendiğini doğrulayan yeni test)
  - tests/Host/Experience/Orders/Comp/ALKAROS.Host.Experience.Orders.Comp.Tests.csproj (V1-BIL-005 test projesi; yalnız 084 `None Include` satırı)
  - tests/Host/Experience/Orders/Void/ALKAROS.Host.Experience.Orders.Void.Tests.csproj (V1-ORD-005 test projesi; yalnız 084 `None Include` satırı)
  - tests/Host/Experience/QrOrdering/ALKAROS.Host.Experience.QrOrdering.Tests.csproj (V12-CWB-001 test projesi; yalnız 084 `None Include` satırı)
  - tests/Modules/OnlineOrdering/AvailabilityPublishing/ALKAROS.OnlineOrdering.AvailabilityPublishing.Tests.csproj (V12-ONL-005 test projesi; yalnız 084 `None Include` satırı)
  - tests/Modules/OnlineOrdering/AvailabilityPublishing/AvailabilityPublicationTests.cs (V12-ONL-005; yalnız elle listelenen migration dizisine 084 eklenmesi)
  - tests/Modules/OnlineOrdering/CatalogPublishing/ALKAROS.OnlineOrdering.CatalogPublishing.Tests.csproj (V12-ONL-004 test projesi; yalnız 084 `None Include` satırı)
  - tests/Modules/OnlineOrdering/CatalogPublishing/CatalogPublicationTests.cs (V12-ONL-004; yalnız elle listelenen migration dizisine 084 eklenmesi)
  - tests/Modules/OnlineOrdering/Yemeksepeti/OrderNormalization/ALKAROS.OnlineOrdering.Yemeksepeti.OrderNormalization.Tests.csproj (V12-ONL-002 test projesi; yalnız 084 `None Include` satırı)
  - tests/Modules/OnlineOrdering/Yemeksepeti/OrderNormalization/YemeksepetiOrderNormalizerTests.cs (V12-ONL-002; yalnız elle listelenen migration dizisine 084 eklenmesi)
  - tests/Modules/OnlineOrdering/Yemeksepeti/ProductMapping/ALKAROS.OnlineOrdering.Yemeksepeti.ProductMapping.Tests.csproj (V12-MAP-001 test projesi; yalnız 084 `None Include` satırı)
  - tests/Modules/OnlineOrdering/Yemeksepeti/ProductMapping/ProductMappingTestDatabase.cs (V12-MAP-001; yalnız elle listelenen migration dizisine 084 eklenmesi)

Migration yok; 084 zaten mevcut. Ürün SELECT'i `is_age_restricted` okuduğu için, `allows_half_portion` (216) okuyan ve 084'ü hiç yüklemeyen her test veritabanına 084 eklenir: yukarıdaki 8 csproj ve 4 elle listeleyen `.cs` dosyası. `Fixtures/sql` dizinini sıralı okuyan `CatalogApiTestDatabase` yalnız csproj satırıyla değişir. 084 içeren Host ve Kitchen test projeleri değişmez.

## In scope

1. Kırmızı testler (düzeltme öncesi başarısız olmalıdır):
   - Host: `POST .../products/{id}/details` ile `IsAgeRestricted: true` gönderilir → yanıt `IsAgeRestricted == true` ve veritabanı kolonu true; alan null gönderilirse saklı değer korunur; `false` gönderilince temizlenir.
   - Host liste: `GET` ürün listesi yazılan bayrağı `isAgeRestricted` olarak döndürür (CatalogManagementHttpTests).
   - Repository: yazılan bayrak aynı ürün okunduğunda geri gelir; `Suspend()` ve `WithDetails` sonrası bayrak korunur (PostgresRepositoryTests).
   - Kitchen: bayrağı açık ürün için bilet kaleminde `IsAgeRestricted == true` üretilir. Dispatcher bayrağı zaten SQL ile okuduğu ve bu test kataloğu referans etmediği için bu test düzeltme öncesi de yeşil beklenir; regresyon kanıtıdır.
   - İstemci: "18 yaş sınırlı" kutusu düzenleme formunda işaretli gelir ve kaydetmede `isAgeRestricted` boolean olarak gönderilir (Vitest, CatalogWorkspace.age-restricted.test.tsx).
2. Düzeltme: `Product` aggregate'i alanı taşır; mevcut tüm `With*` yöntemleri (`WithAvailability`, `WithPrepTimeMinutes`, `WithAllowsHalfPortion`, `WithDetails`) alanı yeni örneğe aktarır; `PostgresProductRepository` okur ve yazar; `CatalogManagementStore.UpdateProductDetailsAsync` null-korur desenini izler (`WithIsAgeRestricted` yalnız değer varsa çağrılır); ürün listesi SELECT'i ve `ProductV1` eşlemesi alanı döner.
3. İstemci: `CatalogWorkspace.tsx` kutuyu yalnız düzenleme modunda (`editing` doluyken) gösterir; oluşturma formu kutuyu göstermez, çünkü `CreateProductV1` bayrağı taşımaz ve işaret sessizce düşer. Kutu mevcut `catalog-form__check` işaretlemesini kullanır (`catalog.css` yüzeyde değildir); etiket "18 yaş sınırlı" (Türkçe); kısa açıklama Türkçe; aynı düzenleme yetkisi (ürün düzenleme ekranı yöneticiye özel ise o kısıt korunur). `models.ts`: `CatalogProduct.isAgeRestricted: boolean` (zorunlu), `CatalogProductDetailsInput.isAgeRestricted?: boolean`, create tipindeki `Omit` listesine `isAgeRestricted` eklenir. `catalogApi.ts` gövdeyi olduğu gibi gönderdiği için değişmez.
4. Yeşil: `ALKAROS.Host.Experience.Catalog.Tests` tamamı, `ALKAROS.Catalog.ProductCatalog.Tests` repository testleri, `ALKAROS.Kitchen.TicketLifecycle.Tests` dispatcher testleri, 8 csproj'un etkilenen test sınıfları, `tests/Architecture/ApiConventions` ve `tests/Architecture/ModuleBoundaries`; PosTerminal `CatalogWorkspace*` vitest, `catalogApi.test.ts` ve `KitchenOperationsWorkspace.test.tsx`; exit code 0.
5. İstemci build kapısı: `node tools/client-build-gate/clientBuildGate.js --base <görev başlangıç commit'i>` exit code 0 (`evidence/V1-RMD-1237/`).
6. Mutasyon (cp yedeği, geri alma, cmp; en az 2):
   - M1: `UpdateProductDetailsAsync` içinde bayrak uygulaması kaldırılır → Host ve repository testleri kırmızı.
   - M2: kutu `isAgeRestricted` değerini gönderilmeyecek şekilde kaldırılır → istemci testi kırmızı.
   - M3: `Product.WithAvailability` içinde bayrak aktarımı kaldırılır → repository Suspend testi kırmızı.
7. Kanıt: `evidence/V1-RMD-1237/` altında kırmızı, yeşil, mutasyon, diff, allowlist, client build gate, plan-audit ve consistency-audit çıktıları; SHA256 özeti.

## Out of scope

- Yeni ürün oluşturma formuna (`POST /products`) bayrak eklenmesi; yalnız düzenleme yolu kapsamdadır, oluşturulan ürün varsayılan olarak false kalır.
- `is_age_restricted` kolonu için migration (084 zaten mevcut).
- Mutfak ekranı, fiş formatı ve NFC sipariş yolu (bu zaten `IsAgeRestricted` okuyor).
- Kimlik doğrulama ve yaş kontrolünün kendisi (ürün sahibi kararı: yalnız bayrak).
- Eski faturalanmış veya bilet kalemlerinin geriye dönük işaretlenmesi (bilet anlık görüntüsüdür, V1-RMD-137).

## Dependencies

- None

## Acceptance evidence

1. Kırmızı: Host, repository ve istemci testleri düzeltme öncesi başarısız; kitchen regresyon testi düzeltme öncesi yeşil kalır (`evidence/V1-RMD-1237/red-*.txt`).
2. Yeşil: yukarıdaki test sınıfları exit code 0 (`evidence/V1-RMD-1237/green-*.txt`).
3. Client build gate exit code 0 (`evidence/V1-RMD-1237/client-build-gate.txt`).
4. Mutasyon M1, M2 ve M3 kırmızı; cp yedeği ve cmp ile geri alındı (`evidence/V1-RMD-1237/mutation-*.txt`).
5. Allowlist diff, `plan_audit_tool.py validate` ve `consistency_audit.py` temiz; iki bağımsız qa incelemesi (`qa-frontend`, `qa-backend`) `evidence/V1-RMD-1237/REVIEWS.md` içinde.
6. Semih senaryosu: yönetici ürünü düzenleyip "18 yaş sınırlı" işaretler; o ürün siparişe girdiğinde mutfak biletinde uyarı görünür.

## Handoff

- None
