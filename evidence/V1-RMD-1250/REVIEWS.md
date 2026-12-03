# V1-RMD-1250 incelemeleri

Bağımsız, salt okunur qa incelemeleri: `qa-veritabani` (SQL ve veritabanı) ve `qa-backend` (C#, istemci ve testler).

## Tur 1 (düzeltmelerden önceki kod)

- qa-veritabani: VERDICT FAIL. Bulgular: M2 gerçek öldürme değildi (sayaç komutunda bağlanmayan `locId`, SQL hatası);
  hint metni ikinci durumu (varsayılan konum var, sayım yok) yanlış anlatıyordu; tek tüketim kaydı testi `COUNT(*)`
  mutantını kaçırabilirdi; yalnız tüketimi olan kalem dışlanıyordu (plan (a) maddesi usage'dan bağımsız diyordu).
- qa-backend: VERDICT FAIL. Aynı M2 ve metin bulguları; ayrıca `ReportingModels.cs` XML açıklaması eski davranışı
  anlatıyordu; sayaç ile satırlar ayrı snapshot'ta okunuyordu; tek konum testinde sayaç farkı 0 kontrolü yoktu.

Yapılan düzeltmeler:
- `unattributable` iki kola ayrıldı: (a) varsayılan konumu boş ve birden çok konumda sayılan kalem tüketimden bağımsız
  dışlanır; (b) tüketimi olan ve konumu belirlenemeyen kalem (varsayılan konumu boş ve hiç sayım yok, ya da varsayılan
  konumunda sayım yok) dışlanır.
- Sayaç ve satırlar tek `RepeatableRead` transaction içinde okunur.
- Etiket iki nedeni de kapsayacak ve "konum" kelimesiyle yazıldı; test beklentisi güncellendi.
- XML açıklamaları yeni kurala göre düzeltildi.
- Testler eklendi: tekrar eden tüketim kaydı, tüketimsiz çoklu sayım, hiç sayımı olmayan tanımsız varsayılan, tek konumda
  sayaç farkı 0.
- M2 mutantı sayaç komutuna `locId` bağlayarak yeniden kuruldu; artık gerçek assertion ile öldürüyor.

## Tur 2 (düzeltmelerden sonra, aynı iki inceleyici, SendMessage ile)

- qa-veritabani: VERDICT PASS. Kritik veya orta bulgu yok. Düşük notlar: sayaç açıklamasındaki (a) kolu usage'dan bağımsız
  olduğu için açıklama eksik (düzeltildi); reversal-only belirsiz kalem testi yok (kalan risk, aşağıda); plan metni
  birebir değil (kayıtlı sapma); `counted_locations` tüm sayım geçmişini tarıyor (ölçülmedi, kalan risk).
- qa-backend: VERDICT PASS. Altı değişikliğin tamamı doğrulandı; M1-M4 assertion hatasıyla öldü. Düşük bulgu: sayaç
  açıklaması (a) kolunu anlatmıyordu (düzeltildi, `ReportingModels.cs`).

## Kalan riskler (incelemelerle kabul edildi)

- Reversal-only belirsiz kalem için ayrı test yok.
- `counted_locations` CTE'si ölçülmedi; veri büyürse performans gözlemlenmeli.
- Plan metni ile hint metni birebir aynı değil (kayıtlı sapma, RESULT.md).
