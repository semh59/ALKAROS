# V1-RMD-1238 - "18 yaş sınırlı" kutusunun yardım metni ve erişilebilir açıklaması

- Task ID: V1-RMD-1238
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

Ürün düzenleme formundaki "18 yaş sınırlı" kutusunun yardım metni yalnız mutfak bileti uyarısını söylüyor. Kodda bayrağın ikinci bir etkisi var: NFC siparişinde otomatik kabul yapılmaz. Metin, kodda doğrulanmış iki etkiyi de söyleyecek şekilde değişir. Kutuya yardım metni `aria-describedby` ile bağlanır.

Kod kanıtı (bu görev açılmadan önce okundu):

- Mutfak bileti: `src/Modules/Kitchen/TicketLifecycle/KitchenOrderSubmissionDispatcher.cs:75,147,182` bayrağı SQL ile okuyup bilet kalemine yazar. `src/Modules/Kitchen/PrintQueue/EscPosTicketFormatter.cs:100` (üretimde `KitchenPrintDispatchHostedService.cs:188` üzerinden) yazıcı çıktısına "YAS KONTROLU GEREKLI" basar. `src/Clients/PosTerminal/src/features/kitchen-operations/KitchenOperationsWorkspace.tsx:762` mutfak ekranında rozet gösterir.
- NFC: `src/Host/Experience/NfcOrdering/NfcOrderingStore.cs:310-321` bayraklı sepette "güvenilir kanal" otomatik kabulünü yapmaz; sipariş `PendingConfirmation` (garson onayı) durumunda kalır. `NfcOrderingStore.cs:137,218-233` masa boşken (`selfCheckIn`) bayraklı sepette masayı `Reserved` yapar; masa doluysa durum değişmez.
- Bayrak QR yolunu değiştirmez (QR siparişleri zaten garson onayı bekler); bu metne yazılmaz.

## Owned surface

- `evidence/V1-RMD-1238/**`
- `plan/v1/remediation/V1-RMD-1238-age-restricted-flag-help-text.md` (yalnız Status ve Assignee satırları)
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/Clients/PosTerminal/src/features/catalog/CatalogWorkspace.tsx (V1-RMD-368 sahipliğinde; yalnız "18 yaş sınırlı" kutusunun bloğu: yardım metni, yardım elementinin `id`'si ve kutunun `aria-describedby` özniteliği)
  - src/Clients/PosTerminal/src/features/catalog/CatalogWorkspace.age-restricted.test.tsx (V1-RMD-1237 sahipliğinde; yalnız yardım metni ve açıklama testleri)

Tüketici taraması: "18 yaş sınırlı" metni ve `catalog-age-restricted` kimliği yalnız bu iki dosyada geçer (`src/Clients/PosTerminal/src` içinde arama). Migration, csproj, lock dosyası, paket ve Host/Modül kodu değişmez.

## In scope

1. Kırmızı istemci testleri (düzeltme öncesi başarısız olmalı), `CatalogWorkspace.age-restricted.test.tsx` içinde:
   - Düzenleme formunda yardım elementinin metni tam olarak beklenen Türkçe cümleyi içerir.
   - Kutunun `aria-describedby` değeri var ve o `id`'li elementin metni yardım metnine eşittir.
2. Düzeltme `CatalogWorkspace.tsx` içinde, yalnız "18 yaş sınırlı" kutusunun bloğunda:
   - Yardım metni: "Açıksa bu ürün mutfak biletinde ve mutfak yazıcısı çıktısında 18 yaş uyarısı alır. Bu ürünü içeren NFC siparişi otomatik kabul edilmez: sipariş garson onayını bekler; masa boşsa bu durumda rezerve olur."
   - Yardım elementine `id="catalog-age-restricted-hint"`, kutuya `aria-describedby="catalog-age-restricted-hint"`.
3. Yeşil: `CatalogWorkspace.age-restricted.test.tsx` ve `src/features/catalog` altındaki tüm vitest dosyaları; `oxlint --max-warnings=0`; `tsc --noEmit`.
4. Client build gate: `node tools/client-build-gate/clientBuildGate.js --base <görev başlangıç commit'i>` exit code 0.
5. Mutasyon (cp yedeği, geri alma, cmp; en az 2):
   - M1: `aria-describedby` özniteliği kaldırılır → erişilebilirlik testi kırmızı.
   - M2: yardım metni eski cümleye ("Açıksa ürün mutfak biletinde 18 yaş uyarısı alır.") döndürülür → metin testi kırmızı.
6. Kanıt: `evidence/V1-RMD-1238/` altında kırmızı, yeşil, mutasyon, diff, allowlist, client build gate, plan-audit ve consistency-audit çıktıları; SHA256 özeti.

## Out of scope

- Yarım porsiyon kutusunun (`catalog-half-portion`) açıklama bağlantısı; aynı eksik vardır ama V1-RMD-803 kapsamındadır ve bu görevde değişmez.
- `catalog.css` ve stil değişiklikleri (kutu yerleşimi, dokunma alanı).
- Bayrağın backend davranışı, NFC kabul kuralı, mutfak bileti veya yazıcı biçimi.
- Oluşturma formu (bayrak yalnız düzenlemede gösterilir).

## Dependencies

- V1-RMD-1237

## Acceptance evidence

1. Kırmızı: iki yeni test düzeltme öncesi başarısız (`evidence/V1-RMD-1238/red-client.txt`).
2. Yeşil: vitest ve lint/typecheck exit code 0 (`evidence/V1-RMD-1238/green-*.txt`).
3. Client build gate exit code 0 (`evidence/V1-RMD-1238/client-build-gate.txt`).
4. M1 ve M2 kırmızı; cp yedeği ve cmp ile geri alındı (`evidence/V1-RMD-1238/mutation-*.txt`).
5. Allowlist diff, `plan_audit_tool.py validate` ve `consistency_audit.py` temiz; iki bağımsız salt okunur qa incelemesi (`qa-frontend`, `qa-ux-tasarim`) `evidence/V1-RMD-1238/REVIEWS.md` içinde.

## Handoff

- None
