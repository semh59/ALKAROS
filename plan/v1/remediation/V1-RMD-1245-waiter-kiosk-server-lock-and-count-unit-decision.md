# V1-RMD-1245 - Garson kilidinin sunucu tarafı ve sayı birimi dönüşümü ürün kararı

- Task ID: V1-RMD-1245
- Status: Blocked
- Assignee: Unassigned
- Work type: implementation
- Surface state: Planned

## Goal

Yeniden doğrulama denetiminde (2026-12-03) iki bulgu kod ile karşılaştırıldı: F0140 (garson kilidi yalnız istemcide) ve
F0191 (koli, paket, box, pack birimleri 1:1 dönüşür). Her ikisinin düzeltmesi ürün kararı gerektirdiği için kod yazılmaz.
Bu dosya, karar verilene kadar bulguların kanıtını ve seçenekleri saklar.

## Owned surface

- `plan/v1/remediation/V1-RMD-1245-waiter-kiosk-server-lock-and-count-unit-decision.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1245/**`

## In scope

1. F0140 kanıtı (kod doğrulandı):
   - `src/Host/DualScreen/DualScreenApplication.Endpoints.cs` `/api/v1/auth/unlock`: PIN doğrular; oturum yalnız PIN
     kilitlenmesinde (`LockedOut`) iptal edilir.
   - Boşta kilit `src/Clients/WaiterPwa/wwwroot/js/kiosk-lock.js` içinde `lockScreen()` ile yalnız istemcide uygulanır
     (`alkaros_waiter_locked` localStorage anahtarı).
   - Sonuç: kilitli bir cihazda oturum çerezi geçerli kalır; sunucu kilit durumu tutmaz, korumalı uçlar istemci kilidine
     bağlı değildir.
2. F0191 kanıtı (kod doğrulandı):
   - `src/BuildingBlocks/Measurements/StandardUnits.cs`: `koli`, `paket`, `box`, `pack`, `adet`, `porsiyon`, `piece`,
     `portion` aynı Count boyutunda ve hepsi çarpanı 1.0.
   - `src/BuildingBlocks/Measurements/UnitConverter.cs` `TryConvert`: önce operatörün kuralı, yoksa aynı boyutta 1:1.
   - Üretim stok etkisi `ProductionStockEffectService.cs:203` `_unitConverter.Convert` ile dönüştürür; kural yoksa 1:1
     değerle stok düşer. Teorik tüketim (`OrderStockConsumptionService.cs`) dönüştürülemeyen satırı sessizce atlar.

## Out of scope

- Kod değişikliği; bu görev karar kaydıdır.
- Yeni dönüşüm kuralı verisi girilmesi.

## Dependencies

- None

## Blocker

Semih'in iki karar vermesi gerekir; görev ancak karar verildikten sonra yeniden planlanarak açılır, karar gelene kadar kod yazılmaz.

F0140 seçenekleri:
- A: Sunucuda kilit durumu tutulur, oturum korunur; kilitliyken korumalı uçlar 423 döner. Yeni durum saklama
  (tablo veya migration), hangi uçların kilitleneceği ve kilit açma akışı gerekir.
- B: Kilitlenince oturum iptal edilir; her kilit sonrası şifreyle giriş yapılır. PIN ile hızlı açma kaybolur.
- C: Kilit yalnız ekran koruması olarak kabul edilir; fiziksel güvence belgelenir, kod değişmez.

F0191 seçenekleri:
- A: Kural yoksa farklı sayım birimleri arasında dönüşüm reddedilir. Hata kayıt anında mı (reçete/eşleme) yoksa
  tüketim anında mı verilsin; tüketim anında reddetmek satışı durdurabilir.
- B: 1:1 davranış kalır, yalnız kayıt anında uyarı gösterilir.
- C: Kayıt anında birim kodu farklıysa kural zorunlu kılınır; tüketim engellenmez.

## Acceptance evidence

1. Semih'in F0140 ve F0191 için seçtiği seçenek bu dosyanın plan commit'inde yazılır.
2. Karar sonrası bu görev yeni bir planla yeniden açılır; kanıt kuralları o planda tanımlanır.

## Handoff

- None
