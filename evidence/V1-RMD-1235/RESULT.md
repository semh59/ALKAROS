# V1-RMD-1235 sonucu

- Görev: F0018 - masa QR token'ı rotate veya revoke edildiğinde o masanın açık müşteri oturumları aynı transaction'da kapanır. 1229 ve 1232 (Blocked) yerine geçer; gövdeleri değişmedi.
- Baseline: `fd41600a7` (V1-RMD-1235: InProgress baseline). Plan commit: `a7e62ae3a`. Önceki kayıtlı düzeltme: `evidence/`'de değil, scratchpad'deki `V1-RMD-1232-evidence/repository-fix-blocked.patch` (uygulandı).
- Bağımlılık: V1-RMD-1236 Done (`dc480fd78`).

## Test projeleri (grep taraması)

Token Revoke/Rotate'i gerçek PostgreSQL'de çağıran projeler: CustomerSession, TokenLifecycle, RelaySecurity, Host RelaySettings. Host QrOrdering yalnız şema yazımı yapar, regresyon olarak koşuldu.

## Kırmızı (düzeltme öncesi)

- `red-revocation-tests.txt`: TableTokenSessionRevocationTests 4 testten 3'ü başarısız: `RotatingTheTableTokenEndsItsOpenSessions`, `RevokingTheTableTokenEndsItsOpenSessions`, `ReplacingAnExpiredTableTokenEndsItsOpenSessions`. `SessionsOfOtherTablesSurviveATokenRotation` geçer (beklenen).
- RelaySecurity (085 yok): `red-relaysecurity-without-085-from-1232.txt` içinde `42P01` ile 1 başarısız (1232 koşusu). 085 `None Include` eklenince 7/7 yeşil.

## Düzeltme

- `src/Modules/QrOrdering/TokenLifecycle/PostgresTableTokenRepository.cs`: `RevokeAsync` tek transaction; `RotateAsync` ve `RevokeAsync` ortak `RevokeTokenAndTableSessionsAsync` yardımcısını kullanır. Token bulunamazsa `TableTokenNotFoundException` ile transaction geri alınır.
- csproj: TokenLifecycle ve RelaySecurity test projelerine 085 `None Include` satırı.

## Yeşil (düzeltme sonrası, exit 0)

- `green-customersession.txt`: 31/31
- `green-tokenlifecycle.txt`: 25/25
- `green-relaysecurity.txt`: 7/7
- `green-relaysettings.txt`: 19/19
- `green-hostqrordering.txt`: 35/35 (regresyon)
- `green-chain.txt`: beş koşunun birleşik özeti.
- `green-final-customersession.txt`: mutasyonlardan sonra kaynak geri alındı ve yeniden derlenerek 31/31.

## Mutasyon (cp yedeği, geri alma, cmp)

- M1 (oturum UPDATE çağrısı kaldırıldı): 4 testten 3 başarısız (`RevokingTheTableTokenEndsItsOpenSessions`, `RotatingTheTableTokenEndsItsOpenSessions`, `ReplacingAnExpiredTableTokenEndsItsOpenSessions`). `mutation-m1-no-session-update.txt`, geri alma `mutation-m1-restore-cmp.txt` (cmp eşit).
- M2 (oturum UPDATE'inde `WHERE table_id` koşulu kaldırıldı): 1 başarısız (`SessionsOfOtherTablesSurviveATokenRotation`). `mutation-m2-all-sessions.txt`, geri alma `mutation-m2-restore-cmp.txt` (cmp eşit).

## Kapanış

- Allowlist: `allowlist-status.txt`. Değişen yollar: repository, iki csproj, yeni test dosyası, plan, evidence. Test dosyası ve csproj'lar V12-QRS-001/002/003 sahipliğindeki dizinlerde; sahiplik çakışması olmasın diye plan sınırlı ek olarak (backtick'siz) listelendi.
- Plan-audit ve consistency-audit: `plan-audit-validate.txt`, `consistency-audit.txt` (commit öncesi çalıştırıldı).
- SHA256: `sha256.txt`.

## Açık kalan / kapsam dışı

- Eşzamanlılık penceresi: `CustomerSessionService.IssueAsync` token doğrulaması ile oturum eklenmesi ayrı komutlardır; rotate commit'i bu iki adım arasına denk gelirse yeni oturum açılabilir. Kapatmak `IssueAsync` ve session repository yollarını gerektirir; ayrı görev olarak raporlanmalı.
- `ValidateAsync` içinde masa token'ı kontrolü yok (kapsam dışı).
