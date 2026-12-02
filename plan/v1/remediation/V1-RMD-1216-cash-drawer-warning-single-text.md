# V1-RMD-1216 - Çekmece uyarı metninin tek biçime indirilmesi

- Task ID: V1-RMD-1216
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

Kasa çekmecesi açılamadığında gösterilen uyarı tek metinde birleşir: "Çekmece açılamadı; elle açın ve yazıcı bağlantısını kontrol edin." Kod (cash-session ve split-payment ekranları), testler ve kullanıcı belgeleri aynı metni kullanır. Şu an ekranda "Çekmece açılamadı, elle açın." (split-payment) ve "Çekmece açılamadı; yazıcı bağlantısını kontrol edin." (cash-session) ayrı yazılıyor; belgeler üçüncü bir biçim kullanıyor.

## Owned surface

- `evidence/V1-RMD-1216/**`
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/Clients/Cashier/wwwroot/payments/cash-session/cash-session.js (yalnız çekmece uyarı metni; V13-PUI-002 sahipliğinde)
  - src/Clients/Cashier/wwwroot/payments/split-payment/split-payment.js (yalnız `drawerNotice` metni; V13-PUI-001 sahipliğinde)
  - tests/Clients/StaticApps/split-payment-drawer-notice.test.js (yalnız `NOTICE` sabiti)
  - tests/Clients/StaticApps/cash-session-no-sale.test.js (yalnız çekmece uyarı beklentisi)
  - docs/qa/device-browser-test-plan.md (yalnız "Kasa çekmecesi" bölümündeki uyarı metni satırı)
  - docs/operations/yazici-test-ortami.md (yalnız uyarı metni geçen iki madde; V1-RMD-1213 sahipliğinde)
  - docs/operations/pilot/kasiyer-hizli-baslangic.md (yalnız 22. satırdaki uyarı metni)

## In scope

1. Yeni metin her iki JS dosyasında tek sabit olarak tanımlanır (iki dosya ayrı IIFE; ortak modül eklenmez).
2. `cash-session.js`: `state.error = <sabit> + warning` biçimi korunur; ön ek yeni metin olur.
3. `split-payment.js` `drawerNotice` satırı aynı metni kullanır; `sp-drawer-notice` sınıfı ve `role="status"` değişmez.
4. Testler yeni metni bekler; kırmızı önce bu beklentiyle alınır.
5. Belgeler: `device-browser-test-plan.md`, `yazici-test-ortami.md` (iki madde), `kasiyer-hizli-baslangic.md` (22. satır) yeni metne çevrilir. Grep ile tüm eski metin geçişleri listelenir; sahibi başka görev olan `plan/**` dosyaları (ör. V1-RMD-1139) değiştirilmez, RESULT.md'de listelenir.
6. Mutasyon (cp + cmp, en az 2 mutant): M1 split-payment'ta eski metin → split testi kırmızı; M2 cash-session'da warning eki atılır → cash-session testi kırmızı.

## Out of scope

- Çekmece davranışı, backend hata kodları, yazıcı adresi formu.
- Başka görevlerin plan dosyaları.

## Dependencies

- None

## Acceptance evidence

1. Kırmızı: yeni metin beklentili testler uygulama öncesi exit code 0 değil (`evidence/V1-RMD-1216/red-*.txt`).
2. Yeşil: iki StaticApps test dosyası exit code 0 (vitest tek fork).
3. Grep taraması: `grep -rn "Çekmece açılamadı" src tests docs` çıktısında yalnız yeni metin ve başka görevlerin plan dosyaları kalır (`evidence/V1-RMD-1216/grep-after.txt`).
4. Mutasyon M1 ve M2 kırmızı, `cmp` ile geri alındı.
5. `src/Clients/Cashier/**` değiştiği için client build gate `node tools/client-build-gate/clientBuildGate.js --base <başlangıç commit'i>` exit code 0.
6. Allowlist diff, plan-audit ve consistency-audit temiz; iki bağımsız qa incelemesi `evidence/V1-RMD-1216/REVIEWS.md`.

## Handoff

- None
