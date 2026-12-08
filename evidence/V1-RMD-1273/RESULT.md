# V1-RMD-1273 sonucu

Başlangıç commit'i (InProgress): `ef52e20d0`. Plan commit'i: `fc835a6eb` (V1-RMD-1273 ve V1-RMD-1274 Planned).

## Değişen yollar

- `src/Host/Experience/Orders/KitchenlessAdd/KitchenlessAddStore.cs` (Sınırlı ek, sahip V1-RMD-979): ürün okunduktan sonra
  `TableDraftService.ResolveApplicableModifierGroupsAsync` ve `TableDraftService.ValidateModifierGroupSelections`
  boş seçimle çağrılır. 7 satır ekleme.
- `tests/Host/Experience/Billing/KitchenlessAddHttpTests.cs` (Sınırlı ek, sahip V1-RMD-979): iki test
  (zorunlu grup reddi, isteğe bağlı grup geçişi) ve `RequireOptionGroupAsync` yardımcı metodu.

## Kırmızı, yeşil, mutasyon

- Kırmızı (düzeltme öncesi): `red/test.log`. 27 test, 1 başarısız
  (`AProductWithARequiredOptionGroupIsRefusedWithoutOptionsAndNothingIsAdded`), 26 başarılı. Exit 1.
- Yeşil (düzeltme sonrası, filtreli `KitchenlessAddHttpTests`): `green/test.log`. 27/27. Exit 0.
- Yeşil (tam proje `ALKAROS.Host.Experience.Billing.Tests`): `green/test-full-project.log`. 423/423. Exit 0.
  Not: bu koşu, reviewer sonrası eklenmeyen son test dosyası haliyle yapıldı; ek assertion eklenmedi.
- M1 (denetim çağrısı kaldırıldı): `mutation/m1-test.log`, 1 başarısız / 26 başarılı, exit 1. Geri alma `m1-restore.txt`: `cmp` OK.
- M2 (grup çözümlemesi boş listeye çevrildi): `mutation/m2-test.log`, 1 başarısız / 26 başarılı, exit 1. Geri alma `m2-restore.txt`: `cmp` OK.

## Derleme

- `red/build.log`, `green/build.log`, `green/build-restored.log`: exit 0, 0 hata.
- `clean.log`: `dotnet clean` exit 0.

## Açık kalanlar (bu görevde değişmedi)

- Kasa istemcisi isteğe bağlı gruplu ürünü mutfaksız eklemeyi de reddediyor, sunucu kabul ediyor (ürün kararı).
- Aktif seçeneği olmayan zorunlu grup kaydedilebiliyor; bu ürün mutfaksız da normal ekleme de reddediliyor, kasiyer nedenini
  görmüyor (ayrı görev gerekir).
- Hata metni genel "İstek doğrulanamadı."; seçenek adı gösterilmiyor (ayrı UX görevi).
- Kapsam dışı (karar: madde 2-6): NFC, QR, Yemeksepeti intake, Trendyol Go, kasa/garson masa taslağı değişmedi.
