# V1-RMD-1203 - Hızlı satış taslağı onu açan kullanıcıya aittir; başka kullanıcı görmez ve engellenmez

- Task ID: V1-RMD-1203
- Status: InProgress
- Assignee: claude-code-session_a5c6723b-554e-46fe-8e41-06d38dd3db51
- Work type: implementation
- Surface state: Existing

## Goal

Kasiyer denemesi 19 (bulgu 3): hızlı satış taslağı kullanıcıya değil terminale bağlıdır (`customer_display.terminals.active_order_id`). Kasiyer çıkış yapıp başka kullanıcı girince önceki kasiyerin gönderilmemiş sepeti görünür ve masadan "Sipariş al" "Bu kasada başka bir siparişin taslağı açık" (409) ile reddedilir. V1-RMD-1194 masa sepeti işaretini çıkışta silmişti; sunucudaki taslak sürdü.

1. Kasiyer okuması (`orders/active`): terminaldeki açık hızlı satış taslağı başka bir kullanıcıya aitse (`serving_user_id` farklı) boş ekran döner; okuma hiçbir şeyi silmez.
2. Yeni sipariş başlatılırken (`StartOrderAsync`), terminaldeki başka kullanıcıya ait hızlı satış taslağı (masasız, `Draft`) iptal edilir ("gönderilmemiş taslak" mutfağa gitmemiştir; hesabı olan taslak korunur) ve yeni sipariş açılır. Kullanıcının kendi taslağı, masa taslakları ve gönderilmiş siparişler değişmez.

## Owned surface

- `evidence/V1-RMD-1203/**`
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/Host/DualScreen/DualScreenStore.Orders.cs
  - src/Host/DualScreen/DualScreenApplication.Endpoints.cs
  - tests/Host/MigrationComposition/DualScreen/DualScreenStoreTests.cs
- Bu görev, başka bir task'ın owned surface alanını değiştiremez.

## In scope

1. Kırmızı test (A kullanıcısının dolu taslağı: B için okuma boş, B'nin siparişi/masa siparişi açılır, A'nın taslağı iptal; A kendi taslağını görür; gönderilmiş sipariş ve masa taslağı korunur), düzeltme, mutasyon (`cp` + `cmp`)
2. İki bağımsız qa incelemesi
3. İlgili Host testleri ve build exit code 0

## Out of scope

- İstemci (Cashier.tsx); masa taslağının sahipliği; oturum süresi dolunca taslak ömrü

## Dependencies

- V1-RMD-1194

## Acceptance evidence

1. Kırmızı, yeşil ve mutant çıktıları; sonuç gerekçesi
2. İki ardışık bağımsız qa-* incelemesi

## Handoff

- None
