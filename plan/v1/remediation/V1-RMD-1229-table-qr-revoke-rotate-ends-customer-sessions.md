# V1-RMD-1229 - Masa QR token'ı rotate veya revoke edildiğinde o masanın müşteri oturumlarının kapanması

- Task ID: V1-RMD-1229
- Status: Blocked
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

Yönetici bir masanın QR token'ını rotate veya revoke ettiğinde, o masadan açılmış müşteri oturumları (`qr_ordering.customer_sessions`) da aynı veritabanı transaction'ında iptal edilir; eski QR'dan açılan oturum `CustomerSessionService.ValidateAsync` ile artık geçmez. Bulgu F0018: `customer_sessions` tablosunda `token_id` yoktur ve `ValidateAsync` masa token'ını hiç kontrol etmez, bu yüzden iptal edilmiş masanın oturumu süre dolana kadar (en fazla 4 saat) sipariş kabul etmeye devam eder. Düzeltme `PostgresTableTokenRepository` içinde yapılır: `RevokeAsync` ve `RotateAsync` token durumunu ve o masanın açık oturumlarını tek transaction'da değiştirir. Token ve oturum tabloları aynı modüle (`QrOrdering`) ve aynı `qr_ordering` şemasına aittir, yani modül sınırı aşılmaz.

## Owned surface

