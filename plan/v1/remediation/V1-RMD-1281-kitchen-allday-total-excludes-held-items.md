# V1-RMD-1281 - Mutfak "Tüm gün" toplamının bekletilen (Held) kalemleri saymaması

- Task ID: V1-RMD-1281
- Status: InProgress
- Assignee: claude-code-session_019vXeYXaBqRzc452EPJbuxS
- Work type: remediation
- Surface state: Existing

## Goal

Mutfak ekranındaki "Tüm gün" toplamı (`allDayGroups`, `KitchenOperationsWorkspace.tsx`) yalnız Cancelled ve Served
kalemleri eler; `isHeld` (bir sonraki kurs için bekletilen) kalemler de toplama girer. Bekletilen kalem hazırlanacak
gibi görünür ve yanlış hazırlık sayısı oluşur. Toplamdan yalnız `isHeld` kalemler çıkarılır; bu kalemler kart
görünümünde ("Kurs bekliyor" rozetiyle) aynen kalır.

## Owned surface

- `plan/v1/remediation/V1-RMD-1281-kitchen-allday-total-excludes-held-items.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1281/**`
- Sınırlı ek — aşağıdaki yollar başka görevlerin sahipliğindedir; bu görev yalnız listelenen değişikliği yapar (geri-tik olmadan):

  - src/Clients/PosTerminal/src/features/kitchen-operations/KitchenOperationsWorkspace.tsx (V1-RMD-1190 sahipliğinde; yalnız `allDayGroups` içinde `isHeld` eleme koşulu ve yorum düzeltmesi)
  - src/Clients/PosTerminal/src/features/kitchen-operations/KitchenOperationsWorkspace.test.tsx (V1-RMD-1190 sahipliğinde; yalnız bekletilen kalemin Tüm gün toplamında olmadığını kanıtlayan test)

## In scope

1. Kırmızı (kod değişmeden): bekletilen (`isHeld: true`, durum `Queued`) tek kalemli fiş ile "Tüm Gün" görünümünde `.kitchen-allday-row` oluşur (test başarısız olmalı).
2. Yeşil: `allDayGroups` `item.isHeld` kalemleri atlar; kart görünümünde `.kitchen-held-badge` kalır.
3. Açık kalan öğeler (`openItemCount`, yoğunluk eşiği, `openProducts`) bu görevin kapsamı dışındadır; değişmez.
4. Mutasyonlar (cp yedek, değişiklik, test, cp geri alma, cmp): (a) `isHeld` koşulunu kaldır, (b) yalnız bekletilen kalemleri topla (koşulu ters çevir).

## Out of scope

- Sunucu tarafı (`isHeld` alanı ve kurs mantığı).
- `openItemCount`, dense/sparse yoğunluk hesabı, kart düzeni ve CSS.
- Bekletilen kalemin mutfakta başlatılması (ayrı kural).

## Dependencies

- V1-RMD-1190
- V1-RMD-1053

## Acceptance evidence

- Kırmızı: `evidence/V1-RMD-1281/red-*.txt`; yeni test kodu değişmeden önce başarısız (exit code kayıtlı).
- Yeşil: `node node_modules/vitest/vitest.mjs run src/features/kitchen-operations` exit 0; tam PosTerminal vitest exit 0; `node node_modules/typescript/bin/tsc --noEmit` exit 0; `node tools/client-build-gate/clientBuildGate.js --base <görev başlangıç commit'i>` exit 0.
- Mutasyonlar: (a) ve (b) için hedefli testler kırmızı; cp geri alma ve cmp eşit.
- `evidence/V1-RMD-1281/RESULT.md` ve `REVIEWS.md`: `qa-frontend` ve `qa-test-kalitesi` bağımsız salt okunur incelemeleri, gerçek çıktıdan.
- `python tools/plan-audit/plan_audit_tool.py validate` çıktısı, "Validation errors" satırı dahil.
- Semih senaryosu: mutfakta bir kurs bekletilen kalemi olan fiş açılır; "Tüm Gün" toplamında kalem yok, kart üzerinde "Kurs bekliyor" rozeti görünür.

## Handoff

- None
