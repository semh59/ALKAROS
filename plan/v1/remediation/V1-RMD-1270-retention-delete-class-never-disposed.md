# V1-RMD-1270 - Silme sınıfı (kullanıcı kimlik bilgisi, cihaz verisi) hiç silinmez (F0178)

- Task ID: V1-RMD-1270
- Status: Planned
- Assignee: claude-code-session_019vXeYVRQwbW6WC9QK1d6GH
- Work type: implementation
- Surface state: Existing

## Goal

V1-RMD-739 denetimi F0178 (yeniden doğrulandı, 2026-12-08): `DisposalMatrix.RetentionPeriods`
içinde `UserCredentials` ve `DeviceData` için süre `null` tanımlı; `RetentionExecutionService`
süresi `null` olan kayıtları `SkippedNotExpired` olarak atlıyor. Bu iki sınıfın işlem türü
`Delete` olduğu halde hiçbir kayıt kuyruğa girmez ve hiçbir çağrı bu sınıflar için ayrı bir
silme tetikleyicisi kullanmaz. "Delete sınıfı silinir" kabulü karşılanmıyor.

Bu görev yalnız planlanır; uygulama bu plan commit'i sonrası ayrı bir InProgress commit ile
başlayacaktır. Uygulamadan önce bir ürün kararı gerekir: iki sınıfın gerçek tetikleyicisi
(kullanıcı için işten ayrılış + 1 yıl; cihaz için cihaz çıkışı) hangi olayla ölçülecek ve
bu olay sistemde nasıl kaydedilecek.

## Owned surface

- `plan/v1/remediation/V1-RMD-1270-retention-delete-class-never-disposed.md` (yalnız Status ve Assignee satırları)
- `evidence/V1-RMD-1270/**`
- Sınırlı ek — aşağıdaki yollar başka görevlerin (Done) sahipliğindedir; bu görev yalnız listelenen değişikliği yapar (geri-tik olmadan):

  - src/Modules/Security/DataProtectionRetention/DisposalMatrix.cs (yalnız RetentionPeriods ve tetikleyici tanımı)
  - src/Modules/Security/DataProtectionRetention/RetentionExecutionService.cs (yalnız Delete sınıfı tetikleyici yolu)
  - tests/Modules/Security/DataProtectionRetention/RetentionExecutionServiceTests.cs (yalnız Delete sınıfı kabul testleri)
  - tests/Modules/Security/DataProtectionRetention/RetentionCoverageVerifierTests.cs (yalnız kapsam doğrulaması gerekiyorsa)

## In scope

1. Ürün kararı kaydı (Planned sonrası ilk adım): UserCredentials ve DeviceData için tetikleyici
   olayı ve süresi.
2. Seçilen tetikleyiciyle Delete sınıfı kayıtların kuyruğa girmesi ve mevcut sweep yoluyla
   silinmesi; tetikleyici olayı yoksa kayıt yine atlanır (yanlış silme yok).
3. Her kabul koşulu için PostgreSQL üzerinde otomatik test: süre dolmadan silme yok, süre
   dolunca silme var, legal hold varken silme yok.

## Out of scope

- CustomerPii, FiscalData, InvoiceData için süre değişikliği (ayrı sahiplik).
- Yeni veritabanı şeması (tetikleyici mevcut tablolarla ifade edilebiliyorsa).

## Dependencies

- V15-SEC-003
- V1-RMD-134

## Acceptance evidence

- Ürün kararı kayıtlı ve tarihli (ayrı decision görevi veya plan notu).
- F0178 kabul testi: Delete sınıfı kayıt tetikleyici olayından sonra gerçekten silinir (PostgreSQL).
- Süre dolmamış ve legal hold kayıtları silinmez.
- Kırmızı-yeşil kanıtları `evidence/V1-RMD-1270/` altında, gerçek exit code ile.

## Handoff

- None
