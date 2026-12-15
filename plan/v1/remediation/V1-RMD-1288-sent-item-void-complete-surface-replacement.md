# V1-RMD-1288 - Mutfağa gönderilmiş kalem iptali: tam yüzeyli devir (V1-RMD-1283 yerine)

- Task ID: V1-RMD-1288
- Status: InProgress
- Assignee: claude-code-session_019vXeYVDDDQFRXvswLw96dC
- Work type: implementation
- Surface state: Existing

## Goal

V1-RMD-1283 yüzey eksikliğiyle Blocked kaldı: kırmızı test fikstürü (`ALKAROS.Host.Experience.Orders.VoidSent.Tests.csproj`) ödeme ve indirim tablolarını kurmuyor. Bu görev aynı hedefi tam yüzeyle yürütür: mutfağa gönderilmiş kalemin iptali (`SentItemVoidStore.VoidAsync`) ödenen tutarı veya aktif indirimi bozmamalı. Yeni ödenecek tutar tahsil edilmiş tutarın veya indirimin altına düşüyorsa 409 döner ve sipariş, stok, mutfak ve hesap satırı hiçbir şey yazılmadan kalır. Ortak kontrol `BillMoneyGuard.EnsureLineChangeKeepsCollectedAsync` ikram (`CompBillLineAsync`) ve iptal yollarında aynı kurallı çalışır. Fikstür csproj'una 021, 075, 120, 123 ve 182 migration'ları eklenir.

## Owned surface

- `plan/v1/remediation/V1-RMD-1288-sent-item-void-complete-surface-replacement.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1288/**`
- Sınırlı ek — aşağıdaki yollar başka görevlerin sahipliğindedir; bu görev yalnız listelenen değişikliği yapar. Yeni test dosyası, sahibi olan `VoidSent` dizininin içinde olduğu için burada yazılır:

  - src/Host/Experience/Orders/SentItemVoid/SentItemVoidStore.cs (V1-IAM-027, V1-RMD-101, V1-RMD-143 ve V1-RMD-318 sahipliğinde; `VoidAsync` ve `EnsureVoidableAsync` içine kontrol çağrısı, yazma öncesi, aynı işlem içinde; kurulum için `IBillAdjustmentRepository` bağımlılığı)
  - src/Host/Experience/Billing/BillMoneyGuard.cs (V1-RMD-801, V1-RMD-845, V1-RMD-906 ve V1-RMD-911 sahipliğinde; yalnız `EnsureLineChangeKeepsCollectedAsync` eklenir: satır kilidi, tahsil edilmiş tutar ve indirim kontrolü)
  - src/Host/Experience/Orders/OrderManagementEndpoints.cs (V1-BIL-005, V1-IAM-024 ve V1-IAM-027 sahipliğinde; yalnız `CompBillLineAsync` içindeki kontrol yardımcıya devredilir; `BillDiscountBelowCollectedException` ve `DiscountExceedsPayableException` mesajları iptal ve ikramda ortak, nötr metinle değişir; kodlar değişmez)
  - tests/Host/Experience/Orders/VoidSent/OrderManagementVoidSentTestDatabase.cs (V1-RMD-101 sahipliğinde; yalnız `SentItemVoidStore` kurulumu değişirse)
  - tests/Host/Experience/Orders/VoidSent/ALKAROS.Host.Experience.Orders.VoidSent.Tests.csproj (V1-IAM-027 ve V1-RMD-101 sahipliğinde; yalnız 021-bill-adjustments, 075-bill-adjustments-idempotency-key, 120-payments, 123-payment-allocations ve 182-payment-reversals migration'ları fixture listesine eklenir)
  - tests/Host/Experience/Orders/VoidSent/SentItemVoidMoneyHttpTests.cs (yeni dosya; dizin V1-IAM-027 sahipliğinde; V1-RMD-1283'te yazılmış kırmızı test sınıfı burada devralınır)

## In scope

1. Fikstür: csproj'a beş migration eklenir; `dotnet build` ve `--list-tests` ile yeni sınıf görünür.
2. Kırmızı (kod değişmeden): hesap 150 nakit ödenmiş, tek kalem gönderilmiş; iptal 409 `COMP_BELOW_COLLECTED` beklenir, mevcut kod 200 döner. Sipariş kalemi Active kalır, hesap satırı Sale kalır.
3. Kırmızı: 1 TL sabit indirimli hesapta iptal 409 `DISCOUNT_EXCEEDS_PAYABLE` beklenir, mevcut kod 200 döner.
4. Kırmızı: garson (grant yok) iptali reddedilir ve grant talebi açılmaz (`EnsureVoidableAsync`).
5. Kontrol: ödemesi ve indirimi olmayan hesapta iptal 200 döner, hesap satırı Waste olur.
6. Yeşil: yukarıdaki dört test geçer; ikram (`/comp`) testleri (`ALKAROS.Host.Experience.Orders.Comp.Tests`) geçmeye devam eder.
7. Mutasyonlar: (a) `EnsureLineChangeKeepsCollectedAsync` içindeki tahsil edilmiş tutar kontrolünü kaldır, (b) indirim kontrolünü kaldır.

## Out of scope

- Ödeme iadesi ve iade akışı (V1-RMD-1284 kapsamı).
- Bekletilen (Held) kursun iptali.
- `DiscountExceedsPayableException` için `BillingSplitApplication` eşlemesi (400 olarak kalır; mevcut sözleşme testi bunu bekler).
- `ApiErrorCatalog.Default`: void ve ikram uç noktaları kendi `Map` fonksiyonunu kullanır; katalog değişmez.
- İstemci (`src/Clients/**`) değişikliği.

## Dependencies

- None

## Acceptance evidence

- Kırmızı: dört yeni test değişiklik öncesi başarısız (fikstür hatası değil, davranış farkı); `evidence/V1-RMD-1288/red-*.log` exit code kayıtlı.
- Yeşil: `dotnet test` ile `ALKAROS.Host.Experience.Orders.VoidSent.Tests`, `ALKAROS.Host.Experience.Orders.Comp.Tests` exit 0; test sayıları kayda geçer.
- Mutasyonlar: (a) ve (b) hedefli testleri kırmızı yapar; her mutasyondan sonra `cp` ile geri alma ve `cmp` eşitliği kayda geçer.
- `evidence/V1-RMD-1288/RESULT.md` ve `REVIEWS.md`: `qa-backend` ve `qa-uctan-uca-akis` bağımsız salt okunur incelemeleri.
- `python tools/plan-audit/plan_audit_tool.py validate` çıktısı, "Validation errors" satırı dahil.
- Semih senaryosu: masada X; hesap 150 nakit ile ödenmiş; mutfağa gönderilmiş X iptal edilmek istenir; ekran iptali reddeder, hesap açık kalır ve okunur.

## Handoff

- None
