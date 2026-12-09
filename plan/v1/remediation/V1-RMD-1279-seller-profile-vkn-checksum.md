# V1-RMD-1279 - Satıcı profilinde VKN sağlama kontrolünün zorunlu kılınması

- Task ID: V1-RMD-1279
- Status: InProgress
- Assignee: claude-code-session_019vXeYXaBqRzc452EPJbuxS
- Work type: remediation
- Surface state: Existing

## Goal

Satıcı (işletme) profilindeki vergi kimlik numarası (VKN) yalnız 10 rakam kontrolünden geçiyor
(`SellerProfile.Problems`, `src/Modules/Invoicing/Generation/OrderInvoices/SellerProfile.cs`); resmi sağlama
basamağı (mod-9 ağırlıklı) kontrolü yapılmıyor. Müşteri tarafındaki `CustomerTaxIdentity.IsValidVkn` aynı kontrolü
zaten yapıyor. Bu görev mevcut sağlama kontrolünü satıcı profiline bağlar: geçersiz VKN kaydedilmez ve fatura
taslağı üretilmez; kullanıcıya Türkçe alan mesajı döner. Kimlik idempotency davranışına dokunulmaz.

## Owned surface

- `plan/v1/remediation/V1-RMD-1279-seller-profile-vkn-checksum.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1279/**`
- Sınırlı ek — aşağıdaki yollar başka görevlerin sahipliğindedir; bu görev yalnız listelenen değişikliği yapar (geri-tik olmadan):

  - src/Modules/Invoicing/Generation/OrderInvoices/SellerProfile.cs (V1-RMD-470 sahipliğinde; yalnız `Problems()` içinde `Vkn` dalına `CustomerTaxIdentity.IsValidVkn` çağrısının eklenmesi ve gerekli `using`)
  - tests/Modules/Invoicing/Generation/SellerProfileTests.cs (V1-RMD-470 sahipliğinde; yalnız geçersiz sağlama basamağı testi eklenmesi)
  - tests/Host/Experience/QnbCredentialSettings/SellerProfileSettingsHttpTests.cs (V1-RMD-471 sahipliğinde; yalnız geçersiz VKN için HTTP 400 ve Türkçe mesaj testi eklenmesi)

## In scope

1. `SellerProfile.Problems()`: `Vkn` türü için 10 rakam kontrolünden sonra `CustomerTaxIdentity.IsValidVkn` çağrılır; geçersizse `TaxIdNumber` sorunu eklenir. `Tckn` dalı ve e-posta kontrolü değişmez.
2. Kırmızı: geçersiz sağlama basamağına sahip VKN (`1234567891`) ile `Problems()` boş döner (test başarısız olmalı).
3. Yeşil: `Problems()` `TaxIdNumber` döndürür; geçerli VKN (`1234567890`) için sonuç boş kalır (mevcut fixture'lar aynı VKN'yi kullanır).
4. HTTP: `PUT /seller-profile` geçersiz VKN ile 400 `VALIDATION_FAILED` ve "Vergi veya TC kimlik numarası" alan etiketi içeren Türkçe mesaj döner.
5. Mutasyonlar (cp ile yedek, değişiklik, test, cp ile geri alma, cmp): (a) sağlama çağrısını kaldır, (b) sonucu ters çevir.

## Out of scope

- `Idempotency-Key` ve yanıt kaydetme davranışı (V1-RMD-478).
- `CustomerTaxIdentity` veya müşteri VKN kuralının değiştirilmesi.
- Önyüz (`src/Clients/**`) değişikliği; sunucu kuralı yeterli, istemci yalnız gelen hata alanını gösterir.
- Veritabanı şeması ve migration.

## Dependencies

- V1-RMD-470
- V1-RMD-471
- V1-RMD-478

## Acceptance evidence

- Kırmızı: `evidence/V1-RMD-1279/red-*.txt`; geçersiz sağlama VKN testi ve HTTP testi başarısız (exit code kayıtlı).
- Yeşil: `ALKAROS.Invoicing.Generation.Tests.csproj` ve `ALKAROS.Host.Experience.QnbCredentialSettings.Tests.csproj` `dotnet test --no-build` exit 0; gerçek çıktı `evidence/V1-RMD-1279/` altında.
- Mutasyonlar: (a) ve (b) için hedefli testler kırmızı; cp geri alma ve cmp eşit.
- `evidence/V1-RMD-1279/RESULT.md` ve `REVIEWS.md`: `qa-guvenlik-yetki` ve `qa-test-kalitesi` bağımsız salt okunur incelemeleri, gerçek çıktıdan.
- `python tools/plan-audit/plan_audit_tool.py validate` çıktısı, "Validation errors" satırı dahil.
- Semih senaryosu: yönetici satıcı profilinde VKN'yi `1234567891` yazıp kaydeder; sistem "Şu alanlar eksik ya da hatalı: Vergi veya TC kimlik numarası." uyarısı verir ve kaydetmez.

## Handoff

- None
