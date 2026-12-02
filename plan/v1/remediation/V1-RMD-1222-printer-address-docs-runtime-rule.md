# V1-RMD-1222 - Yazıcı adresi kuralının işletme dokümanına yansıtılması

- Task ID: V1-RMD-1222
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: documentation
- Surface state: Existing

## Goal

`docs/operations/yazici-test-ortami.md` yazıcı adresi kuralını eski haliyle anlatıyor ("Ana bilgisayar adı da kabul edilir"; adres biçimi notu). Yeni kural V1-RMD-1219 ve V1-RMD-1221 ile geçerli: ana bilgisayar adı bağlantı anında özel ağ adresine (RFC 1918) çözülmelidir; loopback veya halka açık çözüm reddedilir; `127.0.0.1` ve `localhost` yalnız bu bilgisayardaki simülatör için kabul edilir. Doküman bu kuralla hizalanır. Kod değişmez.

## Owned surface

- `evidence/V1-RMD-1222/**`
- `docs/operations/yazici-test-ortami.md`

## In scope

1. §2.4 adım 2 (satır 73 civarı): ana bilgisayar adının özel ağa çözülmesi gerektiği, `localhost` ve `127.0.0.1` kabulü ve loopback/halka açık çözümün reddedildiği yazılır.
2. "Adres biçimi" notu (satır 93 civarı): kabul edilen biçimler ve IPv6 reddi yeni kuralla yazılır.
3. Gerekenler listesi (satır 73 ilk paragraf): adres kuralına atıf güncellenir (yalnız gerekiyorsa).
4. Dokümanda geçen tüm adres kuralı ifadeleri aranır (`grep`) ve tutarsız olanlar bu görev içinde düzeltilir; kod, test ve `docs/qa/device-browser-test-plan.md` değişmez (o belgede adres kuralı metni yoktur, doğrulandı).

## Out of scope

- Kod, test, istemci ve plan dosyaları dışındaki tüm belgeler.
- Kural değişikliği (kural V1-RMD-1221 ile kodda belirlenir).

## Dependencies

- V1-RMD-1221

## Acceptance evidence

1. `grep` ile adres kuralı ifadelerinin listesi ve düzeltme öncesi/sonrası farkı `evidence/V1-RMD-1222/`.
2. Dokümandaki her adres kuralı cümlesinin kod ile eşleştiğine dair kanıt (V1-RMD-1221 test isimleri).
3. Allowlist diff, plan-audit ve consistency-audit temiz; bağımsız qa (`qa-dokuman-bagimlilik`) incelemesi `evidence/V1-RMD-1222/REVIEWS.md`.

## Handoff

- None
