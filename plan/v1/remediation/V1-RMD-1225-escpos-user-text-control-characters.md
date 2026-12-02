# V1-RMD-1225 - Kullanıcı metnindeki kontrol karakterlerinin fişe girmesinin engellenmesi

- Task ID: V1-RMD-1225
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

`EscPosTicketFormatter` kullanıcı kaynaklı metni (ürün adı, seçenek özeti, not, masa, istasyon, sipariş no) ham olarak fişe yazar. Not içine ESC (0x1B) gömülürse `ESC p` dizisi yazıcıya gider ve çekmece açılabilir; `GS V` ile kesme tetiklenebilir. Düzeltme: bu alanlar yazdırılmadan önce C0/C1 kontrol karakterlerinden süzülür. Satır sonları boşluğa döner; sekme davranışı değişmez. Formatter'ın kendi komut baytları ve çekmece komutu (`EscPosCashDrawer`) etkilenmez.

## Owned surface

- `evidence/V1-RMD-1225/**`
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - tests/Modules/Kitchen/PrintQueue/EscPosUserTextTests.cs (yeni dosya, bu görevin testleri; V1-KIT-003 dizinindeki yeni dosya)
  - src/Modules/Kitchen/PrintQueue/EscPosTicketFormatter.cs (yalnız kullanıcı alanlarını süzen yardımcı ve alan satırları; V1-RMD-130 sahipliğinde)

## In scope

1. Kırmızı: her kullanıcı alanı için (ürün adı, seçenek özeti, not, masa, istasyon, sipariş no) kontrol karakteri içeren değer ile `FormatToEscPosBytes` çağrılır; gövde baytlarında 0x00-0x1F (0x0A ve 0x0D hariç), 0x7F ve `1B 70` dizisi bulunursa test kırmızıdır.
2. Düzeltme: `EscPosTicketFormatter` içinde tek özel yardımcı (`UserText`): `ReplaceLineEndings(" ")` ile satır sonlarını boşluğa çevirir, sonra `char.IsControl` olan karakterleri atar; sekme (0x09) korunur. Yardımcı, ürün, seçenek, not, masa, istasyon ve sipariş no interpolasyonlarında kullanılır.
3. Türkçe karakterler (ÇĞİÖŞÜ çğıöşü) ve ₺ değeri bu görevde değişmez (₺→TL dönüşümü 1224 ve 1226 kapsamındadır).
4. Yeşil: `EscPosUserTextTests`, `PrinterLabFixtureTests`, `PrintQueueUnitTests`, `TcpEscPosPrinterTransportTests`, `CashDrawerKickTests` sınıfları exit 0 (çekmece yolunun değişmediğinin kanıtı).
5. Mutasyon (cp yedeği + cmp geri alma, en az 2): M1 not alanında `UserText` çağrısı kaldırılır → not enjeksiyon testi kırmızı; M2 satır sonlarının boşluğa çevrilmesi kaldırılır (kontrol süzülür ama `\n` kalır) → satır sonu testi kırmızı.
6. Printer-check (`tools/printer-lab/printer-check.mjs`) test fişi metni sabittir; kullanıcı girdisi almaz. Bu görev bunu kanıt olarak kayda geçirir, dosyayı değiştirmez.

## Out of scope

- `Encode` ve `EscPosEncoding.cs` (bayt katmanı değişmez; sim ve fixture değişmez).
- Sütun hizalaması ve ₺ genişliği (V1-RMD-1226).
- Müşteri adı ve müşteri notu: bu formatter bu alanları fişe yazmaz; kapsam dışıdır.
- Eski, kaydedilmiş iş payload'ları: yeniden yazdırma yolunun eski payload'ı nasıl gönderdiği bu görevde değiştirilmez; kalan risk olarak raporlanır.

## Dependencies

- V1-RMD-130
- V1-RMD-1224

## Acceptance evidence

1. Kırmızı: enjeksiyon testleri düzeltme öncesi başarısız (`evidence/V1-RMD-1225/red-*.txt`).
2. Yeşil: ilgili PrintQueue sınıfları ve `CashDrawerKickTests` exit code 0 (`evidence/V1-RMD-1225/green-*.txt`).
3. Mutasyon M1 ve M2 kırmızı, `cmp` ile geri alındı.
4. Allowlist diff, `plan_audit_tool.py validate` ve `consistency_audit.py` temiz; iki bağımsız qa incelemesi (`qa-test-kalitesi`, `qa-guvenlik-yetki`) `evidence/V1-RMD-1225/REVIEWS.md`.

## Handoff

- None
