# V1-RMD-1273 - Mutfaksız ekleme, zorunlu seçenek grubu olan ürünü seçeneksiz kabul etmez

- Task ID: V1-RMD-1273
- Status: InProgress
- Assignee: claude-code-session_019vXeYXaBqRzc452EPJbuxS
- Work type: remediation
- Surface state: Existing

## Goal

`POST /api/v1/terminals/{t}/orders/{o}/items/without-kitchen` (`OrderManagementEndpoints.cs:1000`) seçenek alanı
taşımaz. `KitchenlessAddStore.AddAsync` ürünün zorunlu (`min_selections > 0`) seçenek grubunu hiç denetlemeden satırı
seçeneksiz yazar; doğrudan API çağrısı zorunlu grubu atlayabilir. Bu görev yalnız bu yolu kapatır: zorunlu grubu olan
ürün mutfaksız eklenemez, diğer ürünler aynen çalışır. Seçenek kontratı genişletilmez; kural kopyalanmaz, masa taslağı
yolundaki `TableDraftService.ValidateModifierGroupSelections` boş seçimle yeniden kullanılır.

## Owned surface

- `plan/v1/remediation/V1-RMD-1273-without-kitchen-refuses-required-option-group.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1273/**`
- Sınırlı ek — aşağıdaki yollar başka görevlerin (Done) sahipliğindedir; bu görev yalnız listelenen değişikliği yapar (geri-tik olmadan):

  - src/Host/Experience/Orders/KitchenlessAdd/KitchenlessAddStore.cs (yalnız `AddAsync` içinde ürün okunduktan sonra zorunlu grup denetimi)
  - tests/Host/Experience/Billing/KitchenlessAddHttpTests.cs (yalnız zorunlu grup ve grupsuz ürün testleri)

## In scope

1. Kırmızı test (düzeltme öncesi): zorunlu seçenek grubu (`min_selections = 1`) bağlı bir ürün mutfaksız eklenince 400
   `VALIDATION_FAILED` döner, satır ve stok yazılmaz. Grupsuz ürünün 200 dönmesi de test edilir.
2. Düzeltme: `AddAsync`, ürün okunduktan sonra `TableDraftService.ResolveApplicableModifierGroupsAsync` ile ürünün
   gruplarını alır ve boş seçimle `TableDraftService.ValidateModifierGroupSelections` çağırır. İhlal aynı
   `ArgumentOutOfRangeException` ile ve aynı global eşlemeyle (400 `VALIDATION_FAILED`, "İstek doğrulanamadı.") döner;
   masa taslağı ve kasa yolu ile aynı sonuç.
3. Yeşil: `tests/Host/Experience/Billing` test projesi (`ALKAROS.Host.Experience.Billing.Tests.csproj`) exit 0, yalnız
   `KitchenlessAddHttpTests` filtresi ve tam proje.
4. Mutasyon (en az iki; `cp` ile yedek, geri alma, `cmp`): M1 denetim çağrısını kaldırır → zorunlu grup testi kırmızı
   kalmalı; M2 grup çözümlemesini boş listeyle değiştirir → zorunlu grup testi kırmızı kalmalı.
5. Kanıt: `evidence/V1-RMD-1273/` altında kırmızı, yeşil, mutasyon, `RESULT.md` ve iki salt-okunur inceleme
   (`qa-backend`, `qa-uctan-uca-akis`) `REVIEWS.md` içinde.

## Out of scope

- Seçenek kontratı (`OrderItemDraftDto`, `AddKitchenlessRequestV1`) ve `KitchenlessAddRequestV1` alanları değişmez.
- Mutfaksız eklemenin seçenek taşıması yoktur; zorunlu gruplu ürün bu yoldan eklenemez.
- NFC, QR, Yemeksepeti intake, Trendyol Go ve kasa/garson masa taslağı yolları değişmez.
- PosTerminal istemcisi değişmez (`Cashier.tsx` zaten zorunlu gruplu ürünü mutfaksız eklemeyi reddeder).
- Hata metni Türkçe genel mesaj olarak kalır; ayrı bir görev olarak seçenek adını göstermez.

## Dependencies

- V1-RMD-979
- V1-RMD-161

## Acceptance evidence

- Kırmızı test (düzeltmeden önce) gerçek exit code ile `evidence/V1-RMD-1273/red/`.
- Yeşil `ALKAROS.Host.Experience.Billing.Tests` çalıştırması exit 0 ile `evidence/V1-RMD-1273/green/`.
- İki mutasyon ve `cmp` çıktıları `evidence/V1-RMD-1273/mutation/`.
- `python tools/plan-audit/plan_audit_tool.py validate` çıktısı, "Validation errors" satırı dahil `evidence/V1-RMD-1273/`.
- `python tools/task-scope/task_scope_tool.py --task-id V1-RMD-1273 --diff-base <InProgress commit>` exit 0.
- Semih için senaryo: kasada zorunlu "boy" grubu olan ürünü "Mutfaksız ekle" ile eklemeye çalış; sunucu reddeder, kalem
  eklenmez.

## Handoff

- None
