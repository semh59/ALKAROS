# V1-RMD-1242 - Fiziksel sayım: fark 0 iken eşzamanlı hareket sessiz kalıyor

- Task ID: V1-RMD-1242
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

`PhysicalCountService.RecordPhysicalCountAsync` farkı işlem dışında okunan bakiyeden hesaplar. V1-RMD-741 (commit
sonrası) delta sıfır değilken işlem içinde uygulanan bakiyeyi sayılan miktarla karşılaştırıyor; ama bu kontrol
`if (delta != 0m)` bloğunun içinde. Sayılan miktar okunan bakiyeye eşitse (delta 0) ve okuma ile işlem arasında bir satış
stok düşürürse, sayım kaydı yazılır, bakiye ise sayılandan farklı kalır ve hata oluşmaz. Düzeltme: doğrulama delta 0
için de çalışır; hareket kaydı yalnız delta sıfır değilse yazılır.

## Owned surface

- `plan/v1/remediation/V1-RMD-1242-physical-count-zero-delta-guard.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1242/**`
- Sınırlı ek — yollar ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - src/Modules/Inventory/PhysicalCounts/PhysicalCountService.cs (V1-RMD-741 ve V11-INV-008 sahipliğinde; yalnız `RecordPhysicalCountAsync` işlem bloğu)
  - tests/Modules/Inventory/PhysicalCounts/PhysicalCountDatabaseTests.cs (V1-RMD-741 sahipliğinde; yalnız yeni delta-0 yarış testi)

Tüketici taraması: `IStockBalanceRepository` ve `PhysicalCountService` imzası değişmez; yeni constructor, public API, migration,
csproj veya lock dosyası yoktur. `ALKAROS.Inventory.PhysicalCounts.Tests.csproj` dosya listesi değişmez.

## In scope

1. Kırmızı test (düzeltme öncesi başarısız): bakiye 10, sayım 10, okuma sonrası eşzamanlı -3 hareketi. Beklenen:
   `PhysicalCountBalanceGuardFailedException`, bakiye 7, sayım kaydı ve hareket yok.
2. Düzeltme: `TryApplyGuardedOnHandDeltaAsync` delta sıfır dahil her sayımda çağrılır; doğrulama her zaman yapılır;
   hareket yalnız delta sıfır değilken eklenir.
3. Yeşil: `ALKAROS.Inventory.PhysicalCounts.Tests` gerçek PostgreSQL (port 55432) üzerinde tam koşu, exit 0.
4. Mutasyon (cp yedeği, geri alma, cmp; en az 2):
   - M1: doğrulamayı yalnız delta sıfır değilken çalıştır (eski davranış) → delta-0 testi kırmızı.
   - M2: `applied.OnHandQuantity != request.CountedQuantity` kontrolünü kaldır → mevcut `AMovementBetweenReadingAndApplyingRollsTheCountBack` kırmızı.
5. Kanıt: `evidence/V1-RMD-1242/` altında kırmızı, yeşil, mutasyon, diff, allowlist, plan-audit ve consistency-audit çıktıları.

## Out of scope

- Sayım sırasında hareketi engelleyen ürün kuralı (PO kararı, V1-RMD-741 out of scope ile aynı).
- Stok raporları, `actual-vs-theoretical` dönemleri ve iş günü penceresi (V1-RMD-1243).
- Yeni bakiye satırı davranışı dışında `StockBalance` veya repository değişikliği.

## Dependencies

- None

## Acceptance evidence

1. Kırmızı: delta-0 yarış testi düzeltme öncesi başarısız (`evidence/V1-RMD-1242/red.log`).
2. Yeşil: tam `ALKAROS.Inventory.PhysicalCounts.Tests` koşusu exit 0 (`evidence/V1-RMD-1242/green.log`).
3. M1 ve M2 kırmızı; cp yedeği ve cmp ile geri alındı (`evidence/V1-RMD-1242/mutations.log`).
4. Allowlist diff, `plan_audit_tool.py validate` ve `consistency_audit.py` temiz; `evidence/V1-RMD-1242/REVIEWS.md` içinde iki bağımsız salt okunur qa incelemesi (`qa-backend`, `qa-test-kalitesi`).

## Handoff

- None
