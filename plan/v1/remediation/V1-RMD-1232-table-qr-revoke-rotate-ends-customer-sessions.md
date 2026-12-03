# V1-RMD-1232 - Masa QR token'ı rotate veya revoke edildiğinde o masanın müşteri oturumlarının kapanması

- Task ID: V1-RMD-1232
- Status: Blocked
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

Yönetici bir masanın QR token'ını rotate veya revoke ettiğinde, o masadan açılmış müşteri oturumları (`qr_ordering.customer_sessions`) da aynı veritabanı transaction'ında iptal edilir; eski QR'dan açılan oturum `CustomerSessionService.ValidateAsync` ile artık geçmez. Bulgu F0018 doğrulandı: `customer_sessions` tablosunda `token_id` yoktur, `ValidateAsync` masa token'ını kontrol etmez ve `CustomerSessionService.RevokeAsync` üretimde çağrılmaz; iptal edilmiş masanın oturumu süre dolana kadar (en fazla 4 saat) sipariş kabul eder. Bu görev V1-RMD-1229'un (Blocked) yerini alır; 1229'un kaydedilmiş düzeltmesi (`evidence/V1-RMD-1229/repository-fix-blocked.patch`) ve testi kullanılır, eksik kalan tek kapsam olan test csproj'una 085 migration'ının eklenmesi bu göreve alınır. Token ve oturum tabloları aynı modül (`QrOrdering`) ve aynı `qr_ordering` şemasındadır; modül sınırı aşılmaz.

## Owned surface

