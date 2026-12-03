# V1-RMD-1235 - Masa QR token'ı rotate veya revoke edildiğinde o masanın müşteri oturumlarının kapanması

- Task ID: V1-RMD-1235
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

Yönetici bir masanın QR token'ını rotate veya revoke ettiğinde, o masadan açılmış müşteri oturumları (`qr_ordering.customer_sessions`) aynı veritabanı transaction'ında iptal edilir; eski QR'dan açılan oturum `CustomerSessionService.ValidateAsync` ile artık geçmez. Bulgu F0018 doğrulandı: `customer_sessions` tablosunda `token_id` yoktur, `ValidateAsync` masa token'ını kontrol etmez; iptal edilmiş masanın oturumu süre dolana kadar (en fazla 4 saat) sipariş kabul eder.

Bu görev V1-RMD-1229 ve V1-RMD-1232'nin (ikisi de Blocked, gövdeleri değişmez) yerini alır. Önceki düzeltme ve test (`evidence/V1-RMD-1232/repository-fix-blocked.patch`, `TableTokenSessionRevocationTests.cs`) kullanılır. Eksik kapsam, token Revoke/Rotate'i gerçek PostgreSQL'de çağıran test projelerinin tamamını kapsayacak şekilde genişletilir. Token ve oturum tabloları aynı modül (`QrOrdering`) ve aynı `qr_ordering` şemasındadır; modül sınırı aşılmaz.

Görev öncesi grep taraması: token Revoke/Rotate'i gerçek PostgreSQL'de çağıran projeler TokenLifecycle (TableTokenServiceTests), CustomerSession (CustomerSessionServiceTests), RelaySecurity (RelayRequestValidatorTests:109, 085 yüklü değil) ve Host RelaySettings (TableQrManagementHttpTests, rotate/revoke HTTP uçları) testleridir. Host QrOrdering yalnız doğrudan şema yazımı yapar ve regresyon olarak koşulur. QrPendingOrderStoreTests Revoke/Rotate çağırmaz; Identity ve Security testleri başka token türleridir; ikisi de kapsam dışıdır.

## Owned surface