- `evidence/V1-RMD-1229/**`
- `plan/v1/remediation/V1-RMD-1229-table-qr-revoke-rotate-ends-customer-sessions.md` (yalnız Status ve Assignee satırları)
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/Modules/QrOrdering/TokenLifecycle/PostgresTableTokenRepository.cs (V12-QRS-001 sahipliğinde; yalnız `RevokeAsync` ve `RotateAsync` transaction'ı)
  - tests/Modules/QrOrdering/CustomerSession/TableTokenSessionRevocationTests.cs (yeni dosya; V12-QRS-003 dizininde, bu görevin testleri)

## In scope

1. Kırmızı (düzeltme öncesi) `TableTokenSessionRevocationTests` (gerçek PostgreSQL, `QrOrderingCustomerSessionTestDatabase`):
   - (i) Masa için token ve oturum açılır; `RotateAsync` çağrılır; aynı oturumun `ValidateAsync` sonucu `REVOKED` olmalıdır.
   - (ii) Aynı akış `TableTokenService.RevokeAsync` ile; sonuç `REVOKED`.
   - (iii) Aynı masanın dışındaki başka masanın oturumu rotate sonrasında geçerli kalır (`IsValid == true`).
   - (iv) Süresi dolmuş token'ın `IssueAsync` ile yenilenmesi (`RotateAsync` yolu) oturumları da iptal eder.
   Düzeltme öncesi (i), (ii) ve (iv) başarısız olmalıdır.
2. Düzeltme: `RevokeAsync` ve `RotateAsync` tek `NpgsqlTransaction` içinde, token güncellemesinden sonra şu sorguyu çalıştırır:
   `UPDATE qr_ordering.customer_sessions SET revoked_at = @revoked_at, revoked_reason = @revoked_reason WHERE table_id = (SELECT table_id FROM qr_ordering.table_tokens WHERE token_id = @token_id) AND revoked_at IS NULL;`
   Oturum iptal nedeni token iptal nedeniyle aynıdır (`rotated`, `expired` veya yönetici nedeni), `customer_sessions` `revocation_pair` kuralı (iki alan birlikte) sağlanır. `RevokeAsync` tek komuttan transaction'a alınır; token bulunamazsa `TableTokenNotFoundException` ile transaction geri alınır.
3. Yeşil: kapsamdaki test sınıfları ve Host testleri exit code 0.
4. Mutasyon (cp yedeği, geri alma, cmp; en az 2):
   - M1: `RotateAsync` içindeki oturum `UPDATE` komutu kaldırılır → rotate testleri kırmızı.
   - M2: `RevokeAsync` içindeki oturum `UPDATE` komutu kaldırılır → revoke testi kırmızı.
5. Kanıt: `evidence/V1-RMD-1229/` altında kırmızı, yeşil, mutasyon, diff, allowlist, plan-audit ve consistency-audit çıktıları; SHA256 özeti.

## Out of scope

- Eşzamanlılık penceresi: `CustomerSessionService.IssueAsync` token'ı doğrulayıp oturumu ayrı bir komutla ekler; token rotate commit'i bu iki adım arasına denk gelirse yeni bir oturum açılabilir. Bu, transaction'ın kapsamadığı milisaniyelik bir kalan risktir; ayrı görev olarak raporlanır, bu görevde kapatılmaz.
- `ValidateAsync` içine masa token'ı kontrolü eklenmesi (her istekte ek sorgu; tek kaynak olarak iptal yaklaşımı seçilmiştir).
- Host endpoint, istemci ekranı ve müşteri oturumu iptal arayüzü.
- Masa durumu (`Reserved`, `Occupied`) ve siparişler.
- `customer_sessions` şeması; migration gerekmez (`table_id` zaten var).

## Dependencies

- None

## Blocker

- Kırmızı-yeşil döngüsünde `PostgresTableTokenRepository` düzeltmesi (token iptali ile aynı transaction'da `qr_ordering.customer_sessions` iptali) uygulandı; CustomerSession (31/31), Host QrOrdering (35/35) ve Host RelaySettings (19/19) yeşil, ancak `ALKAROS.QrOrdering.TokenLifecycle.Tests` 4 testte başarısız: test veritabanı yalnız 010 ve 078 migration'larını uygular, `qr_ordering.customer_sessions` (085) yoktur.
- Gerekli kapsam genişletmesi: `tests/Modules/QrOrdering/TokenLifecycle/ALKAROS.QrOrdering.TokenLifecycle.Tests.csproj` içine `database/migrations/V12/V12-QRS-003/085-qr-ordering-customer-sessions.up.sql` `None Include` satırı (Fixtures\sql bağlantısıyla) eklenmeli ve bu csproj dosyası bu görevin Owned surface'ine girmelidir. Mevcut Owned surface bunu içermez; kanıt: `evidence/V1-RMD-1229/green-ALKAROS.QrOrdering.TokenLifecycle.Tests.txt`.
- Uygulanmış fark ve test kopyası: `evidence/V1-RMD-1229/repository-fix-blocked.patch`, `evidence/V1-RMD-1229/TableTokenSessionRevocationTests.cs.txt`. Çalışma ağacı görev başlangıcı durumuna geri alındı.
- Açılış için gereken karar: bu kapsam genişletmesi ayrı bir plan commit'i ile yazılmalıdır (aktif görev gövdesi değiştirilemez). Eşzamanlılık penceresi (IssueAsync ile rotate yarışı) bu görevde kapatılmaz.

## Acceptance evidence

1. Kırmızı: `TableTokenSessionRevocationTests` düzeltme öncesi en az iki testte başarısız (`evidence/V1-RMD-1229/red-*.txt`).
2. Yeşil: `ALKAROS.QrOrdering.CustomerSession.Tests`, `ALKAROS.QrOrdering.TokenLifecycle.Tests`, `ALKAROS.Host.Experience.QrOrdering.Tests` ve `TableQrManagementHttpTests` (RelaySettings) exit code 0 (`evidence/V1-RMD-1229/green-*.txt`).
3. Mutasyon M1 ve M2 kırmızı, cp yedeği ve cmp ile geri alındı (`evidence/V1-RMD-1229/mutation-*.txt`).
4. Allowlist diff, `plan_audit_tool.py validate` ve `consistency_audit.py` temiz; iki bağımsız qa incelemesi (`qa-veritabani`, `qa-test-kalitesi`) `evidence/V1-RMD-1229/REVIEWS.md` içinde.
5. Semih senaryosu: bir masanın QR'ı yönetici ekranından iptal edilir; o QR ile açılmış müşteri ekranı bir sonraki istekte oturum geçersiz yanıtı alır ve sipariş gönderemez.

## Handoff

- None
