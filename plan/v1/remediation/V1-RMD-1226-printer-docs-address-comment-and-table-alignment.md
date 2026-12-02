# V1-RMD-1226 - Yazıcı belgesi, adres kuralı metni ve ₺ sütun hizalaması

- Task ID: V1-RMD-1226
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

Üç ayrı düzeltme: (a) `docs/operations/yazici-test-ortami.md` satır 89 ₺ işaretinin `?` basıldığını yazıyor; artık `TL` basılıyor. (b) `KitchenOperationsStore.RequirePrivateAddress` yorumu ve hata metni yeni adres kuralını yansıtmıyor (loopback literal kabul edilir; ad bağlantı anında özel IPv4'e çözülür); hata metni Türkçe olur. (c) Fiş MASA satırında `PadRight`/`PadLeft` ₺ işaretini 1 karakter sayar, basılan `TL` 2 karakterdir; sütun hesabı kodlanmış (basılan) metne göre yapılır.

## Owned surface

- `evidence/V1-RMD-1226/**`
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - tests/Modules/Kitchen/PrintQueue/EscPosTableLineTests.cs (yeni dosya, bu görevin testleri; V1-KIT-003 dizinindeki yeni dosya)
  - src/Modules/Kitchen/PrintQueue/EscPosEncoding.cs (yalnız `ToPrintable` ortak ₺→TL yardımcısı ve `Encode` içinde onu çağırması; V1-RMD-1224 sahipliğinde)
  - src/Modules/Kitchen/PrintQueue/EscPosTicketFormatter.cs (yalnız MASA satırının sütun hesabı; V1-RMD-130 ve V1-RMD-1225 sahipliğinde)
  - src/Host/Experience/KitchenOperations/KitchenOperationsStore.cs (yalnız `RequirePrivateAddress` yorumu ve hata metni; V1-RMD-1217 sahipliğinde)
  - src/Host/Composition/Errors/ApiErrorCatalog.cs (yalnız bu adres hata metninin sözlük karşılığı gerekirse; sahibi V1-RMD-1217 hata katalogu kalıbı)
  - docs/operations/yazici-test-ortami.md (yalnız satır 89 ₺ maddesi; V1-RMD-1213 ve V1-RMD-1222 sahipliğinde)

## In scope

1. Belge: satır 89 "Ürün ₺ yerine `?` basar" ifadesi "₺ `TL` olarak basılır (V1-RMD-1224)" olur; başka ₺ veya `?` iddiası `docs/` içinde taranır ve yalnız bu satır değişir.
2. Adres: `RequirePrivateAddress` yorumu "bir ana bilgisayar adı veya IPv4 literal (özel ya da loopback); ad, bağlantı anında özel IPv4'e çözülmelidir" biçimine gelir; hata metni Türkçe olur ve `ApiErrorCatalog` kalıbına uyar.
3. Hizalama: `ToPrintable(string)` (`EscPosEncoding`) ₺→TL dönüşümünü yapar; `Encode` onu kullanır (davranış değişmez). Formatter MASA satırında padding'i `ToPrintable(...).Length` ile hesaplar.
4. Kırmızı: `EscPosTableLineTests` masa adı `"1₺"` ile MASA satırının basılan uzunluğu 42'yi aşar (43) → kırmızı; düzeltme sonrası her satır ≤ 42 bayt.
5. Yeşil: ilgili PrintQueue sınıfları (`EscPosTableLineTests`, `PrinterLabFixtureTests`, `PrintQueueUnitTests`) exit code 0.
6. Mutasyon (cp yedeği + cmp geri alma, en az 2): M1 padding hâlâ ham `.Length` ile hesaplanır → hizalama testi kırmızı; M2 `ToPrintable` `TL` yerine `T L` döndürür → 1224 lira testleri kırmızı.
7. Adres metni: `KitchenOperationsStore` test sınıfı (ilgili Host testi) exit code 0; mesaj Türkçe ve İngilizce sızıntı yok.

## Out of scope

- Uzun masa adlarının (42 sütunu tek başına aşan) sarılması veya kesilmesi: bu görev yalnız ₺ kaynaklı sapmayı düzeltir. Uzun ASCII masa adı taşması mevcut davranıştır ve kalan risk olarak raporlanır.
- Yazıcı adres doğrulama kuralının kendisi (V1-RMD-1217, 1219, 1221 davranışı değişmez).
- Kullanıcı alanlarındaki kontrol karakterleri (V1-RMD-1225).
- Ekran (istemci) metinleri.

## Dependencies

- V1-RMD-1224
- V1-RMD-1225
- V1-RMD-1217
- V1-RMD-1222

## Acceptance evidence

1. Kırmızı: `EscPosTableLineTests` düzeltme öncesi başarısız (`evidence/V1-RMD-1226/red-*.txt`).
2. Yeşil: ilgili PrintQueue sınıfları ve Host adres testleri exit code 0 (`evidence/V1-RMD-1226/green-*.txt`).
3. Mutasyon M1 ve M2 kırmızı, `cmp` ile geri alındı.
4. Belge satırı ve ₺/`?` taraması `evidence/V1-RMD-1226/doc-scan.txt`; allowlist diff, `plan_audit_tool.py validate` ve `consistency_audit.py` temiz; iki bağımsız qa incelemesi (`qa-test-kalitesi`, `qa-dokuman-bagimlilik`) `evidence/V1-RMD-1226/REVIEWS.md`.

## Handoff

- None
