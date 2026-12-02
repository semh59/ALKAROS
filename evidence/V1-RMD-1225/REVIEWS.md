# V1-RMD-1225 bağımsız incelemeler

Her iki ajan salt okunur çalıştı; build/test koşmadı, kod ve kanıt dosyalarını okudu.

## Tur 1 (düzeltme öncesi kapsam)
- qa-test-kalitesi: FAIL. Bulgular: FIS NO satırındaki istasyon kaynaklı fiş numarası süzülmüyordu; Injected 0x7F ve C1 içermiyordu; sekme testi yoktu; istasyon senaryosu sabit fiş numarası kullanıyordu.
- qa-guvenlik-yetki: FAIL. Aynı bulgu (FIS NO, EscPosTicketFormatter.cs:47/52); ayrıca kayıtlı job.Payload yolu (kapsam dışı, RESULT.md'de kalan risk).
- Düzeltme: ticket number iki FIS NO satırında UserText ile sarıldı; Injected 0x7F ve U+0086 içerir; istasyon ve masa senaryolarında fiş numarasına enjeksiyon konur; TabsInUserTextAreKept eklendi.

## Tur 2
- qa-guvenlik-yetki: PASS. Formatter'daki tüm kullanıcı metinleri UserText'ten geçiyor. Kapsam dışı yeni bulgu (yalnız rapor): ReprintTicketBannerFormatter.cs:31 yeniden basım nedenini süzmeden ESC/POS'a yazıyor; kitchen-chef rolü ile erişilebilir. Ayrı görev gerekir.
- qa-test-kalitesi: FAIL (test boşlukları). Masa senaryosunda fiş numarası enjekte değildi; satır sonu testi yalnız CRLF deniyordu.
- Düzeltme: Table senaryosu fiş numarasına enjeksiyon yapar; satır sonu testi "ilk\r\nikinci\nüç\u2028son" kullanır.

## Tur 3
- qa-test-kalitesi: PASS. Her iki açık kapalı; altı alan, sekme ve Türkçe/₺ kapsanmış. Düşük not: kanıt özeti (RESULT.md, sha256-final.txt) güncellenmeli; güncellendi.
