# V1-RMD-1223 - Yanıt vermeyen yazıcı testinin özel adresle sınanması (CashDrawerHttpTests 35/35)

- Task ID: V1-RMD-1223
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: validation
- Surface state: Existing

## Goal

`CashDrawerHttpTests.APrinterThatNeverAnswersHoldsTheCashPaymentForAboutASecondAtMost` yanıt vermeyen yazıcıyı `192.0.2.1:9100` (halka açık TEST-NET adresi) ile sınıyor. Bu adres V1-RMD-1217 ve V1-RMD-1221 kuralınca reddedilir; test kırmızıdır ve sınadığı "ödeme en fazla ~1 sn bekler" güvencesi şu an sınanmıyor. Düzeltme: test, yanıt vermeyeceği garanti edilen ÖZEL bir adres (`10.255.255.1:9100`) kullanır. Zaman tavanı iddiası (1700 ms) ve kick-failed sayımı korunur. Kod değişmez; yalnız bu testin adres satırı değişir.

## Owned surface

- `evidence/V1-RMD-1223/**`
- Sınırlı ek — yol ilgili görevin sahipliğinde kalır (geri-tik olmadan):
  - tests/Host/Experience/CashSession/CashDrawerHttpTests.cs (yalnız `APrinterThatNeverAnswersHoldsTheCashPaymentForAboutASecondAtMost` içindeki adres; V1-RMD-1134 ve kasa çekmecesi test sahipliğinde)

## In scope

1. Test adresi `192.0.2.1:9100` → `10.255.255.1:9100`. Gerekçe yorumu yalnız "neden" anlatır (özel ve yanıtsız; kuralın kabul ettiği tek yanıtsız adres).
2. Kırmızı kanıt: değişiklik öncesi (192.0.2.1) test başarısız (`evidence/V1-RMD-1223/red-*.txt`) — mevcut durum.
3. Yeşil: `CashDrawerHttpTests` 35/35 exit code 0 (`evidence/V1-RMD-1223/green-*.txt`). Tek test için ayrı koşu da kanıt olarak kaydedilir.
4. Mutasyon (cp yedeği + cmp geri alma, en az 2): M1 kasa zaman sınırı 1 sn yerine 3 sn → test kırmızı (zaman tavanı iddiası); M2 test adresi halka açık `8.8.8.8:9100` → test kırmızı (kural yeniden denetlenir). Kanıt: `evidence/V1-RMD-1223/mut-*.txt`.
5. Derleme: CashSession test projesi build exit code 0.

## Out of scope

- Kasa çekmecesi kodu, zaman sınırı değeri ve kural (V1-RMD-1217/1219/1221).
- Diğer CashDrawerHttpTests testleri.
- Ağ bağlantısına bağlı varsayım: 10.255.255.1 kullanıcı ağında yanıt verirse test kırmızı olabilir; bu, RESULT.md'de risk olarak yazılır.

## Dependencies

- V1-RMD-1221

## Acceptance evidence

1. `CashDrawerHttpTests` tamamı 35/35 (exit code 0).
2. Mutasyon M1 ve M2 kırmızı, `cmp` ile geri alındı.
3. Allowlist diff, plan-audit ve consistency-audit temiz; iki bağımsız qa incelemesi `evidence/V1-RMD-1223/REVIEWS.md`.

## Handoff

- None
