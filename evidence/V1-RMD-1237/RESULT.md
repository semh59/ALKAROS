# V1-RMD-1237 sonucu

- Görev: katalog ürün düzenlemesinden "18 yaş sınırlı" bayrağı yazılabilir hale getirildi (F0027). JSON adı `isAgeRestricted`.
- Plan commit: `3eeb98f05` (1234 Blocked, 1237 yeni). Baseline: `2c52a3ad1`.
- 1234 baseline öncesi yüzey eksik çıktı; 1234 Blocked olarak kaldı, yerine 1237 açıldı.

## Yapılanlar

- `Product`: `IsAgeRestricted` (kurucu varsayılan false), `WithIsAgeRestricted`, tüm `With*` yöntemleri bayrağı taşıyor.
- `PostgresProductRepository`: SELECT, INSERT, UPDATE ve okuma `is_age_restricted` ile.
- Host: `ProductV1.IsAgeRestricted`, `UpdateProductDetailsV1.IsAgeRestricted` (null = koru), liste SELECT ve `ToDto`.
- PosTerminal: `CatalogProduct.isAgeRestricted`, düzenleme kutusu (yalnız düzenleme modu), kaydetmede gönderim.
- Testler: Host (2 yeni), repository (1 yeni, Suspend korumalı), mutfak (1 yeni, işaretli/işaretsiz), istemci (2 yeni), fixture alanları.
- Test csproj/listeler: 084 migration, 216 okuyup 084 yüklemeyen 8 csproj ve 4 elle listeli `.cs` dosyasına eklendi.

## Sonuçlar (exit 0)

- Host katalog 27/27; ProductCatalog 85/85; Kitchen TicketLifecycle 32/32.
- Comp 38/38, Void 5/5, QrOrdering 35/35, AvailabilityPublishing 14/14, CatalogPublishing 16/16, Yemeksepeti OrderNormalization 33/33, ProductMapping 24/24.
- ApiConventions 17/17 (PG portu ile; ilk koşuda port eksikti, düzeltildi), ModuleBoundaries 31/31.
- İstemci catalog + kitchen-operations: 136/136. Client build gate (lint, typecheck, vite build) exit 0.
- plan-audit validate: 0 hata, 0 uyarı. consistency-audit: clean.
- Allowlist: değişen 24 dosyanın tamamı plan Owned surface içinde.

## Kırmızı / mutasyon

- Kırmızı (istemci): `red-client.txt`, 2 başarısız (düzeltme öncesi).
- Host ve repository kırmızısı ayrı koşulmadı (test ve düzeltme aynı anda yazıldı). Artık kalan.
- M1 (store bayrak uygulaması kaldırıldı): Host 2 kırmızı; cmp eşit geri alındı.
- M2 (istemci gönderim kaldırıldı): 2 kırmızı; cmp eşit geri alındı.
- M3 (`WithAvailability` bayrağı düşürüldü): repository Suspend testi kırmızı; cmp eşit geri alındı.

## Artık kalanlar

- Düzeltme-öncesi Host/repository kırmızı koşusu yok.
- Eski formun bayrağı ezmesi (sürüm kontrolü yok), görevden önce de var.
- NFC siparişi bayrakla otomatik kabul edilmiyor; form açıklaması bunu söylemiyor.
- Kutunun 24px dokunma alanı ve `aria-describedby` eksik (allowlist dışı `catalog.css`).
- Oluşturma formunda bayrak yok (plan kararı).
- Gerçek tarayıcı/ekran okuyucu doğrulaması yapılmadı.

Ayrıntılı inceleme: `REVIEWS.md`. Hash'ler: `sha256.txt`.
