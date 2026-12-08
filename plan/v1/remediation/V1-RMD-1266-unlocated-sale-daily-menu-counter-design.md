# V1-RMD-1266 - Lokasyonsuz stok kalemli satış günlük menü sayacına girer; sayaç iptalde geri döner, yeniden teslimde bir kez sayılır, yeniden inşada kaybolmaz (V1-RMD-1264 B kısmı, karar bekliyor)

- Task ID: V1-RMD-1266
- Status: Blocked
- Assignee: Unassigned
- Work type: implementation
- Surface state: Planned

## Goal

Owner kuralı: menü sayaçları tüm kanalları sayar; lokasyonsuz stok kalemi stoktan düşülmez, ama satış sayaçtan düşmez. CTO kararı: seçenek 1, yani sayaç satışı reservasyon satırı olmadan sayaç olayı olarak kaydedilir. Üç koşul: iptalde sayaç geri döner, yeniden teslimde bir kez sayılır, sayaç yeniden inşası bu satışları kaybetmez.

Mevcut durum: sayaç `inventory.portion_reservations` satırlarından (metadata `daily_menu_item_id` ve `portion_count`) ve `PortionStatusChanged` olaylarından beslenir. Lokasyonsuz kalemde sipariş tüketimi döngüsü atlar (V1-RMD-1263), bu yüzden sayaç olayı üretilmez. Yeniden inşa (`PostgresDailyMenuCounterProjector.RebuildDailyMenuCountersAsync`) yalnız `inventory.portion_reservations` ve `production.production_outputs` tablolarından kurulur; reservasyonsuz satış yeniden inşada kaybolur. Bu yüzden yalnız reservasyonsuz sayaç olayı yetmez.

Önerilen en küçük doğru tasarım (şema değişikliği gerektirir, onay bekliyor): yeni tablo `menu.daily_menu_counter_sales` (`order_item_id` PK, `daily_menu_item_id` FK, `channel`, `portion_count`, `status` Consumed/Cancelled, `occurred_at`), tek migration ve `MigrationManifest` kaydı. Yazım sipariş tüketimiyle aynı transaction'da; sayaç olayı sipariş kalemi kaynak kimliğiyle gider, böylece uygulanan-olay tekilliği yeniden teslimi engeller. İptal (`OrderItemVoidEffects`) satırı `Cancelled` yapar ve sayacı geri alır. Yeniden inşa bu tablodan da kaynak alır. Reddedilen alternatif: sipariş kalemlerinden türetme; sipariş kalemi günlük menü öğesini saklamaz ve eşleme sonradan değişebilir.

Karar (CTO) gelmeden uygulanmaz.

## Owned surface

- `plan/v1/remediation/V1-RMD-1266-unlocated-sale-daily-menu-counter-design.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1266/**`

## Dependencies

- V1-RMD-1263

## Blocker

- Yüzey eksik: bu görevin planında yalnız plan ve evidence yolları vardı. CTO onayıyla uygulanacak tasarımın gerçek yüzeyi (migration, Menu servisi, Host çağrı noktaları, raporlama, test projeleri ve fixture satırları) aramayla belirlendi; Planned bir dosyada yüzey plan commit'iyle değiştirilemediğinden bu görev kapatılır ve uygulama V1-RMD-1268 ile yapılır (aynı tasarım, tam yüzey). Bu görev ancak yerine geçen V1-RMD-1268 `Done` olduğunda kapanır.

## Acceptance evidence

- Lokasyonsuz kalemli satış sayacı artırır; stok düşülmez (test, karar sonrası).
- Aynı sipariş kalemi yeniden teslim edilirse sayaç bir kez artar (test, karar sonrası).
- İptal sayacı geri alır (test, karar sonrası).
- Yeniden inşa sonrası sayaç değişmez (test, karar sonrası).

## Handoff

- V1-RMD-1268
