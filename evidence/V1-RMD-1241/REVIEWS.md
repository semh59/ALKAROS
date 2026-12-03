# V1-RMD-1241 incelemeleri

Bağımsız salt okunur iki inceleme (qa-frontend, qa-backend). Build ve test bu incelemelerde çalıştırılmadı.

## qa-backend: bulgu yok

- Backend oranı döndürüyor (`PostgresMenuInventoryReportingService.cs:584`, payda 0 ise null); Host kaydı dönüştürmeden döndürüyor (`InventoryReportingEndpoints.cs:81-83`).
- Ölçek modül testinde kilitli (`MenuInventoryReportingDatabaseTests.cs:627`, `5m / 65m`).
- Ölçeği yüzde varsayan başka tüketici yok; dokümanlarda sapma yok.
- Düzeltme doğru katmanda (istemci); backend değişmez.
- Kapsam dışı gözlem (doğrulanmadı, residual): `stockApi.ts:61` rapor aralığını UTC gün sınırlarıyla gönderiyor; iş günü İstanbul 06:00 sınırını kullanıyor.

## qa-frontend: düzeltme doğru, kritik ve yüksek bulgu yok

- Orta 1 (kapatıldı): lint, typecheck ve build gate kanıt dosyalarında çıkış kodu yoktu. Üç komut yeniden çalıştırıldı, her dosyanın sonuna `EXIT CODE: 0` yazıldı (`green-lint.txt`, `green-typecheck.txt`, `client-build-gate.txt`).
- Düşük 2 (artık kalan): negatif oran `%-25` biçiminde, çok küçük negatif oran `%-0` görünebilir. Biçimleme kuralı bu görevin kapsamı dışında; ayrı görevde ele alınır.
- Düşük 3 (artık kalan): `null` ("—") ve negatif oran için test yok. Kabul koşulları bunu istemiyor; ayrı görevde parametreli test eklenebilir.
- Doğrulanan: sözleşme oranı, Host dönüşümsüzlüğü, tek istemci gösterim noktası, null durumu, biçimleyici (tr-TR, en fazla 2 ondalık), test fixture ve "%25" beklentisi, kanıt bütünlüğü (sha256).
