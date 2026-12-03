# V1-RMD-1254 incelemeleri

Salt okunur `qa-backend` incelemeleri. Kayıt tarihi 2026-12-03.

## Tur 1 (qa-backend): VERDICT FAIL

Bulgular ve işlem:

1. Orta, test boşluğu: kopya taslağında etkinleştirme ve kilit reddi test edilmiyordu. Düzeltildi:
   `CreateNextVersionKeepsAnIngredientWhoseStockItemNoLongerExists` artık `ActivateVersionAsync` ve
   `LockVersionForOperationalUseAsync` için `StockItemMissingForIngredientException` bekliyor.
2. Düşük: `api_convention_allowlist.json` girdisinin `task` alanı `V1-RMD-1253` idi. Düzeltildi: `V1-RMD-1254`.
3. Düşük: `StockTrackingUnit.Id` üretimde okunmuyordu (sözlük anahtarı zaten kimlik). Kaldırıldı; test çifti güncellendi.
4. Düşük: `IRecipeLifecycleService.cs` yorumundaki "IStockCostResolver ile aynı desen" ifadesi kaldırıldı.
5. Düşük, bilerek bırakıldı: `HasConversionRule` içindeki birim kırpması korundu. Girdi ham kullanıcı değeridir;
   kırpma kural karşılaştırmasının tek noktasında gereklidir (plan B3).
6. Düşük, sapma olarak kayıtlı: `PostgresRecipeVersionRepository.GetByIdAsync` gövdesi de toplu okuma için değişti.
   Davranış eşdeğerdir; `GetAllVersionsAsync` ile ortak yardımcı kullanılıyor. Plan "başka üye değişmez" kuralı
   bu nedenle gerçek bir sapmadır ve burada açıkça belirtilir.
7. Ürün kararı (açık, bu görevde değiştirilmedi): `GET /unit-gaps` arşivlenmiş ve etkin sürümleri de listeler. Stok
   kalemi silinmiş bir satır değişmez sürümde kaldığı için listede kalır. "Taslakta çıkarılır" ipucu yalnız taslak
   sürüm için geçerlidir. Bu davranış CTO kararı gerektirir ve V1-RMD-1254 kapsamında değiştirilmedi.

Kanıt: düzeltmeler sonrası `fix1-green-recipes-versioning.log` (38/38), `fix1-green-apiconventions.log` (17/17),
`fix1-green-host-recipes.log` (24/24), `fix1-build-host.log` (exit 0).

## Tur 2 (qa-backend): VERDICT PASS

Engelleyen bulgu yok. Kural yolları (ekleme, kopya, etkinleştirme, kilit), B4, SQL (`ANY`, boş liste, NOT NULL
sütunlar) ve hata eşlemeleri temiz. Düşük notlar:

1. `strings.ts` (unitGapsHint): "Stok kalemi bulunamayan satırlar taslakta çıkarılır." cümlesi sistemin sildiği izlenimi
   verebilir. Bilerek bırakıldı: metin yalnız taslak satırlarının yönetici tarafından çıkarılabileceğini söyler; metin
   değişirse UI testi ve tüm istemci kapıları yeniden koşulmalıdır. Residual olarak kayıtlı.
2. `StockItemMissingForIngredientException.StockItemId`: üretimde okunmuyor, yalnız test okuyor. Bilerek bırakıldı:
   tanılama kimliği; mesajda da var. Residual olarak kayıtlı.
3. RESULT.md düzeltmelerden önce yazılmıştı. Güncellendi (M4 yeniden koşuldu, fix1 logları eklendi).

Kanıt: `fix1-*` logları; tüm mutasyonlar son kodda yeniden koşuldu (M1 2, M2 1, M3 4, M4 2 başarısız).
