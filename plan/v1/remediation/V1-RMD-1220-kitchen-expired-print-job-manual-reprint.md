# V1-RMD-1220 - Süresi geçen mutfak fişinin elle yeniden yazdırılması

- Task ID: V1-RMD-1220
- Status: Blocked
- Assignee: Unassigned
- Work type: implementation
- Surface state: Planned

## Goal

V1-RMD-1214 ile süresi geçen (`Expired`) mutfak yazdırma işleri panelde görünür; ancak bu işler için elle yeniden yazdırma yolu yoktur. Bu görev, mevcut bir yeniden yazdırma yolu bulunursa `Expired` işi için de çalışmasını sağlar (yönetici yetkisi ve gerekçe kuralı mevcut kalıpla aynı).

## Owned surface

- `evidence/V1-RMD-1220/**`

## In scope

1. Kod incelemesi sonucu: `KitchenOperationsEndpoints` yalnız iki yeniden yazdırma uç noktası sunar (`/deliveries/{deliveryId}/reprint-approval` ve `/reprint-rejection`). Bunlar `PhysicalPrintDelivery` (Unknown teslimat) üzerinde çalışır; `PrintJob` üzerinde çalışan bir yeniden yazdırma/yeniden gönderme uç noktası yoktur.
2. `Expired` işinin yazıcıya hiç gönderilmediği için teslimat kaydı yoktur (V1-RMD-1214 kuralı: süre dolan iş yazıcıya gönderilmez). Bu nedenle mevcut onay uç noktası `Expired` işe uygulanamaz.
3. Görev, yeni bir `PrintJob` yeniden gönderme eylemi (yeni endpoint, yeni domain geçişi `Expired -> Pending`, yeni yetki ve gerekçe kuralı) gerektirir. Bu bir yeni özellik kararıdır; mevcut kapsamda değildir.

## Out of scope

- Yeni endpoint, yeni domain geçişi veya yeni yetki eklenmesi (kapsam kararı bekleniyor).
- Yazıcı protokolü, TCP taşıma ve yazıcı adresi denetimi (V1-RMD-1219).

## Dependencies

- V1-RMD-1214

## Blocker

- Mevcut kodda `PrintJob` için yeniden yazdırma/yeniden gönderme yolu yok (yukarıdaki In scope 1-2). Görev, Semih yeni eylemin açılmasına veya kapsamdan çıkarılmasına karar verdikten sonra ancak yeniden planlanarak açılır; karar gelene kadar kod yazılmaz.

## Acceptance evidence

1. Karar kaydı (Semih onayı) ve yeni kapsamın plan commit'inde yazılması.
2. Karar sonrası bu dosyanın kapsamına göre yeniden planlanması; kanıt kuralları o planda tanımlanır.

## Handoff

- None
