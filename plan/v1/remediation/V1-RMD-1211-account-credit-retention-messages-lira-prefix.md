# V1-RMD-1211 - Cari hesap, vade ve saklama mesajlarında TL tutarı ₺ önde yazılır

- Task ID: V1-RMD-1211
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

Kullanıcıya dönen cari hesap, vade (kredi limiti ve vadesi geçmiş borç) ve saklama (anonimleştirme engeli) mesajları tutarı `40,00 TL` yerine proje standardı `₺40,00` (₺ önde, tr-TR, iki ondalık) biçiminde yazar. Yalnız kullanıcıya görünen metinler değişir; kural, hata kodu ve sayısal davranış aynı kalır.

Ortak biçimlendirici: Host'taki `DualScreenApplication.FormatLira` yalnız Host'tan erişilebilir; modüller Host'a referans vermez (modül sınırı). Bu yüzden modüllerdeki mevcut özel biçimleyiciler (`CreditTermsCreditPolicy.Money`, `OutstandingBalanceRetentionGuard` içi) yerinde ₺ önekiyle kullanılır; yeni ortak proje açılmaz. Host dosyası `FormatLira` kullanır.

## Owned surface

- `evidence/V1-RMD-1211/**`
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/Modules/CustomerAccounts/CreditTerms/CreditTermsCreditPolicy.cs
  - src/Modules/CustomerAccounts/Retention/OutstandingBalanceRetentionGuard.cs
  - src/Host/Experience/CustomerAccounts/DualScreenApplication.CustomerAccounts.cs
  - tests/Modules/CustomerAccounts/BillCharges/AccountChargeHandlerTests.cs
  - tests/Modules/CustomerAccounts/BillCharges/OutstandingBalanceRetentionGuardTests.cs
  - tests/Host/Experience/CustomerAccounts/CustomerAccountsHttpTests.cs

## In scope

1. Kırmızı önce: beklenen metinler `₺` ile güncellenir ve testler başarısız olduğu görülür.
2. Değişiklikler:
   - CreditTerms: vade aşımı (`₺{Money(overdue)}`), limit aşımı (bakiye, yeni borç, limit için `₺`).
   - Retention: borç ve alacak mesajı (`₺{amount}`).
   - Host: `Tahsilat, müşterinin ₺{borç} borcunu aşıyor.` `FormatLira` ile; bu iş için kullanılmayan `TurkishCulture` alanı kaldırılır.
3. Mevcut testler (AccountChargeHandlerTests, OutstandingBalanceRetentionGuardTests, CustomerAccountsHttpTests) yeni metne göre güncellenir.
4. Mutasyon (`cp` yedeği + `cmp`): en az 2 mutant; (M1) CreditTerms vade mesajında `₺` öneki kaldırılır, (M2) Retention alacak mesajı eski `TL` soneki ile yazılır; her biri ilgili testte kırmızı olmalı.
5. Modül mimari testleri (`tests/Architecture/ModuleBoundaries`) geçer.
6. İki bağımsız qa-* incelemesi (salt okunur).

## Out of scope

- Ortak para biçimlendirici projesi veya BuildingBlocks değişikliği; modüller arası yeni bağımlılık; kasiyer, müşteri ekranı ve fiş metinleri; sayısal kural, hata kodu veya HTTP durum kodu değişikliği; diğer modüllerdeki TL metinleri.

## Dependencies

- V1-RMD-1208

## Acceptance evidence

1. Kırmızı test çıktısı (beklenen `₺` metinleri), yeşil çıktı (geçen/toplam), mutant çıktıları ve hangi testte kırıldığı, `cmp` geri alma çıktısı.
2. Modül sınır/mimari testi ve ilgili CustomerAccounts testleri exit code 0.
3. İki bağımsız qa-* incelemesi.
4. Elle senaryo: müşterinin cari limiti 500 TL, bakiyesi 450 TL iken 100 TL borç yazılmaya çalışılır; hata metninde `₺450,00` ve `₺100,00` ve `₺500,00` görünür.

## Handoff

- None
