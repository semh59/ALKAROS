# V1-RMD-1292 - Ödenmiş hesapta kalem iptali reddi iadenin yolunu söylesin

- Task ID: V1-RMD-1292
- Status: InProgress
- Assignee: claude-code-session_019vXeYVDDDQFRXvswLw96dC
- Work type: implementation
- Surface state: Existing

## Goal

V1-RMD-1288 incelemesinde (qa-uctan-uca-akis) açık kalan bulgu: mutfağa gönderilmiş kalem iptali, hesap ödenmişken reddedildiğinde kullanıcıya dönen mesaj iadenin nasıl yapılacağını söylemiyor. Garson "bu hesap değiştirilemez" görüp takılır. Bu görev yalnız reddin Türkçe mesajına iade adımını ekler; hata kodu ve HTTP durumu değişmez.

## Owned surface

- `plan/v1/remediation/V1-RMD-1292-paid-bill-void-refusal-names-the-refund-step.md` (yalnız Status satırı)
- `evidence/V1-RMD-1292/**`
- Sınırlı ek — aşağıdaki yollar başka görevlerin sahipliğindedir; bu görev yalnız listelenen değişikliği yapar:

  - src/Host/Experience/Orders/OrderManagementEndpoints.cs (yalnız hata eşleme tablosunda, ödenmiş hesap iptal reddinin mesajı; kodlar aynı kalır)
  - tests/Host/Experience/Orders/VoidSent/SentItemVoidMoneyHttpTests.cs (yalnız ödenmiş hesap iptali için bir mesaj içerik testi)

## In scope

1. Kırmızı: ödenmiş (Paid) hesapta mutfağa gönderilmiş kalemin iptali 409 döner; mesaj "iade" kelimesini içermez; mevcut kod bu koşulda yanıt verir ve test kırmızı kalır.
2. Yeşil: mesaj, ödemenin önce iade edilmesi gerektiğini Türkçe söyler; kod (`409`) ve iptal edilmeyen kalem davranışı değişmez.
3. Regresyon: `ALKAROS.Host.Experience.Orders.VoidSent.Tests` filtreli koşu exit 0; `DisplayName~VoidSent` içindeki mevcut testler geçer.
4. Mutasyon: mesaj eski metne döndürülür; yeni test kırmızı olur; `cp` geri alma ve `cmp` eşitliği.

## Out of scope

- Onaylı grant'in reddedilen iptalde Granted kalması (ayrı bulgu).
- Hata kodlarının (`ApiErrorCatalog`) değişmesi.
- İstemci (`src/Clients/**`) değişikliği.

## Dependencies

- None

## Acceptance evidence

- Kırmızı: yeni test değişiklik öncesi başarısız; `evidence/V1-RMD-1292/red-*.log` exit code kayıtlı.
- Yeşil: VoidSent filtreli koşu exit 0; test sayıları kayda geçer.
- Mutasyon: hedefli test kırmızı olur; `cp` ve `cmp` kayda geçer.
- `python tools/plan-audit/plan_audit_tool.py validate` çıktısı, "Validation errors" satırı dahil.

## Handoff

- None