- `evidence/V1-RMD-1235/**`
- `plan/v1/remediation/V1-RMD-1235-table-qr-revoke-rotate-ends-customer-sessions.md` (yalnız Status ve Assignee satırları)
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/Modules/QrOrdering/TokenLifecycle/PostgresTableTokenRepository.cs (V12-QRS-001 sahipliğinde; yalnız `RevokeAsync`, `RotateAsync` ve ortak yardımcı `RevokeTokenAndTableSessionsAsync`)
  - tests/Modules/QrOrdering/CustomerSession/TableTokenSessionRevocationTests.cs (yeni dosya; bu görevin dört testi)
  - tests/Modules/QrOrdering/TokenLifecycle/ALKAROS.QrOrdering.TokenLifecycle.Tests.csproj (yalnız `085-qr-ordering-customer-sessions.up.sql` için bir `None Include` satırı)
  - tests/Modules/QrOrdering/TokenLifecycle/packages.lock.json (paket referansı değişmediği için aynı kalır; değişirse kanıtla kapsanır)
  - tests/Modules/QrOrdering/RelaySecurity/ALKAROS.QrOrdering.RelaySecurity.Tests.csproj (yalnız `085-qr-ordering-customer-sessions.up.sql` için bir `None Include` satırı; `RelayRequestValidatorTests.cs:109` gerçek PostgreSQL'de `RevokeAsync` çağırır ve 085 olmadan `42P01` ile düşer)
  - tests/Modules/QrOrdering/RelaySecurity/packages.lock.json (paket referansı değişmediği için aynı kalır; değişirse kanıtla kapsanır)

## In scope

1. Kırmızı testler (`TableTokenSessionRevocationTests`, gerçek PostgreSQL, `QrOrderingCustomerSessionTestDatabase`), dört test:
   - (i) `RotateAsync` sonrası aynı masanın oturumu `ValidateAsync` ile `REVOKED` döner.
   - (ii) `TableTokenService.RevokeAsync` sonrası aynı oturum `REVOKED` döner.
   - (iii) Başka masanın oturumu rotate sonrası `IsValid == true` kalır.
   - (iv) Süresi dolmuş token'ın `IssueAsync` ile yenilenmesi oturumları `REVOKED` ile kapatır.
   Düzeltme öncesi (i), (ii) ve (iv) başarısız, (iii) geçer.
2. Düzeltme `PostgresTableTokenRepository`: `RevokeAsync` tek transaction'a alınır; `RotateAsync` ve `RevokeAsync` ortak yardımcı ile token güncellemesinden sonra masanın açık oturumlarını aynı transaction'da iptal eder. Token bulunamazsa `TableTokenNotFoundException` ile transaction geri alınır.
3. Test csproj'ları: TokenLifecycle ve RelaySecurity'e 085 `None Include` satırı. CustomerSession ve RelaySettings csproj'ları değişmez (085 zaten yüklü; değişmediği kanıtlanır).
4. Yeşil (exit code 0): CustomerSession (`CustomerSessionDomainTests`, `CustomerSessionServiceTests`, `TableTokenSessionRevocationTests`), TokenLifecycle (`TableTokenServiceTests`, `TableTokenDomainTests`), RelaySecurity (tamamı), Host RelaySettings (`TableQrManagementHttpTests`), Host QrOrdering (regresyon).
5. Mutasyon (cp yedeği, geri alma, cmp; en az 2):
   - M1: `RevokeTokenAndTableSessionsAsync` içindeki oturum `ExecuteNonQueryAsync` çağrısı kaldırılır → (i), (ii), (iv) kırmızı.
   - M2: oturum `UPDATE` sorgusundaki `WHERE table_id = (...)` koşulu kaldırılır → (iii) kırmızı.
6. Kanıt: `evidence/V1-RMD-1235/` altında kırmızı, yeşil, mutasyon, diff, allowlist, plan-audit ve consistency-audit çıktıları; SHA256 özeti.

## Out of scope

- Eşzamanlılık penceresi: `CustomerSessionService.IssueAsync` token'ı doğrulayıp oturumu ayrı bir komutla (`_repository.AddAsync`) ekler; rotate commit'i bu iki adım arasına denk gelirse yeni oturum açılabilir. Kapatmak `IssueAsync`, `ICustomerSessionRepository` ve `PostgresCustomerSessionRepository` yollarını gerektirir; ayrı görev olarak raporlanır.
- `ValidateAsync` içine masa token'ı kontrolü eklenmesi.
- Host endpoint, istemci ekranı ve müşteri oturumu iptal arayüzü.
- Masa durumu (`Reserved`, `Occupied`) ve siparişler.
- `customer_sessions` şeması; migration gerekmez (`table_id` zaten var).
- V1-RMD-1229 ve V1-RMD-1232 gövdeleri (Blocked, değiştirilmez).

## Dependencies

- V1-RMD-1236

## Acceptance evidence

1. Kırmızı: `TableTokenSessionRevocationTests` düzeltme öncesi (i), (ii), (iv) testlerinde başarısız (`evidence/V1-RMD-1235/red-*.txt`).
2. Yeşil: CustomerSession, TokenLifecycle, RelaySecurity, Host RelaySettings ve Host QrOrdering test projeleri exit code 0 (`evidence/V1-RMD-1235/green-*.txt`).
3. Mutasyon M1 ve M2 kırmızı; cp yedeği ve cmp ile geri alındı (`evidence/V1-RMD-1235/mutation-*.txt`).
4. Allowlist diff, `plan_audit_tool.py validate` ve `consistency_audit.py` temiz; iki bağımsız read-only qa incelemesi (`qa-guvenlik-yetki` ve `qa-test-kalitesi`) `evidence/V1-RMD-1235/REVIEWS.md` içinde.

## Handoff

- None
