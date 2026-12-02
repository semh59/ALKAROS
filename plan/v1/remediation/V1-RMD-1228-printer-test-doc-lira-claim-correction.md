# V1-RMD-1228 - Yazıcı test ortamı belgesinde eskimiş ₺ iddiasının düzeltilmesi

- Task ID: V1-RMD-1228
- Status: InProgress
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: documentation
- Surface state: Existing

## Goal

`docs/operations/yazici-test-ortami.md` satır 66, test fişinde ₺ işaretinin bulunmadığını ve "₺ davranışı bilinen bir üründür (bkz. §3)" dediğini yazıyor. Mevcut davranış (V1-RMD-1224 ve 1226): ₺ kod sayfası 857'de olmadığı için `TL` olarak basılır; `?` basılmaz. Bu cümle okuyucuyu yanlış bir bilinen hataya yönlendirir. Düzeltme: satır 66 mevcut davranışı belirtir ve §3 atfı yalnız gerçekten orada anlatılan bir konuya gider. Yalnız belge değişir.

## Owned surface

- `evidence/V1-RMD-1228/**`
- Sınırlı ek — yol ilgili görevlerin sahipliğinde kalır (geri-tik olmadan):
  - docs/operations/yazici-test-ortami.md (yalnız satır 66; V1-RMD-1213, V1-RMD-1222 ve V1-RMD-1226 sahipliğinde)
  - plan/v1/remediation/V1-RMD-1228-printer-test-doc-lira-claim-correction.md (yalnız Status ve Assignee satırları)

## In scope

1. Kırmızı kanıt: `docs/operations/yazici-test-ortami.md` içinde `bilinen bir üründür` ifadesi ve §3'ün ₺ anlatımı taranır; `evidence/V1-RMD-1228/doc-scan-before.txt` olarak kaydedilir.
2. Satır 66 yeniden yazılır: test fişinde ₺ işaretinin yerine `TL` basıldığını, `?` basılmadığını belirtir ve yalnız gerçekten var olan bir belge bölümüne atıf yapar.
3. §3 içindeki eski ₺ anlatımı varsa tarama sonucuna göre aynı dosyada değişmeden bırakılır ya da bu görevin kapsamı dışına taşınır; §3 değiştirilmez (yalnız satır 66 owned surface'tir), sonuç RESULT.md'de kalan risk olarak yazılır.
4. Tarama: `doc-scan-after.txt` içinde `?` ile ₺ eşleşen başka satır kalmadığı ve "bilinen bir üründür" ifadesinin kalmadığı kanıtlanır.
5. Yeşil: `plan_audit_tool.py validate` ve `consistency_audit.py` temiz; diff yalnız owned yolları içerir.

## Out of scope

- Kod, test ve fiş biçimi (V1-RMD-1224, 1225, 1226, 1227).
- Belgenin diğer bölümleri, adres kuralı ve §3 metni.
- Yazıcı donanımı üzerinde gerçek fiş kanıtı; bu belge değişikliği fiş çıktısını değiştirmez.

## Dependencies

- V1-RMD-1226

## Acceptance evidence

1. Kırmızı tarama: `evidence/V1-RMD-1228/doc-scan-before.txt` eski satırı gösterir.
2. Yeşil tarama: `evidence/V1-RMD-1228/doc-scan-after.txt` eski iddiayı göstermez ve yeni satırı gösterir.
3. Allowlist diff (`evidence/V1-RMD-1228/diff.txt`), `plan_audit_tool.py validate` ve `consistency_audit.py` temiz.
4. İki bağımsız qa incelemesi (`qa-dokuman-bagimlilik`, `qa-operasyon-gozlemlenebilirlik`) `evidence/V1-RMD-1228/REVIEWS.md`.

## Handoff

- None
