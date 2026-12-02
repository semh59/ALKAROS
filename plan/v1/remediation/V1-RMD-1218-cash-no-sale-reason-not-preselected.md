# V1-RMD-1218 - Satış yok gerekçesi: görünen seçim ile gerçek seçimin eşitlenmesi

- Task ID: V1-RMD-1218
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

Kasiyer "Satış yok" ekranını açtığında hiçbir gerekçe seçili değildir ve "Çekmeceyi aç" düğmesi bir gerekçe seçilene kadar devre dışıdır; yanında "Çekmeceyi açmak için bir gerekçe seçin." yazar. Bugün ekran açılınca `applyOpenNoSaleForm` ilk chip'e odaklanıyor; Chromium bunu görünür seçim gibi gösteriyor (aria snapshot `[active]`), oysa seçili değil ve ilk "Çekmeceyi aç" basışı "Bir gerekçe seçin." hatası veriyor.

## Owned surface

- `evidence/V1-RMD-1218/**`
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/Clients/Cashier/wwwroot/payments/cash-session/cash-session.js (yalnız açılış odağı ve gönderim düğmesi; V13-PUI-002 sahipliğinde, bağımlılık V1-RMD-1216)
  - src/Clients/Cashier/wwwroot/payments/cash-session/cash-session.css (yalnız chip odak/seçim vurgusu; V13-PUI-002 sahipliğinde)
  - tests/Clients/StaticApps/cash-session-no-sale.test.js (yalnız seçim ve düğme durumu testleri; bağımlılık V1-RMD-1216)

## In scope

1. `cash-session.js`: açılışta ilk chip'e odaklanma kaldırılır; odak form başlığına (`tabindex="-1"`) gider. Not alanına odak verilmez (klavye açılmasın).
2. Gönderim düğmesi (`id="no-sale-submit"`): `state.noSaleReason` boşken `disabled`; altında `id="no-sale-reason-hint"` ile "Çekmeceyi açmak için bir gerekçe seçin." Seçim yapılınca düğme etkinleşir.
3. Chip'ler `aria-pressed` ile yalnız gerçek seçimi gösterir; odak halkası seçim gibi vurgulanmaz (`:focus-visible` dışında vurgu CSS'te yoktur).
4. Sunucu `CASH_DRAWER_REASON_INVALID` ve istemci "Bir gerekçe seçin." yanıtı savunma olarak kalır.
5. Testler (`cash-session-no-sale.test.js` içinde, kırmızı önce): açılışta hiçbir chip `aria-pressed="true"` değil, `document.activeElement` bir chip değil, gönderim düğmesi `disabled`, ipucu görünür; "Bozuk para" tıklanınca düğme etkin ve `aria-pressed="true"` yalnız o chip'te.
6. Gerçek Chromium kanıtı: Host `serve` (compose yok) + Playwright ile açılış ekran görüntüsü ve aria snapshot; `evidence/V1-RMD-1218/chromium-*`. Kanıt yazılmadan `Done` olmaz.
7. Mutasyon (cp + cmp, en az 2 mutant): M1 odak ilk chip'e geri konur → odak testi kırmızı; M2 düğme `disabled` kaldırılır → devre dışı testi kırmızı.

## Out of scope

- Çıkış (IN/OUT) gerekçe chip'leri.
- Sunucu gerekçe kodları, denetim kaydı, çekmece sürücüsü.

## Dependencies

- V1-RMD-1216

## Acceptance evidence

1. Kırmızı: yeni testler uygulama öncesi exit code 0 değil (`evidence/V1-RMD-1218/red-*.txt`).
2. Yeşil: `tests/Clients/StaticApps/cash-session-no-sale*.test.js` exit code 0 (vitest tek fork).
3. Chromium: açılışta tüm chip'lerde `aria-pressed="false"`, `document.activeElement` chip değil, düğme `disabled`; "Bozuk para" seçiminden sonra düğme etkin (`evidence/V1-RMD-1218/chromium-*.txt` ve ekran görüntüsü).
4. Mutasyon M1 ve M2 kırmızı, `cmp` ile geri alındı.
5. `src/Clients/Cashier/**` değiştiği için client build gate `node tools/client-build-gate/clientBuildGate.js --base <başlangıç commit'i>` exit code 0.
6. Allowlist diff, plan-audit ve consistency-audit temiz; iki bağımsız qa incelemesi `evidence/V1-RMD-1218/REVIEWS.md`.

## Handoff

- None
