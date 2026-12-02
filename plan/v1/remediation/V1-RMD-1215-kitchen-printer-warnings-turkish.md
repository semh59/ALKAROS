# V1-RMD-1215 - Mutfak yazıcı uyarıları: İngilizce sızıntının Türkçe metinle kapatılması

- Task ID: V1-RMD-1215
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

Mutfak ekranında yazıcı teslimatı belirsiz kaldığında gösterilen `crashReason` ham exception metni (ör. "Printer 192.168.1.7:9100 reports it is out of paper ... delivery is unconfirmed.") kullanıcıya gösterilmez. Ekran, `crashReason` değerinden bağımsız, sabit bir Türkçe metin gösterir. Ham metin yalnız log ve veritabanında kalır (kod İngilizce, UI_STYLE_GUIDE §1 ve §3).

## Owned surface

- `evidence/V1-RMD-1215/**`
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/Clients/PosTerminal/src/features/kitchen-operations/models.ts (yalnız yeni `printerDeliveryReasonText` yardımcısı)
  - src/Clients/PosTerminal/src/features/kitchen-operations/KitchenOperationsWorkspace.tsx (yalnız `UnknownPanel` içindeki `delivery.crashReason ?? "ACK alınamadı"` ifadesi; bağımlılık V1-RMD-1214)
  - src/Clients/PosTerminal/src/features/kitchen-operations/KitchenOperationsWorkspace.test.tsx (yalnız belirsiz teslimat metni testleri; bağımlılık V1-RMD-1214)

## In scope

1. `models.ts`: `printerDeliveryReasonText(reason: string | null): string` sabit Türkçe metin döndürür ("Yazıcıdan teslim onayı alınamadı; fiş basılmış olabilir."). `reason` içeriği ekrana yazılmaz.
2. `KitchenOperationsWorkspace.tsx` `UnknownPanel` satırı bu yardımcıyı kullanır.
3. Testler (`KitchenOperationsWorkspace.test.tsx` içinde): `crashReason` İngilizce ("Printer ... reports it is out of paper ... delivery is unconfirmed.") verilen teslimatta metin İngilizce kelime içermez (`/\b(Printer|delivery|unconfirmed|paper|printer)\b/` yok) ve Türkçe sabit metin görünür. Kırmızı önce bu testte.
4. Yazıcı adı ve durum etiketleri zaten Türkçe; ek çeviri yapılmaz.
5. Mutasyon (cp + cmp, en az 2 mutant): M1 yardımcının `reason` değerini geri döndürmesi → İngilizce sızıntı testi kırmızı; M2 `reason` null iken boş metin → sabit metin testi kırmızı.

## Out of scope

- Backend exception mesajlarının İngilizce kalması (kod kuralı) ve TcpEscPosPrinterTransport.cs değişikliği.
- Yazıcı kağıt durumunu ekranda ayrıntılı gösterme (ayrı ürün kararı gerekir).
- Yazıcı adresi formu (V1-RMD-1217).

## Dependencies

- V1-RMD-1214

## Acceptance evidence

1. Kırmızı: yeni test uygulama öncesi exit code 0 değil (`evidence/V1-RMD-1215/red-*.txt`).
2. Yeşil: `KitchenOperationsWorkspace.test.tsx` vitest exit code 0.
3. `src/Clients/PosTerminal/**` değiştiği için `node tools/client-build-gate/clientBuildGate.js --base <başlangıç commit'i>` exit code 0.
4. Mutasyon M1 ve M2 kırmızı, `cmp` ile geri alındı.
5. Manuel senaryo: yazıcı simülatörü `--fault paper-out` ile mutfak ekranındaki "Doğrulanamayan teslimatlar" kartında İngilizce metin yok, Türkçe sabit metin var.
6. Allowlist diff, plan-audit ve consistency-audit temiz; iki bağımsız qa incelemesi `evidence/V1-RMD-1215/REVIEWS.md`.

## Handoff

- None
