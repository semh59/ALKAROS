# V1-RMD-1239 incelemeleri

Bağımsız salt okunur iki inceleme (qa-backend, qa-veritabani).

## qa-backend: onay (değişiklikte kusur yok)

- Sınır: `counted_at = from` yalnız açılışta; kapanışta değil. Dönemde çok sayım: en son sayım (değişmedi). Dışlama dalı ve sayaç sözleşmeyle uyumlu. Çağıranlar: `InventoryReportingEndpoints.cs:81`, DI `ReportingModule.cs:26`, istemci `stockApi.ts:61`; API şekli değişmedi.
- Kanıt eksiği (diff yalnız src içeriyordu): düzeltildi, `diff.txt` artık src ve tests içerir.
- Artık kalan (değişiklikten önce vardı, kapsam dışı):
  - Oran yüzdesi (orta): sunucu oran döndürüyor, `StockSection.tsx:139` çarpmadan `%` ekliyor. Reviewer iddiası; bu görevde doğrulanmadı, ayrı görev gerekir.
  - Sayım tarihi ile hareket penceresi hizası ve açılışın alt sınırı yok (orta).
  - `from >= to` aralığı reddedilmiyor, tüm çiftler dışlanır (orta).
  - Gün sınırı UTC (düşük, `stockApi.ts:61`).
  - `counted_at == from` sınır testi yok (düşük); `>=` mutantı bu testle yakalanmaz.

## qa-veritabani: onay (değişiklikte bulgu yok)

- SQL, aralık ayrımı (açılış `<= from`, kapanış `(from, to]`), `117` migration indeksi (`stock_item_id, stock_location_id, counted_at`) yeterli; yeni migration gerekmez; parametre tipi `DateTimeOffset`/`TIMESTAMPTZ` uyumlu.
- Artık kalan (önceden vardı): pencere hizası (orta), `candidate_pairs` tarama maliyeti (düşük), aynı `counted_at` için belirsiz seçim (düşük), UTC gün sınırı (düşük). EXPLAIN koşulmadı.