- `evidence/V1-RMD-1232/**`
- `plan/v1/remediation/V1-RMD-1232-table-qr-revoke-rotate-ends-customer-sessions.md` (yalnız Status ve Assignee satırları)
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/Modules/QrOrdering/TokenLifecycle/PostgresTableTokenRepository.cs (V12-QRS-001 sahipliğinde; yalnız `RevokeAsync`, `RotateAsync` ve bunların ortak yardımcısı `RevokeTokenAndTableSessionsAsync`)
  - tests/Modules/QrOrdering/CustomerSession/TableTokenSessionRevocationTests.cs (yeni dosya; V12-QRS-003 dizininde, bu görevin testleri)
  - tests/Modules/QrOrdering/TokenLifecycle/ALKAROS.QrOrdering.TokenLifecycle.Tests.csproj (yalnız customer_sessions migration'ı 085 için bir `None Include` satırı; V12-QRS-001 test projesi)
  - tests/Modules/QrOrdering/TokenLifecycle/packages.lock.json (değişmesi beklenmez; paket referansı eklenmediği için aynı kalır, değişirse bu yol kanıtla kapsanır)

## In scope

1. Kırmızı testler (gerçek PostgreSQL, `QrOrderingCustomerSessionTestDatabase`), `TableTokenSessionRevocationTests` sınıfında dört test:
   - (i) `RotateAsync` sonrası aynı masanın oturumu `ValidateAsync` ile `REVOKED` döner.
   - (ii) `TableTokenService.RevokeAsync` sonrası aynı oturum `REVOKED` döner.
   - (iii) Başka masanın oturumu rotate sonrası `IsValid == true` kalır.
   - (iv) Süresi dolmuş token'ın `IssueAsync` ile yenilenmesi oturumları `REVOKED` ile kapatır.
   Düzeltme öncesi (i), (ii) ve (iv) başarısız, (iii) geçer.
2. Düzeltme (`PostgresTableTokenRepository`): `RevokeAsync` tek transaction'a alınır; `RotateAsync` ve `RevokeAsync` ortak yardımcı ile token güncellemesinden sonra `qr_ordering.customer_sessions` tablosundaki açık oturumları aynı transaction'da iptal eder. Token bulunamazsa `TableTokenNotFoundException` ile transaction geri alınır.
3. Test projesi: `ALKAROS.QrOrdering.TokenLifecycle.Tests.csproj` içine 085 migration `None Include` satırı eklenir (TableTokenServiceTests'in customer_sessions yazan yolu için şema gerekir).
4. Yeşil: `CustomerSessionDomainTests`/`CustomerSessionServiceTests`/`TableTokenSessionRevocationTests` (CustomerSession projesi), `TableTokenServiceTests` ve `TableTokenDomainTests` (TokenLifecycle projesi), Host QrOrdering testleri, Host RelaySettings (`TableQrManagementHttpTests`) ve `tests/Architecture/ModuleBoundaries` exit code 0.
5. Mutasyon (cp yedeği, geri alma, cmp; en az 2):
   - M1: `RevokeTokenAndTableSessionsAsync` içindeki oturum `ExecuteNonQueryAsync` çağrısı kaldırılır → üç iptal testi kırmızı.
   - M2: oturum `UPDATE` sorgusundaki `WHERE table_id = (...)` koşulu kaldırılır (tüm açık oturumlar iptal edilir) → (iii) testi kırmızı.
6. Kanıt: `evidence/V1-RMD-1232/` altında kırmızı, yeşil, mutasyon, diff, allowlist, plan-audit ve consistency-audit çıktıları; SHA256 özeti.

## Out of scope

- Eşzamanlılık penceresi: `CustomerSessionService.IssueAsync` token'ı doğrulayıp oturumu ayrı bir komutla (`_repository.AddAsync`) ekler; token rotate commit'i bu iki adım arasına denk gelirse yeni oturum açılabilir. Kapatmak `IssueAsync`, `ICustomerSessionRepository` ve `PostgresCustomerSessionRepository` yollarını gerektirir; bu görevin yüzeyi dışındadır ve ayrı görev olarak raporlanır.
- `ValidateAsync` içine masa token'ı kontrolü eklenmesi.
- Host endpoint, istemci ekranı ve müşteri oturumu iptal arayüzü.
- Masa durumu (`Reserved`, `Occupied`) ve siparişler.
- `customer_sessions` şeması; migration gerekmez (`table_id` zaten var).

## Dependencies

- None

## Blocker

- Düzeltme ve testler yeşil (CustomerSession 31/31, TokenLifecycle 25/25, Host QrOrdering 35/35, RelaySettings 19/19, ModuleBoundaries 31/31); M1 ve M2 kırmızı ve geri alındı.
- Kapanışı engelleyen: `tests/Modules/QrOrdering/RelaySecurity/RelayRequestValidatorTests.cs:109` gerçek PostgreSQL'de `RevokeAsync` çağırıyor; `ALKAROS.QrOrdering.RelaySecurity.Tests.csproj` 085 migration'ını yüklemediği için `ARevokedTokenIsRejectedWithTheTokenServicesOwnReason` testi `42P01` ile düşüyor (`evidence/V1-RMD-1232/run-relaysecurity.txt`).
- Gerekli kapsam genişletmesi: RelaySecurity test csproj'una 085 `None Include` satırı ve bu csproj'un Owned surface'e girmesi. Aktif görevin surface'i büyüyemediği için bu ayrı bir plan commit'i ile yazılmalıdır; görev ancak bu plan değişikliği doğrulandığında yeniden InProgress yapılabilir.
- Kayıtlı düzeltme: `evidence/V1-RMD-1232/repository-fix-blocked.patch`, test kopyası `evidence/V1-RMD-1232/TableTokenSessionRevocationTests.cs.txt`. Çalışma ağacı görev başlangıcı durumuna geri alındı.

## Acceptance evidence

1. Kırmızı: `TableTokenSessionRevocationTests` düzeltme öncesi (i), (ii), (iv) testlerinde başarısız (`evidence/V1-RMD-1232/red-*.txt`).
2. Yeşil: CustomerSession, TokenLifecycle, Host QrOrdering, Host RelaySettings ve ModuleBoundaries test çalıştırmaları exit code 0 (`evidence/V1-RMD-1232/green-*.txt`).
3. Mutasyon M1 ve M2 kırmızı; cp yedeği ve cmp ile geri alındı (`evidence/V1-RMD-1232/mutation-*.txt`).
4. Allowlist diff, `plan_audit_tool.py validate` ve `consistency_audit.py` temiz; iki bağımsız qa incelemesi (`qa-veritabani`, `qa-test-kalitesi`) `evidence/V1-RMD-1232/REVIEWS.md` içinde.
5. Semih senaryosu: bir masanın QR'ı yönetici ekranından iptal edilir; o QR ile açılmış müşteri oturumu bir sonraki istekte `REVOKED` alır ve sipariş gönderemez.

## Handoff

- None
