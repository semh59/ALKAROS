# V1-RMD-1221 sonuç

## Durum: KAPATILDI, KABUL KOŞULU KISMEN KARŞILANDI (34/35)

Plan kabul koşulu `CashDrawerHttpTests` 35/35 ister. Bu koşul karşılanmadı: 35 testten 34'ü geçiyor. Kalan tek kırmızı test `APrinterThatNeverAnswersHoldsTheCashPaymentForAboutASecondAtMost`, 192.0.2.1 (halka açık TEST-NET adresi) kullanıyor. Bu adres 1217 aralık kuralıyla (halka açık literal) zaten reddediliyordu; 1221 bu kuralı değiştirmedi. Test yüzeyi bu görevde değiştirilemedi. Düzeltme V1-RMD-1223 ile yapılır.

## Değişiklik

- `src/Modules/Settings/CashDrawer/CashDrawerSettings.cs`: `IsValidPrinterHost` loopback literal (127/8) ve `localhost` kabul eder; halka açık ve link-local literal reddedilir. Ad sözdizimi kuralı değişmedi. Kök neden: aynı doğrulayıcı kasa adresi okunurken de kullanıldığı için loopback adresi okuma anında geçersiz sayılıyor ve çekmece darbesi gönderilmiyordu (1217 kaynaklı gerileme).
- `src/Clients/PosTerminal/src/features/kitchen-operations/models.ts`: istemci aynası aynı kural (127 kabul, `localhost` kabul); ret mesajı yeni kuralı anlatır.
- `KitchenOperationsWorkspace.tsx`: adres ipucu paragrafı simülatör için 127.0.0.1 ve localhost'u anlatır.
- Testler: `CashDrawerSettingsTests` (127.0.0.1, localhost, LOCALHOST kabul Theory'sine), `KitchenOperationsHttpTests` (localhost ve 127.0.0.1 ret verisinden çıkarıldı; `::1` ret kaldı, IPv6 kayıt formatında yok), `printerInputError.test.ts` (loopback kabul testi, mesaj güncellemesi).

## Kanıt

- Kırmızı: `red-settings-tests.txt` 3 başarısız (127.0.0.1, localhost, LOCALHOST); `red-vitest.txt` 4 başarısız (loopback kabul).
- Yeşil:
  - `CashDrawerSettingsTests`: 55/55 (`green-settings-tests.txt`).
  - Client `kitchen-operations`: 9 dosya, 149/149 (`green-vitest-kitchen-operations.txt`).
  - `KitchenOperationsHttpTests` yazıcı adresi ve yazıcı filtreleri: 40/40 (`green-host-kitchen-tests.txt`).
  - `CashDrawerHttpTests`: 34/35 (`green-host-cash-drawer-tests.txt`). Kırmızı tek test yukarıda açıklandı. Önceki durum 13/35 (1221 öncesi, baseline ile aynı).
- Mutasyon (cp yedeği + cmp geri alma, `CashDrawerSettingsTests`):
  - M1 loopback kontrolü kaldırıldı: 1 başarısız (`mut-M1-loopback-check-removed-test.txt`).
  - M2 172 aralığı açıldı (yalnız ilk oktet 172): 2 başarısız (`mut-M2-172-range-open-test.txt`).
  - Dosya cmp ile geri alındı, yeniden derlendi.
- İstemci derleme kapısı: `node tools/client-build-gate/clientBuildGate.js --base 5e30e15aa` exit 0 (`client-build-gate.txt`).
- Bağımsız incelemeler: `REVIEWS.md` (qa-guvenlik-yetki, qa-test-kalitesi; yüksek/orta güvenlik bulgusu yok).

## Kalan riskler

- Loopback literal kabulü koordinatör kararı (1219'dan beri); yerel porta ham bayt gönderme riski kabul edildi.
- Kayıt anı ve çalışma zamanı kuralı artık tutarlı; istemci aynası da aynı.
- IPv6 kayıt formatında yok; yalnız çalışma zamanında `::1` kabul.
