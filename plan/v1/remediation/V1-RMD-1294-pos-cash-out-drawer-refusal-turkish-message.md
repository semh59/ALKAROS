# V1-RMD-1294 - PosTerminal nakit iade kasa yetersizliği mesajı Türkçe ve yönlendirmeli olsun

- Task ID: V1-RMD-1294
- Status: Planned
- Assignee: claude-code-session_019vXeYVDDDQFRXvswLw96dC
- Work type: implementation
- Surface state: Existing

## Goal

V1-RMD-1293 incelemesinde (qa-uctan-uca-akis, orta): sunucu nakit iadesi kasada yetmediğinde 409 `CASH_OUT_EXCEEDS_DRAWER` döner, ama PosTerminal `describeRefundFailure` (`src/Clients/PosTerminal/src/features/billing/refundApi.ts`) bu kodu tanımıyor; müdür genel "Hesap veya iade isteği değişmiş" mesajını görüp boşuna yeniden dener. Bu görev yalnız istemci eşlemesine Türkçe ve yönlendirmeli bir mesaj ekler: "Kasada bu iadeyi ödeyecek kadar nakit yok. Önce kasaya nakit girişi yapın." Sunucu kodu ve metni değişmez.

## Owned surface

- `plan/v1/remediation/V1-RMD-1294-pos-cash-out-drawer-refusal-turkish-message.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1294/**`
- Sınırlı ek — aşağıdaki yollar başka görevlerin sahipliğindedir; bu görev yalnız listelenen değişikliği yapar:

  - src/Clients/PosTerminal/src/features/billing/refundApi.ts (yalnız `describeRefundFailure` içinde 409 `CASH_OUT_EXCEEDS_DRAWER` dalı)
  - src/Clients/PosTerminal/src/features/billing/refundApi.test.ts (yalnız bu kod için bir test)

## In scope

1. Kırmızı: `describeRefundFailure` 409 `CASH_OUT_EXCEEDS_DRAWER` için genel mesaj döner; test beklenen Türkçe metni doğrular ve kırmızı kalır.
2. Yeşil: 409 `CASH_OUT_EXCEEDS_DRAWER` için yönlendirmeli Türkçe mesaj; diğer kodlar değişmez.
3. Regresyon: `refundApi.test.ts` ve `RefundPanel.test.tsx` (vitest) exit 0.
4. Mutasyon: 409 dalı kaldırılır; yeni test kırmızı olur; `cp` geri alma ve `cmp` eşitliği.
5. İstemci sözlük kontrolü: mesaj Türkçe, İngilizce sızıntı yok (UI_STYLE_GUIDE §4).

## Out of scope

- Sunucu tarafı hata kodu ve metni (`ApiErrorCatalog`, `BillingSplitApplication.cs`).
- Eski kasiyer ekranları (`split-payment.js`, `cash-session.js`) metni.
- İade isteğinin ödenek yolunda `Requested` kalması (ürün kararı).

## Dependencies

- None

## Acceptance evidence

- Kırmızı: yeni test değişiklik öncesi başarısız; `evidence/V1-RMD-1294/red-*.log` exit code kayıtlı.
- Yeşil: vitest ilgili dosyalar exit 0; test sayıları kayda geçer.
- Mutasyon: 409 dalı kaldırıldığında test kırmızı olur; `cp` ve `cmp` kayda geçer.
- `evidence/V1-RMD-1294/RESULT.md` ve `REVIEWS.md`: `qa-ux-tasarim` ve `qa-uctan-uca-akis` bağımsız salt okunur incelemeleri.
- `python tools/plan-audit/plan_audit_tool.py validate` çıktısı, "Validation errors" satırı dahil.

## Handoff

- None
