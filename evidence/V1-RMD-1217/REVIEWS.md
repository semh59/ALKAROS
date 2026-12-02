# V1-RMD-1217 incelemeler (salt okunur, iki bağımsız qa)

## qa-guvenlik-yetki (son tur)
- Yeni Yüksek bulgu yok.
- Düşük bulgu (baş sıfırlı oktet, `010.0.0.1`) kapatıldı: C# `IsValidPrinterHost` ve TS `models.ts` (oktet regex `^(0|[1-9]\d{0,2})$`); testler ve M5 mutantı eklendi.
- Bilinen kabul edilen risk: ana bilgisayar adı DNS çözümlemesi (RESULT.md, PO kararı).
- Düşük: mutfak 45 / çekmece 253 karakter sınırı farkı (kalır, güvenlik etkisi yok).

## qa-test-kalitesi (son tur)
- Orta bulgular kapatıldı: TS 172.15/192.167/9.x/11.x ret testleri eklendi; mutfak ve TS 45/46 karakter sınırı testleri eklendi; C# 253 karakter kabul testi eklendi.
- Düşük bulgular kapatıldı: TS baş/son tire, boş etiket, `LOCALHOST`, baş sıfır testleri eklendi.
- Mutant kapsamı: C# M1-M5 ve R2 seti, TS TS-M1 ve TS-M3 kırmızı. TS `0x` ve tire mutantları koşulmadı; ilgili girdi testleri eklendi, sınanmış durum C# tarafında.
- Açık: ilk tur test incelemesinin istediği ek TS mutantları (tire, 0x) çalıştırılmadı; kabul edildi (kayıt).

## İlk tur (düzeltme öncesi)
- Güvenlik: yüksek (DNS) bulgu, yukarıdaki karar; 0x ve Düşük bulgular kapatıldı.
- Test: Y1 (`printer.local` ret testi çelişkisi) kapatıldı; O1-O4 ve D1-D3 yukarıdaki düzeltmelerle kapatıldı.
