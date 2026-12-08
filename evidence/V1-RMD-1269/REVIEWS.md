# V1-RMD-1269 bağımsız incelemeler

İki salt okunur inceleme (qa-guvenlik-yetki, qa-veritabani). Kod yazmadılar, test koşmadılar. Bulgular ve karar:

## qa-guvenlik-yetki
- Yüksek: kilit POST başarısızsa ekran kilitlenmiyordu (çevrimdışı açık kalıyordu). Düzeltildi: başarısızlıkta yerel kilit gösterilir (fail closed). Açma yine sunucu PIN denetimi ister, çevrimdışı açılamaz. Kalan risk: sunucu kilidi alınamadıysa yenilemede kilit sunucudan gelmez; açık risk olarak kayıtlı.
- Orta: kilitten önce açılmış hub soketleri bildirim almaya devam eder. Hub'larda çağrılabilir metot yok (yalnız okuma). İstemci kilitte hub'ı kapatır. Açık risk: sunucu süpürücüsü locked_at'e bakmıyor; kapsam dışı (hub dosyaları bu görevin yüzeyinde değil), kayıtlı.
- Düşük: PIN kilitlenmesi yalnız kasiyer oturumunu iptal eder; yönetici oturumu kendi PIN'i olmadığı için kalır. Kayıtlı (bilinen kalıntı).
- Düşük: 423 gövdesi elle kuruluyordu (status/traceId yok). Düzeltildi: ortak Error yardımcısı.
- Düşük: PosTerminal Cashier.tsx 423'ü kendi ekranında ele almıyor. Dosya bu görevin yüzeyinde değil; istemci metni Türkçe (api.ts), kayıtlı risk.
- Temiz: yol varyasyonları, çerez silme, Host yeniden başlatma, yanlış PIN, eski token, Türkçe 401 mesajı.

## qa-veritabani
- Düşük: iki oturum için iki ayrı LockAsync çağrısı; ikincisi hata verirse birinci kilit kalır. Kayıtlı; istemci hata sonrası da yerel kilit gösterir.
- Düşük: ADD COLUMN IF NOT EXISTS yok. Repodaki diğer migration'larla aynı kalıp, değiştirilmedi.
- Düşük: süresi dolmuş oturum testi yoktu. Eklendi (LockAsyncRefusesAnExpiredSession, 25/25 geçti).
- Düşük: ManifestTests yorumu son girdiyi 235 gösteriyordu. Düzeltildi.
- Temiz: 238 eklemeli, down geri alıyor, order.json/PhaseBMax/237 sayısı tutarlı, LockAsync COALESCE ile ilk kilit zamanını koruyor, FindSessionAsync filtreleri doğru, rotasyon kilidi kaybetmiyor.
