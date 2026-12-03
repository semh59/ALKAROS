# V1-RMD-1235 bağımsız read-only incelemeler

İki inceleme de düzeltme ve test kanıtları tamamlandıktan sonra, değişiklik çalışma ağacındayken yapıldı. Kod ve test değişmedi; yalnız kanıt dosyaları eklendi. Doğrulama: `sha256.txt` iki inceleme sırasında `sha256sum -c` ile eşleşti.

## 1. qa-guvenlik-yetki: VERDICT: Onay

- Oturum iptali token güncellemesiyle aynı transaction içinde; token bulunamazsa (`affected == 0`) oturumlara dokunulmadan fırlatılıyor, transaction geri alınıyor.
- Kapsam: oturum UPDATE'i `table_id` alt sorgusu ve `revoked_at IS NULL` ile yalnız o masanın açık oturumlarını etkiliyor; başka masa sızıntısı yok (M2 ve test (iii) kanıtı).
- Kilit sırası tutarlı (önce token, sonra oturumlar); yeni açık görülmedi.
- Kalan risk (kapsam dışı, plan kayıtlı): `CustomerSessionService.IssueAsync` doğrulama ile oturum ekleme arasındaki pencere; rotate/revoke bu pencereye denk gelirse yeni oturum açık kalabilir. Ayrı görev gerekiyor.
- Kalan risk (yeni değil): düzeltme öncesi açılmış oturumlar geriye dönük kapatılmıyor; kendi sürelerinde düşerler.
- Sağlam: `sha256` ve kanıt dosyaları tutarlı.

## 2. qa-test-kalitesi: VERDICT: Onay

- Testler gerçek PostgreSQL üzerinde gerçek repository ve servisleri kullanıyor; mock yok.
- Kırmızı (3 başarısız, `red-revocation-tests.txt`), M1 (aynı 3 test kırmızı), M2 (yalnız izolasyon testi kırmızı) kanıtları tutarlı.
- Düşük bulgu 1 (kabul edildi, kapsam dışı): `revoked_reason` ve `revoked_at` oturum satırından doğrulanmıyor. Kabul koşulları durum kodunu (`REVOKED`, `IsValid`) istiyor; alan doğrulaması ileride eklenebilir.
- Düşük bulgu 2 (kabul edildi, kapsam dışı): atomiklik için rollback testi yok (ör. oturum UPDATE'inden sonra INSERT hatası). Plan bu testi istemiyor; M1/M2 ve kod okuması transaction'ın varlığını dolaylı gösteriyor, doğrudan kanıt yok.
- Düşük bulgu 3 (kabul edildi, kapsam dışı): aynı masada birden çok oturum ve önceden iptal edilmiş oturumun nedeninin ezilmemesi test edilmiyor.
- Kanıt tutarlılığı: `green-chain.txt` (CustomerSession 31, TokenLifecycle 25, RelaySecurity 7, RelaySettings 19, Host QrOrdering 35) exit 0.
- Kalan risk: `QrPendingOrderStoreTests` 085 kullanıyor ama Revoke/Rotate çağırmıyor; koşusu bu görevde yapılmadı (kapsam dışı).
