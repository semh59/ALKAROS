# V1-RMD-1240 - "18 yaş sınırlı" yardım metni: NFC mutfak zamanlaması ve otomatik red

- Task ID: V1-RMD-1240
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

V1-RMD-1238 yardım metni NFC etkisini eksik anlatıyor: bu ürünü içeren NFC siparişi garson onayından önce mutfağa iletilir, ama garson onaylamazsa otomatik reddedilir. Bu görev metni iki davranışla düzeltir ve süreyi metne yazmaz. Kod kanıtı (bu görev açılmadan önce okundu):

- Mutfağa önce iletim: `src/Host/Experience/NfcOrdering/NfcOrderingStore.cs:300-309` bayraklı sepette de `SubmitOrderCommand` çağırır ("doğrudan mutfağa iletildi"); sipariş sonra `PendingConfirmation` durumuna geçer.
- Otomatik red: `src/Host/Experience/Orders/PendingOrderConfirmation/QrOrderExpiryHostedService.cs:150-158` `PendingConfirmation` NFC siparişini, mutfak siparişin hiçbir kalemine başlamadıysa (`kitchen_ticket_items.status` `Queued` veya `Cancelled` dışında değilse) süre sonunda reddeder.
- Süre ayarlıdır: `src/Modules/Settings/QrOrderExpiry/QrOrderExpirySetting.cs` (varsayılan 5 dakika). Metin sayı yazmaz; "ayarlanan süre" denir.

## Owned surface

- `evidence/V1-RMD-1240/**`
- `plan/v1/remediation/V1-RMD-1240-age-restricted-hint-nfc-kitchen-timing.md` (yalnız Status ve Assignee satırları)
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/Clients/PosTerminal/src/features/catalog/CatalogWorkspace.tsx (V1-RMD-368 sahipliğinde; yalnız "18 yaş sınırlı" kutusunun yardım metni bloğu)
  - src/Clients/PosTerminal/src/features/catalog/CatalogWorkspace.age-restricted.test.tsx (V1-RMD-1237 sahipliğinde; yalnız yardım metni testi)

Tüketici taraması: "18 yaş sınırlı" metni yalnız bu iki dosyada geçer. Migration, csproj, lock dosyası, paket ve Host/Modül kodu değişmez.

## In scope

1. Kırmızı istemci testi (düzeltme öncesi başarısız olmalı): `CatalogWorkspace.age-restricted.test.tsx` içindeki metin testi yeni tam metni bekler.
2. Düzeltme `CatalogWorkspace.tsx` içinde yalnız yardım metninde. Yeni metin:
   "Açıksa bu ürün mutfak biletinde ve mutfak yazıcısı çıktısında 18 yaş uyarısı alır. Bu ürünü içeren NFC siparişi garson onayından önce mutfağa iletilir, ama otomatik kabul edilmez. Garson onaylamazsa ve mutfak siparişin hiçbir kalemine başlamadıysa, sipariş ayarlanan süre dolunca otomatik reddedilir. Masa boşsa sipariş masayı rezerve eder."
   `id` ve `aria-describedby` aynen kalır.
3. Yeşil: `src/features/catalog` altındaki tüm vitest dosyaları; `oxlint --max-warnings=0`; `tsc --noEmit`.
4. Client build gate: `node tools/client-build-gate/clientBuildGate.js --base <görev başlangıç commit'i>` exit code 0.
5. Mutasyon (cp yedeği, geri alma, cmp; en az 2):
   - M1: yardım metni V1-RMD-1238 cümlesine döndürülür (mutfak zamanlaması ve red yok) → metin testi kırmızı.
   - M2: `aria-describedby` özniteliği kaldırılır → erişilebilirlik testi kırmızı.
6. Kanıt: `evidence/V1-RMD-1240/` altında kırmızı, yeşil, mutasyon, diff, allowlist, client build gate, plan-audit ve consistency-audit çıktıları; SHA256 özeti.

## Out of scope

- Yarım porsiyon kutusu (V1-RMD-803).
- Otomatik red süresinin değeri, ayar ekranı ve `ExpiryReason` metni.
- NFC kabul kuralı, mutfak bileti veya yazıcı biçimi, rezervasyon kuralı.
- Stil değişiklikleri.

## Dependencies

- V1-RMD-1238

## Acceptance evidence

1. Kırmızı: yeni metin testi düzeltme öncesi başarısız (`evidence/V1-RMD-1240/red-client.txt`).
2. Yeşil: vitest, lint ve typecheck exit code 0 (`evidence/V1-RMD-1240/green-*.txt`).
3. Client build gate exit code 0 (`evidence/V1-RMD-1240/client-build-gate.txt`).
4. M1 ve M2 kırmızı; cp yedeği ve cmp ile geri alındı (`evidence/V1-RMD-1240/mutation-*.txt`).
5. Allowlist diff, `plan_audit_tool.py validate` ve `consistency_audit.py` temiz; `evidence/V1-RMD-1240/REVIEWS.md` içinde iki bağımsız salt okunur qa incelemesi (`qa-frontend`, `qa-ux-tasarim`).

## Handoff

- None
