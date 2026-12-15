# V1-RMD-1283 - Mutfağa gönderilmiş kalemin iptali ödenen tutarı ve indirimi bozmamalı

- Task ID: V1-RMD-1283
- Status: Blocked
- Assignee: claude-code-session_019vXeYXaBqRzc452EPJbuxS
- Work type: implementation
- Surface state: Existing

## Goal

Mutfağa gönderilmiş ama servis edilmemiş kalemin iptali (`SentItemVoidStore.VoidAsync`) kalemi hesapta `Waste` satırına çevirir; ancak ikram yolundaki (`CompBillLineAsync`) iki kontrol uygulanmaz. (1) Hesap 200 (X 100, Y 100), 150 nakit ödenmiş; X iptal edilirse ödenecek 100 olur, 150 tahsil edilmiş olduğu için iade yolu yoktur. (2) Hesap 200, 150 sabit indirimli; X iptal edilirse ödenecek 100 indirimden (150) küçük olur, `DiscountExceedsPayableException` her okumada atılır ve hesap okunamaz, ödenemez, yazdırılamaz. Görev: ikramın kullandığı ortak kontrol (`BillMoneyGuard`) iptal yolunda da çalışır; yeni ödenecek tutar tahsil edilmiş tutarın veya aktif indirimin altındaysa Türkçe mesajla 409 döner ve sipariş, stok ve mutfak hiçbir şey yazmadan kalır.

## Owned surface

- `plan/v1/remediation/V1-RMD-1283-sent-item-void-keeps-collected-and-discount.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1283/**`
- Sınırlı ek — aşağıdaki yollar başka görevlerin sahipliğindedir; bu görev yalnız listelenen değişikliği yapar. Yeni test dosyası, sahibi olan `VoidSent` dizininin içinde olduğu için burada yazılır:

  - src/Host/Experience/Orders/SentItemVoid/SentItemVoidStore.cs (V1-IAM-027, V1-RMD-101, V1-RMD-143 ve V1-RMD-318 sahipliğinde; yalnız `VoidAsync` ve `EnsureVoidableAsync` içine kontrol çağrısı eklenir)
  - tests/Host/Experience/Orders/VoidSent/SentItemVoidMoneyHttpTests.cs (yeni dosya; dizin V1-IAM-027 sahipliğinde)
  - src/Host/Experience/Billing/BillMoneyGuard.cs (V1-RMD-801, V1-RMD-845, V1-RMD-906 ve V1-RMD-911 sahipliğinde; yalnız iki kontrolü ve kilitleri tek yardımcıya taşıyan `EnsureLineChangeKeepsCollectedAsync` eklenir)
  - src/Host/Experience/Orders/OrderManagementEndpoints.cs (V1-BIL-005, V1-IAM-024 ve V1-IAM-027 sahipliğinde; yalnız `CompBillLineAsync` içindeki kontrol yardımcıya devredilir ve `DiscountExceedsPayableException` mesajı iptal ve ikramda ortak hale gelir)
  - src/Host/Composition/Errors/ApiErrorCatalog.cs (V1-RMD-1049, V1-RMD-1094, V1-RMD-1134 ve V1-RMD-1143 sahipliğinde; yalnız `Default` içine `DiscountExceedsPayableException` 409 eşlemesi eklenir)
  - tests/Host/Experience/Orders/VoidSent/OrderManagementVoidSentHttpTests.cs (V1-RMD-101 ve V1-RMD-1185 sahipliğinde; yalnız mevcut iptal beklentisi yeni kuralla çelişirse düzeltilir)
  - tests/Host/Experience/Orders/VoidSent/OrderManagementVoidSentTestDatabase.cs (V1-RMD-101 sahipliğinde; yalnız `SentItemVoidStore` kurulumu değişirse)

## In scope

1. Kırmızı (kod değişmeden): hesap 200 (X 100, Y 100), 150 nakit ödenmiş; X'in mutfağa gönderilmiş kalemi iptal edilir; 409 beklenir, mevcut kod 200 döner ve ödenecek tutar 100 olur (test başarısız olmalı).
2. Kırmızı: hesap 200, 150 sabit indirimli; X iptal edilir; 409 `DISCOUNT_EXCEEDS_PAYABLE` beklenir; mevcut kod kabul eder ve sonraki okuma hata verir.
3. Yeşil: iki durumda da sipariş satırı, stok, mutfak bileti ve hesap satırı değişmez (`SentItemVoidStore` kontrolü transaction başında, yazmadan önce çalıştırır); hesap sonradan okunabilir.
4. Kontrol: ödemesi ve indirimi olmayan hesapta iptal hâlâ başarılı.
5. Yeni bir iptal talebi (yetkisiz kullanıcı, grant) için `EnsureVoidableAsync` aynı kontrolü çalıştırır; reddedilen talep grant açmaz.
6. Mutasyonlar: (a) yardımcıdaki collected kontrolünü kaldır, (b) yardımcıdaki discount kontrolünü kaldır.

## Out of scope

- Ödeme iadesi ve iade akışı (V1-RMD-1284 kapsamı).
- Bekletilen (Held) kursun iptali ve kural değişikliği.
- `DiscountExceedsPayableException` için `BillingSplitApplication` eşlemesi (400 olarak kalır; mevcut sözleşme testi bunu bekler).
- İstemci (`src/Clients/**`) değişikliği.

## Dependencies

- None

## Blocker

- Kırmızı test fikstürü (`ALKAROS.Host.Experience.Orders.VoidSent.Tests.csproj`) ödeme ve indirim tablolarını kurmuyor; bu dosya bu görevin yüzeyinde değil. Tam yüzeyli devir: V1-RMD-1288. Bu görev, V1-RMD-1288 Done olduktan sonra ancak kapatılır.

## Acceptance evidence

- Kırmızı: iki yeni test değişiklik öncesi başarısız; `evidence/V1-RMD-1283/red-*.log` exit code kayıtlı.
- Yeşil: `dotnet test` ile `ALKAROS.Host.Experience.Orders.VoidSent.Tests`, `ALKAROS.Host.Experience.Orders.Comp.Tests`, `ALKAROS.Host.Experience.Orders.Void.Tests` exit 0; test sayıları kayda geçer.
- Mutasyonlar: (a) ve (b) hedefli testleri kırmızı yapar; her mutasyondan sonra `cp` ile geri alma ve `cmp` eşitliği kayda geçer.
- `evidence/V1-RMD-1283/RESULT.md` ve `REVIEWS.md`: `qa-backend` ve `qa-uctan-uca-akis` bağımsız salt okunur incelemeleri, gerçek çıktıdan.
- `python tools/plan-audit/plan_audit_tool.py validate` çıktısı, "Validation errors" satırı dahil.
- Semih senaryosu: masada X ve Y; hesap 200; 150 nakit alınır; mutfağa gönderilmiş X iptal edilmek istenir; ekran "ödeme alınmış" nedeniyle iptali reddeder, hesap açık kalır ve okunur.

## Handoff

- None
