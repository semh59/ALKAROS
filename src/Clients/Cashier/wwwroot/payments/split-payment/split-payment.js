// V13-PUI-001: Hesap Ödeme (split payment) standalone sayfası.
// cashier-app.js / cash-session.js'in kendi konvansiyonlarıyla aynı desen:
// bundler yok, IIFE modül, credentials:'include' fetch, Türkçe hata metinleri.
//
// Bu sayfa ?billId=... sorgu parametresiyle açılır. cashier-app.js bugün
// hiçbir Bill kavramı taşımıyor (sipariş girişiyle sınırlı) - cash-session.js
// da aynı şekilde hiçbir yerden bağlantı verilmeden, doğrudan URL ile açılan
// bağımsız bir sayfa; bu görev de aynı, zaten var olan deseni takip ediyor,
// yeni bir sayfa-arası gezinme mekanizması icat etmiyor.
(function () {
  'use strict';

  var money = new Intl.NumberFormat('tr-TR', { style: 'currency', currency: 'TRY' });
  var DRAWER_NOT_OPENED = 'Çekmece açılamadı; elle açın ve yazıcı bağlantısını kontrol edin.';
  var app = document.getElementById('app');

  var PAYMENT_STATUS_LABELS = {
    Initiated: 'Başlatıldı', Pending: 'Beklemede', Approved: 'Onaylandı', Declined: 'Reddedildi', Cancelled: 'İptal edildi',
    Unknown: 'Sonucu bilinmiyor', ReconciliationRequired: 'Mutabakat bekliyor', Refunded: 'İade edildi', PartiallyRefunded: 'Kısmen iade edildi',
  };
  var METHOD_NAMES = { Cash: 'Nakit', Card: 'Kart', ExternalCard: 'Harici POS kartı', Eft: 'Havale / EFT', Account: 'Cari hesap' };
  var METHOD_LABELS = { Cash: 'Nakit', BankCard: 'Kredi/Banka Kartı', ExternalCard: 'Harici POS kartı', Eft: 'EFT/Havale', Account: 'Hesaba yaz (cari)' };
  var SLIP_PATTERN = /^[A-Za-z0-9][A-Za-z0-9\/-]{3,31}$/;
  var SLIP_RULE_TEXT = 'Fiş numarası 4-32 karakter olmalı (harf, rakam, - ve /).';
  var CARD_NUMBER_WARNING = 'Kart numarasını değil, yalnız POS fişindeki fiş numarasını yazın.';

  var MAX_SPLIT_PEOPLE = 50;
  var state = {
    phase: 'checking',
    terminalId: null,
    billId: null,
    summary: null,
    cashSessionId: null,
    // 'open', 'closed' (the server answered 404), 'forbidden' (403: this user may not use the drawer) or 'unknown'
    // (the read failed); only 'closed' means closed.
    cashState: 'unknown',
    cashStateMessage: '',
    summaryStale: false,
    selectedMethod: 'Cash',
    splitCount: 2,
    splitLeft: 0,
    splitTotal: 0,
    savedShares: [],
    // The server keeps no payer per payment: the till remembers who paid which line until the page is reloaded.
    payerLabel: null,
    payerByPayment: {},
    payerPending: null,
    amountDraft: '0.00',
    noteDraft: '',
    resolveReason: '',
    userId: null,
    slipDraft: '',
    externalSlipDraft: '',
    decisionNote: '',
    // V13-PUI-004: EFT/Havale onay kutusu - kasiyer tutarı işletmenin banka
    // hesap hareketinde GÖRDÜĞÜNÜ işaretlemeden "Ödemeyi Ekle" pasif kalır.
    // Yöntem değiştikçe veya her başarılı gönderimden sonra sıfırlanır -
    // bir sonraki EFT tahsilatı kendi onayını taze istemeli.
    eftConfirmed: false,
    locked: false,
    busy: false,
    error: null,
    lastResult: null,
    // V1-RMD-314 (independent 2026-09-26 audit, finding K3): the tender idempotency key for the CURRENT
    // amount/method attempt - generated once (lazily, in submitTender) and kept across a retry (a network
    // failure where the request may have actually landed server-side), so "tekrar dene" replays instead of
    // minting a fresh key that the server can never recognise as the same attempt. Cleared on a real server answer (a
    // genuinely new tender needs a fresh key) and a changed context never matches the stored record. Holds a
    // {context, key, at} record (see tenderKeyFor); the same record in sessionStorage survives a reload.
    tenderIdempotencyKey: null,
    // V1-RMD-292: billing.bill_adjustments summary/list - discount, voluntary tip and any other fee already
    // applied to this bill (billing/bills/{id}/adjustments, GET only for this task; discount/tip are the only
    // two write endpoints this task adds a client for).
    adjustmentSummary: null,
    adjustmentItems: [],
    discountReason: 'ManagerDiscretion',
    discountCalcType: 'Percentage',
    discountValueDraft: '',
    discountNoteDraft: '',
    discountBusy: false,
    discountConfirm: false,
    discountPending: false,
    discountError: null,
    discountNotice: null,
    // A manager approving at the till: only the name lives in state; the password is read from its field, sent and
    // dropped, never stored.
    discountGrantId: null,
    discountApproverName: '',
    discountApproveBusy: false,
    discountApproveError: null,
    discountApprovedBy: null,
    compGrantId: null,
    compApproverName: '',
    compApproveBusy: false,
    compApproveError: null,
    compApprovedBy: null,
    tipAmountDraft: '',
    tipNoteDraft: '',
    tipBusy: false,
    tipError: null,
    undoBusy: false,
    undoError: null,
    // V1-RMD-314 (finding K3): same retry-reuses-the-same-key fix as tenderIdempotencyKey above, for the
    // discount/tip apply requests. V1-RMD-756: each key is bound to the body it was minted for, so an edited
    // form after a network failure gets a new key instead of replaying the first attempt's server record.
    discountIdempotencyKey: null,
    discountRequestSignature: null,
    // A comp waiting for a manager keeps its key: resending the same request is how an approval is picked up.
    compReason: 'CustomerSatisfaction',
    compAmountDraft: '',
    compNoteDraft: '',
    compBusy: false,
    compConfirm: false,
    compPending: false,
    compError: null,
    compNotice: null,
    compIdempotencyKey: null,
    compRequestSignature: null,
    refundRequestKey: null,
    refundRequestSignature: null,
    tipIdempotencyKey: null,
    tipRequestSignature: null,
    // V1-RMD-443: "Hesaba yaz" - the customer whose receivable account this bill (or part of it) is written to.
    customerSearch: '',
    customers: null,
    customersLoading: false,
    selectedCustomerId: null,
    // İptal ve iade: kasiyerin gerekçeyle hesabı iptal etmesi, ödemeyi iade istemesi ve (yetkiliyse) isteği onaylaması.
    cancelReason: '',
    canApproveRefund: false,
    refundApprover: { id: null, name: '', error: null, busy: false },
    cancelOrder: false,
    orderCancelled: false,
    refundDone: null,
    refundRequests: null,
    refundListRead: false,
    refundReasons: {},
    refundSlips: {},
    refundNotes: {},
    refundBusy: false,
    refundError: null,
    refundNotice: null,
    folds: {},
    refundListFailed: false,
    refundAllowance: null,
    billItems: [],
    billTable: null,
    billRead: false,
    billStatus: null,
    itemQty: {},
    itemPayment: '',
    itemStock: '',
    itemReason: '',
    confirmKey: null,
    reasonChoices: {},
    tenderedDraft: '',
    changeDue: null,
    drawerNotice: false,
    receiptError: null,
    receiptBusy: false,
    receiptConfirm: false,
    resetReason: '',
    resetApproverName: '',
    resetBusy: false,
    resetIdempotencyKey: null,
    resetKeyReason: null,
    resetNotice: null,
    resetError: null,
    showRefund: false,
  };

  function enterPaid() {
    state.phase = 'paid';
  }

  function escapeHtml(value) {
    return String(value == null ? '' : value).replace(/[&<>"']/g, function (ch) {
      return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[ch];
    });
  }

  function formatMoney(amount) {
    return money.format(Number(amount || 0));
  }

  function queryParam(name) {
    return new URLSearchParams(window.location.search).get(name);
  }

  // One fixed Turkish sentence per server error code. The server text is never printed, except for the few codes
  // whose sentence carries the amounts or the credit reason of this very request (SERVER_TEXT_CODES).
  var ERROR_TEXTS = {
    ACCOUNT_REFUND_UNSUPPORTED: 'Müşteri hesabına yazılan ödeme buradan iade edilemez.',
    ALREADY_RESOLVED: 'Bu talep zaten yanıtlanmış.',
    APPROVER_LACKS_PERMISSION: 'Bu yönetici bu işlemi onaylama yetkisine sahip değil.',
    MANAGER_CREDENTIAL_INVALID: 'Yönetici adı veya şifre hatalı.',
    MANAGER_LOCKED: 'Bu yönetici hesabı geçici olarak kilitlendi; en geç 15 dakika sonra açılır. Yönetici kendi ekranından onaylayabilir.',
    SELF_APPROVAL_NOT_ALLOWED: 'Kendi talebinizi onaylayamazsınız; yöneticinin kendi hesabıyla girmesi gerekir.',
    TOO_MANY_ATTEMPTS: 'Çok fazla hatalı deneme yapıldı. En geç 15 dakika sonra tekrar deneyin ya da yönetici kendi ekranından onaylasın.',
    ACTIVE_CASH_SESSION_EXISTS: 'Bu terminalde zaten açık bir kasa oturumu var.',
    ALLOWANCE_BELOW_USED: 'İade bütçesi kasiyerin şimdiye kadar kullandığı tutarın altına indirilemez.',
    BILL_BUSY: 'Hesap şu anda başka bir işlem tarafından kullanılıyor; birkaç saniye sonra tekrar deneyin.',
    BILL_HAS_PAYMENT: 'Bu hesapta ödeme var; iptal etmeden önce ödeme iade edilmeli.',
    BILL_HAS_SERVED_ITEMS: 'Bu hesapta servis edilmiş ürün var; kasiyer iptal edemez. Bir yöneticiye başvurun. Ödeme alındıysa "İade iste" ile yönetici onaylı iade başlatabilirsiniz.',
    BILL_NOT_FOUND: 'Hesap bulunamadı.',
    CASH_OUT_EXCEEDS_DRAWER: 'Çıkış tutarı kasadaki nakdi aşıyor.',
    CASH_SESSION_NOT_OWNED: 'Önce kasayı açın: terminalde tek kasa oturumu olur ve nakit yalnız sahibine tahsil edilir; açık oturum size ait değil; oturumu açan kasiyer ya da bir yönetici kapatınca kendi oturumunuzu açın.',
    CLOSED_CASH_SESSION: 'Kasa oturumu açık değil.',
    CONCURRENT_MODIFICATION: 'Hesap bölme tasarımı başka bir işlem tarafından değiştirildi.',
    CONCURRENT_UPDATE: 'Müşteri kaydı başka bir kasada değişti. Listeyi yenileyip tekrar deneyin.',
    CONFIRMATION_DECIDED: 'Bu bildirim zaten karara bağlanmış.',
    CONFIRMATION_PENDING: 'Bu ödeme için onay bekleyen bir bildirim var.',
    CUSTOMER_NOT_FOUND: 'Müşteri bulunamadı.',
    DISCOUNT_AFTER_REFUND: 'Bu hesapta kalem iadesi yapılmış; iadeden sonra indirim ya da ikram uygulanamaz.',
    DISCOUNT_BELOW_COLLECTED: 'Bu indirim, hesaptan şimdiye kadar alınan tutarın altına iniyor; uygulanamaz.',
    DISCOUNT_EXCEEDS_PAYABLE: 'İndirim toplamı hesap tutarını aşıyor.',
    FEATURE_DISABLED: 'Bu özellik bu işletme için kapatılmış.',
    GRANT_DENIED: 'İndirim isteği reddedildi.',
    IDEMPOTENCY_KEY_INVALID: 'İşlem anahtarı boş olamaz ve 128 karakteri aşamaz.',
    IDEMPOTENCY_KEY_REUSED: 'Bu işlem anahtarı farklı bir istek için zaten kullanılmış.',
    INSUFFICIENT_CASH_TENDER: 'Verilen tutar hesaplanan tutarı karşılamıyor.',
    INVALID_CASH_SESSION_STATE: 'Kasa oturumu bu işlem için uygun durumda değil.',
    ITEM_SPLIT_ON_ADJUSTED_BILL: 'Ek ücret veya bahşiş eklenmiş hesap ürün bazında bölünemez; tutar, kişi ya da serbest bölme kullanın.',
    NOTE_INVALID: 'Not en fazla 500 karakter olabilir.',
    NO_OPEN_CASH_SESSION: 'İadeyi isteyen kasiyerin, isteği yaptığı terminalde açık kasa oturumu yok.',
    OVER_ALLOCATION: 'İstenen tutar hesabın kalan bakiyesini aşıyor.',
    PAYMENT_NOT_REFUNDABLE: 'Bu ödeme iade edilemez; yalnızca onaylanmış ve iade edilmemiş ödeme iade istenebilir.',
    PAYMENT_NOT_RESOLVABLE: 'Bu ödeme artık elle çözülemez; sayfayı yenileyip durumu kontrol edin.',
    REASON_REQUIRED: 'İptal gerekçesi 1 ile 500 karakter arasında olmalı.',
    REFUND_ALREADY_REQUESTED: 'Bu ödeme için açık bir iade isteği zaten var.',
    RECEIPT_NOT_PRINTED: 'Bu hesabın fişi henüz basılmadı; sıfırlanacak orijinal yok.',
    RECEIPT_RESET_SELF: 'Orijinal fişi siz bastınız; hakkı başka bir yönetici sıfırlamalı.',
    RECEIPT_RESET_LIMIT: 'Bu hesabın orijinal fiş hakkı en fazla 2 kez sıfırlanabilir.',
    REFUND_AMOUNT_EXCEEDS_PAYMENT: 'İade tutarı seçilen ödemenin kalan tutarını aşıyor.',
    REFUND_AMOUNT_INVALID: 'İade tutarı sıfırdan büyük olmalı.',
    REFUND_EARLIER_OVERPAID: 'Önceki iade sonradan verilen indirim yüzünden fazla ödendi; bu kalemi diğer kalan kalemlerle birlikte iade edin.',
    REFUND_ITEMS_DUPLICATE: 'Aynı kalem iade listesinde bir kez yer alabilir.',
    REFUND_ITEM_NOT_ON_BILL: 'Seçilen kalem bu hesapta yok.',
    REFUND_ITEM_QUANTITY: 'Bu kalemden istenen adet iade edilebilir adedi aşıyor.',
    REFUND_QUANTITY_INVALID: 'İade adedi sıfırdan büyük olmalı ve en çok 3 ondalık içermeli.',
    STOCK_RESTORE_FAILED: 'Ürünün stoğu geri verilemedi; iptal yapılmadı.',
    ORDER_QUANTITY_NOT_ALLOWED: 'Bu ürün için bu adet girilemez: tam adet girin. Yarım porsiyon yalnız ayarı açık ürünlerde, 0,5\'in katı olarak girilebilir.',
    REFUND_QUANTITY_NOT_WHOLE: 'Bu ürün yalnız tam adet olarak iade edilebilir.',
    ORDER_HAS_PAYMENT: 'Bu siparişin hesabında ödeme var; iptal etmeden önce ödeme iade edilmeli.',
    ORDER_CANCEL_NOT_ALLOWED: 'Sipariş bu durumda iptal edilemez.',
    ORDER_HAS_SERVED_ITEMS: 'Servis edilmiş ürün var; sipariş iptal edilemez, hesabı kapatın.',
    CONCURRENCY_CONFLICT: 'Kayıt başka bir işlem tarafından değiştirildi; sayfayı yenileyip tekrar deneyin.',
    ADJUSTMENT_UNDO_BELOW_COLLECTED: 'Geri alınırsa ödenecek tutar, hesaptan şimdiye kadar alınan tutarın altına iniyor; geri alınamaz.',
    REFUND_STATE: 'İade isteği bu durumda değil; sayfayı yenileyin.',
    REFUND_STOCK_UNAVAILABLE: 'Stoka geri alma bu işletmede kullanılamıyor.',
    RESOLUTION_REASON_INVALID: 'Gerekçe yazmalısınız (en fazla 500 karakter).',
    SAME_ACTOR: 'Bildirimi yapan kişi onaylayamaz; başka bir yetkili onaylamalı. Tek yöneticili işletmelerde Ayarlar\'dan "Yönetici kendi talebini onaylayabilir" açılabilir.',
    SELF_DECISION: 'İadeyi isteyen kişi kendi isteği hakkında karar veremez; başka bir yetkili onaylamalı veya reddetmeli. Tek yöneticili işletmelerde Ayarlar\'dan "Yönetici kendi talebini onaylayabilir" açılabilir.',
    SLIP_INVALID: 'Fiş numarası 4-32 karakter olmalı (harf, rakam, - ve /).',
    SLIP_REUSED: 'Bu fiş numarası başka bir ödemeye zaten bağlı.',
    TENDER_BILL_NOT_PAYABLE: 'Bu hesap iptal edilmiş; tahsilat alınamaz. Hesabı yenileyin.',
    TENDER_IDEMPOTENCY_KEY_REUSED: 'İşlem kimliği başka bir tutarla zaten kullanılmış.',
    ADJUSTMENT_NOT_UNDOABLE: 'Yalnızca indirim ve bahşiş geri alınabilir.',
    BILL_OTHER_TERMINAL: 'Bu hesap başka bir kasada açık; yalnızca o kasa veya bir yönetici işlem yapabilir.',
    DISCOUNT_TYPE_INVALID: 'İndirim türü yüzde ya da tutar olmalı.',
    IDEMPOTENCY_KEY_REQUIRED: 'İşlem anahtarı gerekli.',
    REFUND_INPUT_INVALID: 'İade bilgisi geçersiz.',
    CARD_TERMINAL_NOT_CONFIGURED: 'Kart terminali tanımlı değil; kartla tahsilat yapılamaz. Nakit veya EFT kullanın.',
    REFUND_REQUEST_NOT_YOURS: 'Bu iade isteğini siz açmadınız; yönetici onayı yalnız isteği açan kasiyerin ekranından verilebilir.',
    CARD_TERMINAL_CONFIGURED: 'Kart terminali tanımlı; harici POS kartı kullanılamaz. Kartla tahsilat için Kredi/Banka Kartı yöntemini seçin.',
    EXTERNAL_CARD_SLIP_INVALID: 'Fiş numarası 4-32 karakter olmalı (harf, rakam, - ve /). Kart numarasını yazmayın.',
    EXTERNAL_CARD_SLIP_IS_CARD_NUMBER: 'Bu bir kart numarasına benziyor. Kart numarasını yazmayın; yalnız POS fişindeki fiş numarasını yazın.',
    EXTERNAL_CARD_SLIP_REUSED: 'Bu fiş numarası bu hesapta zaten kayıtlı. Aynı fişi iki kez girmeyin.',
    TENDER_METHOD_UNKNOWN: 'Tanınmayan ödeme yöntemi.',
    UNSUPPORTED_ORDER_STATE: 'Bu sipariş durumunda hesap açılamaz.',
    USE_CASH_TENDER_ENDPOINT: 'Nakit ödeme için kasa oturumunun kendi tahsilat adresi kullanılmalı.',
  };
  var SERVER_TEXT_CODES = [
    'TENDER_OVER_ALLOCATION', 'TENDER_UNSETTLED_PAYMENT_EXISTS', 'CREDIT_DENIED', 'RECEIPT_EXCEEDS_BALANCE',
    'DISCOUNT_VALUE_INVALID', 'DISCOUNT_REASON_INVALID', 'TIP_AMOUNT_INVALID', 'UNSUPPORTED_BILL_STATE', 'NOTES_TOO_LONG', 'ALLOWANCE_INVALID', 'REFUND_TEXT_INVALID',
  ];

  function describeHttpFailure(status, body) {
    var code = body && body.error && body.error.code;
    if (code && ERROR_TEXTS[code]) return ERROR_TEXTS[code];
    if (code && SERVER_TEXT_CODES.indexOf(code) !== -1 && body.error.message) return body.error.message;
    if (status === 401) return 'Oturumunuz sona ermiş. Lütfen tekrar giriş yapın.';
    if (status === 403) return 'Bu işlem için yetkiniz yok.';
    if (status === 404) return 'Kayıt bulunamadı.';
    if (status === 409) return 'İşlem, hesabın güncel durumuyla çakışıyor. Sayfayı yenileyip tekrar deneyin.';
    if (status === 429) return 'Çok fazla istek gönderildi. Lütfen birkaç saniye bekleyin.';
    if (status >= 500) return 'Sunucu tarafında bir sorun oluştu. Lütfen tekrar deneyin.';
    return 'İstek tamamlanamadı.';
  }

  // AbortSignal.timeout is missing in older browsers; without a signal a hung connection would never end.
  function timeoutSignal(ms) {
    if (typeof AbortSignal !== 'undefined' && AbortSignal.timeout) return AbortSignal.timeout(ms);
    if (typeof AbortController === 'undefined') return undefined;
    var controller = new AbortController();
    setTimeout(function () { controller.abort(); }, ms);
    return controller.signal;
  }

  function api(path, options) {
    options = options || {};
    return fetch(path, {
      method: options.method || 'GET',
      credentials: 'include',
      headers: options.body ? Object.assign({ 'Content-Type': 'application/json' }, options.headers) : undefined,
      body: options.body ? JSON.stringify(options.body) : undefined,
      signal: timeoutSignal(15000),
    }).then(function (response) {
      // V1-RMD-291: one place catches a dropped session, from ANY call, not
      // just the bootstrap check - before this a 401 from a mid-use action
      // (resolve/claim/decide/tender below) only added an inline message to
      // the already-stale 'ready' screen; nothing sent the cashier back to
      // where they could actually sign in again.
      if (response.status === 401 && state.phase !== 'login') {
        state.phase = 'login';
        render();
      }
      if (response.status === 204) return { ok: true, status: response.status, body: null };
      return response.json().catch(function () { return null; }).then(function (body) {
        return { ok: response.ok, status: response.status, body: body };
      });
    });
  }

  function tendersBase() {
    return '/api/v1/terminals/' + state.terminalId + '/billing/bills/' + state.billId + '/tenders/';
  }

  function billBase() {
    return '/api/v1/terminals/' + state.terminalId + '/billing/bills/' + state.billId;
  }

  // V1-RMD-292: DiscountReasonCatalog's own codes (ALKAROS.Billing.Adjustments) - the server rejects any
  // other value, so this list is exhaustive by construction, not a guess.
  var DISCOUNT_REASON_LABELS = {
    CustomerLoyalty: 'Müşteri sadakati',
    PromotionalOffer: 'Promosyon',
    ServiceRecovery: 'Hizmet telafisi (şikayet/hata düzeltmesi)',
    ManagerDiscretion: 'Yönetici takdiri / düzeltme',
  };

  // ComplimentaryReasonCatalog's own codes (ALKAROS.Orders.ItemExceptions); the server rejects any other value.
  var COMP_REASON_LABELS = {
    CustomerSatisfaction: 'Müşteri memnuniyeti',
    ManagerPromotion: 'Yönetici ikramı',
    VIPGuest: 'Özel misafir',
    ServiceApology: 'Hizmet özrü',
  };

  // AdjustmentType's own enum (ALKAROS.Billing.Adjustments) - every value GET .../adjustments can return.
  var ADJUSTMENT_TYPE_LABELS = {
    DiscountPercentage: 'İndirim (%)',
    DiscountAmount: 'İndirim (tutar)',
    ServiceFee: 'Ücret',
    Kuver: 'Kuver',
    Tip: 'Bahşiş',
  };

  function setBusy(value) { state.busy = value; render(); }
  function setError(message) { state.error = message; lastShownError = null; render(); }

  // V1-RMD-378 (module-by-module UI audit round 2, T7 - rol-arası haberleşme): a card payment
  // "onay bekliyor" needs a SECOND, different manager to approve it (V1-RMD-283's own two-person
  // rule) - but nothing here ever refreshed while this page sat open waiting. A manager watching
  // this exact screen for the other manager's decision (on a different terminal) saw only the
  // stale "Onay bekliyor" state forever, with no way to know it resolved short of manually
  // reloading. Polls only while a real pending confirmation exists - the one moment a SECOND
  // person's action anywhere else in the system can change what this screen should show with no
  // action from whoever is looking at it.
  var pendingConfirmationPollTimer = null;
  var approvalPollTimer = null;
  // The poll redraws the whole page; put the caret back so a cashier typing a note is not thrown out of the field.
  // Fields drawn without an id are found again by the data attribute that identifies them.
  var FIELD_KEYS = ['data-refund-reason', 'data-refund-note', 'data-item-qty', 'data-refund-slip', 'data-reason-select'];
  function focusSelector(element) {
    if (!element || !app.contains(element)) return '';
    if (element.id) return '#' + element.id;
    for (var i = 0; i < FIELD_KEYS.length; i++) {
      var value = element.getAttribute(FIELD_KEYS[i]);
      if (value !== null) return '[' + FIELD_KEYS[i] + '="' + value.replace(/"/g, '\\"') + '"]';
    }
    return '';
  }
  function renderKeepingFocus() {
    var active = document.activeElement;
    var selector = focusSelector(active);
    var start = selector && typeof active.selectionStart === 'number' ? active.selectionStart : null;
    var end = selector && typeof active.selectionEnd === 'number' ? active.selectionEnd : null;
    render();
    var again = selector ? document.querySelector(selector) : null;
    if (!again) return;
    again.focus();
    if (start !== null && again.setSelectionRange) again.setSelectionRange(start, end);
  }
  // Resends a waiting request with its own key without redrawing: only a decided answer (applied or refused) is
  // shown; "still waiting" and server failures stay silent so the form is not rebuilt every few seconds.
  function probeApproval(kind, redrawWhenSilent) {
    var isDiscount = kind === 'discount';
    var signature = isDiscount ? state.discountRequestSignature : state.compRequestSignature;
    var body = JSON.parse(signature);
    body.IdempotencyKey = isDiscount ? state.discountIdempotencyKey : state.compIdempotencyKey;
    state[kind + 'Busy'] = true;
    api(billBase() + '/' + kind, { method: 'POST', body: body }).then(function (result) {
      if (result.status >= 500 || (result.ok && result.body && result.body.status === 'Pending')) {
        state[kind + 'Busy'] = false;
        // The one check right after a refresh follows a draw that showed the button busy.
        if (redrawWhenSilent) render();
        return;
      }
      return isDiscount ? discountAnswered(result, signature) : compAnswered(result, signature);
    }).catch(function () {
      state[kind + 'Busy'] = false;
      if (redrawWhenSilent) render();
    });
  }
  function renderApproveHere(kind) {
    if (!state[kind + 'Pending'] || !state[kind + 'GrantId']) return '';
    var busy = state[kind + 'ApproveBusy'];
    var disabled = busy ? ' disabled' : '';
    var what = kind === 'comp' ? 'ikram onayı' : 'indirim onayı';
    return (
      '<div class="sp-field"><span class="sp-field-label">' + what.charAt(0).toLocaleUpperCase('tr-TR') + what.slice(1) + ' · Yönetici burada onaylasın</span>' +
      (state[kind + 'ApproveError'] ? '<div class="sp-alert-body" role="alert" style="color:var(--color-danger)">' + escapeHtml(state[kind + 'ApproveError']) + '</div>' : '') +
      '<input class="sp-input" type="text" id="' + kind + '-approver-name" autocomplete="off" maxlength="64" placeholder="Yönetici kullanıcı adı" aria-label="Yönetici kullanıcı adı (' + what + ')"' +
      disabled + ' value="' + escapeHtml(state[kind + 'ApproverName']) + '">' +
      '<input class="sp-input" type="password" id="' + kind + '-approver-secret" autocomplete="off" maxlength="256" placeholder="Yönetici şifresi" aria-label="Yönetici şifresi (' + what + ')"' + disabled + '>' +
      '<button class="sp-btn sp-btn-secondary" id="' + kind + '-approve-here" type="button"' + disabled + '>' +
      (busy ? 'Onaylanıyor…' : 'Yönetici onayı ver') + '</button>' +
      '</div>'
    );
  }
  function appliedNotice(kind, label) {
    var by = state[kind + 'ApprovedBy'];
    state[kind + 'ApprovedBy'] = null;
    return by ? label + ', ' + by + ' onayıyla uygulandı.' : label + ' uygulandı ve kaydedildi.';
  }
  // The manager's server-side check decides everything; a decided answer re-sends the waiting request, which applies it.
  function approveHere(kind) {
    var nameInput = document.getElementById(kind + '-approver-name');
    var secretInput = document.getElementById(kind + '-approver-secret');
    var name = nameInput.value.trim();
    var secret = secretInput.value;
    state[kind + 'ApproverName'] = name;
    if (!name || !secret) {
      state[kind + 'ApproveError'] = 'Yönetici adı ve şifresini girin.';
      render();
      return;
    }
    state[kind + 'ApproveBusy'] = true;
    state[kind + 'ApproveError'] = null;
    render();
    var key = kind === 'discount' ? state.discountIdempotencyKey : state.compIdempotencyKey;
    api(billBase() + '/approvals/' + state[kind + 'GrantId'] + '/approve', {
      method: 'POST',
      body: { IdempotencyKey: key, Username: name, Password: secret },
    }).then(function (result) {
      state[kind + 'ApproveBusy'] = false;
      var code = result.body && result.body.error && result.body.error.code;
      // The form was edited while the answer was on its way: that request is gone, so the old one is not re-sent.
      if (!state[kind + 'Pending']) {
        render();
        return;
      }
      if (result.ok || code === 'ALREADY_RESOLVED') {
        state[kind + 'ApprovedBy'] = result.ok ? result.body.approverName : null;
        render();
        probeApproval(kind);
        return;
      }
      state[kind + 'ApproveError'] = describeHttpFailure(result.status, result.body);
      render();
    }).catch(function () {
      state[kind + 'ApproveBusy'] = false;
      state[kind + 'ApproveError'] = 'Bağlantı kurulamadı. Tekrar deneyin.';
      render();
    });
  }
  // A request waiting for a manager outlives a page refresh: its grant number, key and body go to sessionStorage (never a
  // name or password), so the screen can take the request up again and the manager can still approve it here.
  var PENDING_APPROVAL_STORAGE = 'alkaros_pending_approval';
  // Nothing is written or wiped before the stored record has been read back: a screen that failed to load (sign-in, network)
  // must not erase a request that is still waiting.
  var approvalsRestored = false;
  function persistApprovals() {
    if (!approvalsRestored) return;
    var record = { billId: state.billId, userId: state.userId };
    ['discount', 'comp'].forEach(function (kind) {
      var key = state[kind + 'IdempotencyKey'];
      if (state[kind + 'Pending'] && key && state[kind + 'GrantId'] && state[kind + 'RequestSignature']) {
        record[kind] = { grantId: state[kind + 'GrantId'], key: key, body: state[kind + 'RequestSignature'] };
      }
    });
    try {
      if (record.discount || record.comp) window.sessionStorage.setItem(PENDING_APPROVAL_STORAGE, JSON.stringify(record));
      else window.sessionStorage.removeItem(PENDING_APPROVAL_STORAGE);
    } catch (err) { /* storage unavailable: only the restore after a refresh is lost */ }
  }
  function restoreApprovals() {
    approvalsRestored = true;
    var record = null;
    try { record = JSON.parse(window.sessionStorage.getItem(PENDING_APPROVAL_STORAGE)); } catch (err) { record = null; }
    // A request is its cashier's own: another sign-in on this tab never picks it up.
    if (!record || record.billId !== state.billId || record.userId !== state.userId) return;
    ['discount', 'comp'].forEach(function (kind) {
      var saved = record[kind];
      var body = null;
      try { body = saved ? JSON.parse(saved.body) : null; } catch (err) { body = null; }
      if (!body || !saved.key || !saved.grantId) return;
      state[kind + 'Pending'] = true;
      state[kind + 'GrantId'] = saved.grantId;
      state[kind + 'IdempotencyKey'] = saved.key;
      state[kind + 'RequestSignature'] = saved.body;
      state[kind + 'Notice'] = kind === 'discount' ? DISCOUNT_WAITING_NOTICE : COMP_WAITING_NOTICE;
      if (kind === 'discount') {
        state.discountCalcType = body.CalculationType;
        state.discountValueDraft = String(body.Value);
        state.discountReason = body.ReasonCode;
        state.discountNoteDraft = body.Notes || '';
      } else {
        state.compAmountDraft = String(body.Amount);
        state.compReason = body.ReasonCode;
        state.compNoteDraft = body.Notes || '';
      }
    });
  }
  function ensureApprovalPoll() {
    persistApprovals();
    var waiting = state.discountPending || state.compPending;
    if (waiting && !approvalPollTimer) {
      approvalPollTimer = window.setInterval(function () {
        if (document.hidden || state.busy) return;
        if (state.discountPending && !state.discountBusy) probeApproval('discount');
        if (state.compPending && !state.compBusy) probeApproval('comp');
      }, 5000);
    } else if (!waiting && approvalPollTimer) {
      window.clearInterval(approvalPollTimer);
      approvalPollTimer = null;
    }
  }
  function ensurePendingConfirmationPoll() {
    var pending = state.summary && state.summary.unsettledPayment && state.summary.unsettledPayment.pendingConfirmation;
    if (pending && !pendingConfirmationPollTimer) {
      pendingConfirmationPollTimer = window.setInterval(function () {
        if (summaryReadsInFlight > 0) return;
        refreshSummary().then(renderKeepingFocus);
      }, 5000);
    } else if (!pending && pendingConfirmationPollTimer) {
      window.clearInterval(pendingConfirmationPollTimer);
      pendingConfirmationPollTimer = null;
    }
  }

  // ---- bootstrap -----------------------------------------------------

  function bootstrap() {
    state.billId = queryParam('billId');
    // The table panel's Iptal / iade button lands here with the refund section already open.
    if (queryParam('open') === 'refund') { state.folds.refund = state.folds.refundPaid = true; state.showRefund = true; }
    if (!state.billId) {
      state.phase = 'missingBill';
      render();
      return;
    }
    api('/api/v1/auth/session/current').then(function (result) {
      if (!result.ok) {
        if (result.status === 401 || result.status === 403) {
          state.phase = 'login';
        } else {
          state.error = describeHttpFailure(result.status, result.body);
          state.phase = 'loadError';
        }
        render();
        return;
      }
      state.terminalId = result.body.terminalId;
      state.userId = result.body.userId || null;
      state.canApproveRefund = Array.isArray(result.body.capabilities) && result.body.capabilities.indexOf('payments.refund.approve') !== -1;
      loadEverything();
    }).catch(function () {
      state.error = 'Sunucuya ulaşılamadı. Bağlantınızı kontrol edip yeniden deneyin.';
      state.phase = 'loadError';
      render();
    });
  }

  // The split saved on the POS screen (who owes what) becomes one-tap amounts here; a failure just hides them.
  function loadSavedShares() {
    var designBase = billBase() + '/split-design';
    Promise.all([api(designBase), api(designBase + '/owners')]).then(function (results) {
      if (!results[0].ok || !results[0].body) return;
      var labels = {};
      (results[1].ok && Array.isArray(results[1].body) ? results[1].body : []).forEach(function (owner) {
        labels[owner.ownerId] = owner.label;
      });
      var totals = {};
      var order = [];
      (results[0].body.allocations || []).forEach(function (allocation) {
        var id = allocation.ownerId || allocation.legacyOwnerReference;
        if (!id) return;
        if (!(id in totals)) { totals[id] = 0; order.push(id); }
        totals[id] += Number(allocation.amount) || 0;
      });
      state.savedShares = order.map(function (id) {
        return { label: labels[id] || 'Kişi ' + (order.indexOf(id) + 1), amount: Math.round(totals[id] * 100) / 100 };
      });
      render();
    }).catch(function () { state.savedShares = []; });
  }

  // The guest's screen follows the bill being paid; a failure leaves the cashier's work untouched.
  function showBillOnCustomerDisplay() {
    api(billBase() + '/show-on-display', { method: 'POST' }).then(function (result) {
      if (!result.ok) console.error('Müşteri ekranına bağlanamadı:', result.status);
    }).catch(function (error) {
      console.error('Müşteri ekranına bağlanamadı:', error);
    });
  }

  // A failed read is a result like any other here: the bill must stay payable by the other methods.
  function readCashSession() {
    return api('/api/v1/terminals/' + state.terminalId + '/cash-sessions/active').catch(function () {
      return { ok: false, status: 0, body: null };
    });
  }

  // Only a 404 means "no open drawer"; anything else that is not a success is a failed read, never "closed".
  // Cash is never swapped for another method on the cashier's behalf: it is just left unselected.
  function applyCashSession(result) {
    var othersSession = result.ok && state.userId && result.body.cashierUserId && result.body.cashierUserId !== state.userId;
    state.cashSessionId = result.ok && !othersSession ? result.body.cashSessionId : null;
    state.cashState = othersSession ? 'notOwned' : result.ok ? 'open' : result.status === 404 ? 'closed' : result.status === 403 ? 'forbidden' : 'unknown';
    state.cashStateMessage = state.cashState === 'unknown'
      ? (result.status === 0 ? 'Sunucuya ulaşılamadı. Bağlantınızı kontrol edip yeniden deneyin.' : describeHttpFailure(result.status, result.body))
      : '';
    if (state.cashState === 'open') {
      if (!state.selectedMethod) state.selectedMethod = 'Cash';
    } else if (state.selectedMethod === 'Cash') {
      state.selectedMethod = null;
    }
  }

  function retryCashState() {
    readCashSession().then(function (result) {
      applyCashSession(result);
      render();
    });
  }

  function renderCashStateNotice() {
    if (state.cashState === 'open') return '';
    if (state.cashState === 'forbidden') {
      return '<div class="sp-alert sp-alert-warning" id="cash-state-notice" role="status"><span class="sp-alert-icon">!</span><div>' +
        '<div class="sp-alert-title">Nakit tahsilat için kasa izniniz yok</div>' +
        '<div class="sp-alert-body">Kart, EFT veya cari hesapla devam edebilirsiniz; nakit için kasa izni olan bir kullanıcı gerekir.</div></div></div>';
    }
    if (state.cashState === 'notOwned') {
      return '<div class="sp-alert sp-alert-warning" id="cash-state-notice" role="status"><span class="sp-alert-icon">!</span><div>' +
        '<div class="sp-alert-title">Önce kasayı açın</div>' +
        '<div class="sp-alert-body">Bir terminalde tek kasa oturumu olur ve nakit yalnız oturumun sahibine tahsil edilir. Açık oturum size ait değil: oturumu açan kasiyer ya da bir yönetici kapatmalı, sonra kendi oturumunuzu açın. Kart, EFT veya cari hesapla devam edebilirsiniz.</div>' +
        '<div class="sp-notice-actions"><a class="sp-btn sp-btn-secondary" href="/cashier/payments/cash-session/index.html">Kasa oturumu</a></div></div></div>';
    }
    var closed = state.cashState === 'closed';
    return '<div class="sp-alert sp-alert-warning" id="cash-state-notice" role="status"><span class="sp-alert-icon">!</span><div>' +
      '<div class="sp-alert-title">' + (closed ? 'Kasa oturumu kapalı' : 'Kasa durumu okunamadı') + '</div>' +
      '<div class="sp-alert-body">' +
      (closed
        ? 'Nakit tahsilat için önce kasa oturumunu açın. Kart, EFT veya cari hesapla devam edebilirsiniz.'
        : escapeHtml(state.cashStateMessage) + ' Nakit tahsilat kasa durumu okunana kadar kapalı; diğer yöntemlerle devam edebilirsiniz.') +
      '</div><div class="sp-notice-actions">' +
      (closed
        ? '<a class="sp-btn sp-btn-secondary" href="/cashier/payments/cash-session/index.html">Kasayı aç</a>'
        : '<button type="button" class="sp-btn sp-btn-secondary" id="retry-cash-state">Kasa durumunu yeniden oku</button>') +
      '</div></div></div>';
  }

  function loadEverything() {
    Promise.all([
      api(tendersBase()),
      readCashSession(),
      api(billBase() + '/adjustments'),
    ]).then(function (results) {
      var summaryResult = results[0];
      var cashResult = results[1];
      var adjustmentsResult = results[2];

      if (summaryResult.status === 404) {
        state.phase = 'missingBill';
        render();
        return;
      }
      if (summaryResult.status === 401) {
        state.phase = 'login';
        render();
        return;
      }
      if (!summaryResult.ok) {
        state.error = describeHttpFailure(summaryResult.status, summaryResult.body);
        state.phase = 'loadError';
        render();
        return;
      }
      state.error = null;

      state.summary = summaryResult.body;
      dropUnavailableMethod();
      applyCashSession(cashResult);
      applyAdjustmentsResult(adjustmentsResult);

      // V1-RMD-258/V13-RMD-002: the server persists a real, unresolved
      // Payment (Pending/Unknown/ReconciliationRequired) for this bill and
      // reports it as `summary.unsettledPayment` - the lock is re-derived
      // from THIS on every load, not tracked purely in this page's own
      // in-memory state, so a page reload after an unresolved BankCard
      // attempt correctly shows the same "manuel mutabakat gerekiyor"
      // banner instead of silently letting a new tender attempt through
      // client-side only to be rejected by the server with a generic error.
      state.locked = !!state.summary.unsettledPayment;
      state.amountDraft = remainingAmount().toFixed(2);
      if (remainingAmount() <= 0.004) enterPaid(); else state.phase = 'ready';
      // V1-RMD-314: a fresh load re-derives everything from server truth; the in-memory record is dropped and
      // only the stored one, matched by context (including the new remaining amount), can come back.
      state.tenderIdempotencyKey = null;
      restoreApprovals();
      loadRefundRequests();
      loadSavedShares();
      showBillOnCustomerDisplay();
      render();
      // A request restored after a refresh may have been decided meanwhile: ask once now, not only at the next poll.
      if (state.discountPending) probeApproval('discount', true);
      if (state.compPending) probeApproval('comp', true);
    }).catch(function () {
      state.error = 'Hesap bilgisi okunamadı. Bağlantınızı kontrol edin.';
      state.phase = 'loadError';
      render();
    });
  }

  // V1-RMD-298 (independent 2026-09-26 audit, finding K1): fixed. GET .../tenders/ now returns the real,
  // discount/tip-adjusted ceiling (AdjustmentCalculator.Calculate's AdjustedPayableAmount), not the Bill's
  // own never-updated PayableAmount - see DualScreenApplication.Payments.cs. The allocation/closure gates
  // (PaymentAllocationFactory, BillPaymentClosureCalculator, CashTenderHandler, EftTenderHandler) were fixed
  // the same way, so this value is now genuinely authoritative for tendering: a discount/tip now really does
  // change what must be collected and when the bill closes, matching what this page has always shown.
  function dropUnavailableMethod() {
    var terminalMissing = !!state.summary && state.summary.cardTerminalConfigured === false;
    if ((state.selectedMethod === 'BankCard' && terminalMissing) || (state.selectedMethod === 'ExternalCard' && !terminalMissing)) {
      state.selectedMethod = state.cashState === 'open' ? 'Cash' : null;
    }
  }

  function remainingAmount() {
    return state.summary ? state.summary.remainingAmount : 0;
  }

  function applyAdjustmentsResult(result) {
    if (!result || !result.ok) return;
    state.adjustmentItems = result.body.adjustments || [];
    state.adjustmentSummary = result.body.summary || null;
  }

  function refreshAdjustments() {
    return api(billBase() + '/adjustments').then(applyAdjustmentsResult);
  }

  // ---- actions ---------------------------------------------------------

  // Reads that overlap (the poll, a tender's own re-read) must not let an older answer overwrite a newer one,
  // and a failed read must not leave stale amounts looking current.
  var summaryReadSequence = 0;
  var summaryReadsInFlight = 0;
  function refreshSummary() {
    var mine = ++summaryReadSequence;
    summaryReadsInFlight++;
    return api(tendersBase()).then(function (result) {
      if (mine !== summaryReadSequence) return true;
      if (!result.ok) {
        state.summaryStale = true;
        return false;
      }
      state.summaryStale = false;
      state.summary = result.body;
      if (state.payerPending) {
        state.summary.allocations.forEach(function (line) {
          if (state.payerPending.before.indexOf(line.paymentId) === -1) state.payerByPayment[line.paymentId] = state.payerPending.label;
        });
        state.payerPending = null;
      }
      dropUnavailableMethod();
      // Re-derive the lock from server truth on every refresh, same as
      // loadEverything() does on initial load (V1-RMD-258/V13-RMD-002) -
      // this both sets the lock when a fresh RequiresReconciliation lands,
      // and clears it once a real resolution exists server-side.
      state.locked = !!state.summary.unsettledPayment;
      if (remainingAmount() <= 0.004 && !state.locked) enterPaid();
      return true;
    }).catch(function () {
      if (mine === summaryReadSequence) state.summaryStale = true;
      return false;
    }).then(function (fresh) {
      summaryReadsInFlight--;
      return fresh;
    });
  }

  function retrySummary() {
    refreshSummary().then(render);
  }

  function renderStaleNotice() {
    if (!state.summaryStale) return '';
    return '<div class="sp-alert sp-alert-warning" id="summary-stale-notice" role="status"><span class="sp-alert-icon">!</span><div>' +
      '<div class="sp-alert-title">Hesap bilgisi güncellenemedi</div>' +
      '<div class="sp-alert-body">Ekrandaki tutarlar eski olabilir. Yeni tahsilat eklemeden önce hesabı yeniden okuyun.</div>' +
      '<div class="sp-notice-actions"><button type="button" class="sp-btn sp-btn-secondary" id="retry-summary">Hesabı yeniden oku</button></div>' +
      '</div></div>';
  }

  // A tapped saved share names its own person; an equal split counts people off in order.
  function currentPayer() {
    if (state.payerLabel) return state.payerLabel;
    return state.splitLeft > 0 ? 'Kişi ' + (state.splitTotal - state.splitLeft + 1) : null;
  }

  function nextShare() {
    if (!(state.splitLeft > 1)) return remainingAmount();
    return Math.round((remainingAmount() / state.splitLeft) * 100) / 100;
  }

  function submitEqualSplit() {
    var count = Math.min(MAX_SPLIT_PEOPLE, Math.max(2, Math.round(Number(state.splitCount) || 2)));
    state.splitLeft = count;
    state.splitTotal = count;
    state.payerLabel = null;
    state.splitCount = count;
    state.amountDraft = nextShare().toFixed(2);
    // V1-RMD-314: a recalculated split amount is a genuinely different tender attempt.
    state.tenderIdempotencyKey = null;
    render();
  }

  // V1-RMD-264: a manager declares the unconfirmed card payment was NOT
  // charged. The server decides who may do this (403 for a plain cashier).
  function resolveNotCharged() {
    var reason = (state.resolveReason || '').trim();
    if (!reason) {
      setError('Gerekçe yazmalısınız.');
      return;
    }
    var unsettled = state.summary && state.summary.unsettledPayment;
    if (!unsettled) return;
    setBusy(true);
    state.error = null;
    api(tendersBase() + 'unsettled/' + unsettled.paymentId + '/not-charged', {
      method: 'POST',
      body: { reason: reason },
    }).then(function (result) {
      state.busy = false;
      if (result.ok) {
        state.resolveReason = '';
        return refreshSummary().then(function () { render(); });
      }
      state.error = result.status === 403
        ? 'Bu işlem için müdür yetkisi gerekir. Yetkili bir kullanıcıyla giriş yapın.'
        : describeHttpFailure(result.status, result.body);
      render();
    }).catch(function () {
      state.busy = false;
      setError('Bağlantı kurulamadı. Tekrar deneyin.');
    });
  }

  function claimCardCharged() {
    var slip = (state.slipDraft || '').trim();
    if (!slip) {
      setError('Fiş numarasını yazın.');
      return;
    }
    var unsettled = state.summary && state.summary.unsettledPayment;
    if (!unsettled) return;
    setBusy(true);
    state.error = null;
    api(tendersBase() + 'unsettled/' + unsettled.paymentId + '/card-charged', {
      method: 'POST',
      body: { slipNumber: slip, note: null },
    }).then(function (result) {
      state.busy = false;
      if (result.ok) {
        state.slipDraft = '';
        return refreshSummary().then(function () { render(); });
      }
      state.error = result.status === 403
        ? 'Bu işlem için müdür yetkisi gerekir. Yetkili bir kullanıcıyla giriş yapın.'
        : describeHttpFailure(result.status, result.body);
      render();
    }).catch(function () {
      state.busy = false;
      setError('Bağlantı kurulamadı. Tekrar deneyin.');
    });
  }

  function decideConfirmation(decision) {
    var pending = state.summary && state.summary.unsettledPayment && state.summary.unsettledPayment.pendingConfirmation;
    if (!pending) return;
    setBusy(true);
    state.error = null;
    api(tendersBase() + 'confirmations/' + pending.confirmationId + '/' + decision, {
      method: 'POST',
      body: { note: (state.decisionNote || '').trim() || null },
    }).then(function (result) {
      state.busy = false;
      if (result.ok) {
        state.decisionNote = '';
        return refreshSummary().then(function () { render(); });
      }
      state.error = result.status === 403 && !(result.body && result.body.error && result.body.error.code)
        ? 'Bu işlem için müdür yetkisi gerekir. Yetkili bir kullanıcıyla giriş yapın.'
        : describeHttpFailure(result.status, result.body);
      render();
    }).catch(function () {
      state.busy = false;
      setError('Bağlantı kurulamadı. Tekrar deneyin.');
    });
  }

  // V1-RMD-292: bills.discount is grant-class (BillingSplitApplication.cs's own comment on the endpoint) -
  // a role holding it outright applies at once (200, Status 'Applied'); a role that does not raises a grant
  // request through the exact same policy/delegation/manager-decision engine authorization-decisions.cs
  // already surfaces (202, Status 'Pending', never silently denied); the policy engine can also refuse it
  // outright (403, code GRANT_DENIED - client-side Turkish override below, since that endpoint's own message
  // is the literal English string "Discount request was denied.", outside this task's Owned surface to fix).
  function discountDraftBody() {
    return {
      CalculationType: state.discountCalcType,
      Value: Number(state.discountValueDraft),
      ReasonCode: state.discountReason,
      Notes: state.discountNoteDraft || null,
    };
  }

  var DISCOUNT_WAITING_NOTICE = 'İndirim talebiniz yönetici onayına gönderildi. Onaylanınca kendiliğinden uygulanır; isterseniz "Onay durumunu kontrol et" düğmesine de basabilirsiniz. O zamana kadar hesap değişmez.';
  var COMP_WAITING_NOTICE = 'İkram talebiniz yönetici onayına gönderildi. Onaylanınca kendiliğinden uygulanır; isterseniz "Onay durumunu kontrol et" düğmesine de basabilirsiniz. O zamana kadar hesap değişmez.';
  function discountAnswered(result, discountSignature) {
    state.discountBusy = false;
    // A definitive answer consumes the key; a request waiting for a manager keeps it, because resending the same
    // request is how the approval is picked up. A network failure keeps it for a retry too.
    // An answer to a form edited while the request was in flight describes a request the form no longer holds.
    var stale = JSON.stringify(discountDraftBody()) !== discountSignature;
    var answeredPending = result.ok && result.body && result.body.status === 'Pending';
    var waiting = answeredPending && !stale;
    if (result.status < 500 && !waiting) state.discountIdempotencyKey = null;
    if (result.status < 500) state.discountPending = waiting;
    if (stale && !result.ok) {
      render();
      return;
    }
    if (!result.ok) {
      var code = result.body && result.body.error && result.body.error.code;
      state.discountError = code === 'GRANT_DENIED'
        ? 'İndirim talebiniz reddedildi. Yetkili bir kullanıcı uygulayabilir.'
        : describeHttpFailure(result.status, result.body);
      render();
      return;
    }
    if (answeredPending && stale) {
      render();
      return;
    }
    if (waiting) {
      state.discountGrantId = result.body.grantId;
      state.discountNotice = DISCOUNT_WAITING_NOTICE;
      render();
      return;
    }
    if (!stale) {
      state.discountValueDraft = '';
      state.discountNoteDraft = '';
    }
    state.discountNotice = appliedNotice('discount', 'İndirim');
    // A discount lowers remainingAmount(): refresh the tender summary too and re-derive amountDraft from the new
    // ceiling the same way loadEverything() does on initial load.
    return refreshAdjustments().then(refreshSummary).then(function () {
      state.amountDraft = remainingAmount().toFixed(2);
      render();
    });
  }

  function submitDiscount() {
    var value = Number(state.discountValueDraft);
    if (!(value > 0)) {
      state.discountError = 'Tutar sıfırdan büyük olmalı.';
      render();
      return;
    }
    // An unintended 100 instead of 10 would close the whole bill with nothing collected: ask once before that.
    var takeOff = state.discountCalcType === 'Percentage' ? remainingAmount() * value / 100 : value;
    if (takeOff >= remainingAmount() - 0.004 && !state.discountConfirm && !state.discountPending) {
      state.discountConfirm = true;
      state.discountError = null;
      render();
      return;
    }
    state.discountConfirm = false;
    state.discountBusy = true;
    state.discountError = null;
    state.discountNotice = null;
    render();
    var discountBody = discountDraftBody();
    var discountSignature = JSON.stringify(discountBody);
    if (!state.discountIdempotencyKey || state.discountRequestSignature !== discountSignature) {
      state.discountIdempotencyKey = crypto.randomUUID();
      state.discountRequestSignature = discountSignature;
    }
    discountBody.IdempotencyKey = state.discountIdempotencyKey;
    api(billBase() + '/discount', { method: 'POST', body: discountBody }).then(function (result) {
      return discountAnswered(result, discountSignature);
    }).catch(function () {
      state.discountBusy = false;
      state.discountError = 'Bağlantı kurulamadı. Tekrar deneyin.';
      render();
    });
  }

  function compAnswered(result, compSignature) {
    state.compBusy = false;
    var waiting = result.ok && result.body && result.body.status === 'Pending';
    if (result.status < 500 && !waiting) state.compIdempotencyKey = null;
    state.compPending = waiting;
    if (!result.ok) {
      var code = result.body && result.body.error && result.body.error.code;
      state.compError = code === 'GRANT_DENIED' ? 'İkram talebiniz reddedildi. Yetkili bir kullanıcı uygulayabilir.'
        : code === 'DISCOUNT_EXCEEDS_PAYABLE' ? 'İkram tutarı hesabın kalan tutarını aşıyor.'
        : code === 'DISCOUNT_BELOW_COLLECTED' ? 'Bu ikram, hesaptan şimdiye kadar alınan tutarın altına iniyor; uygulanamaz.'
        : code === 'DISCOUNT_REASON_INVALID' ? 'İkram gerekçesi eksik ya da geçersiz.'
        : describeHttpFailure(result.status, result.body);
      render();
      return;
    }
    if (waiting) {
      state.compGrantId = result.body.grantId;
      state.compNotice = COMP_WAITING_NOTICE;
      render();
      return;
    }
    state.compAmountDraft = '';
    state.compNoteDraft = '';
    state.compNotice = appliedNotice('comp', 'İkram');
    return refreshAdjustments().then(refreshSummary).then(function () {
      state.amountDraft = remainingAmount().toFixed(2);
      render();
    }, function () {
      state.compNotice = 'İkram uygulandı, ancak güncel tutar alınamadı. Sayfayı yenileyin; tekrar göndermeyin.';
      render();
    });
  }

  // A comp goes through the same approval engine as a discount but under its own permission and limit: within the
  // limit a manager set for the cashier role it is applied at once (200), above it the request waits for a manager
  // (202) and is picked up by resending the identical request with the same key.
  function submitComp() {
    var amount = Number(state.compAmountDraft);
    if (!(amount > 0)) {
      state.compError = 'İkram tutarı sıfırdan büyük olmalı.';
      render();
      return;
    }
    if (amount > remainingAmount() + 0.004) {
      state.compError = 'İkram tutarı hesabın kalan tutarını aşamaz.';
      render();
      return;
    }
    if (amount >= remainingAmount() - 0.004 && !state.compConfirm && !state.compPending) {
      state.compConfirm = true;
      state.compError = null;
      render();
      return;
    }
    state.compConfirm = false;
    state.compBusy = true;
    state.compError = null;
    state.compNotice = null;
    render();
    var compBody = { Amount: amount, ReasonCode: state.compReason, Notes: state.compNoteDraft || null };
    var compSignature = JSON.stringify(compBody);
    if (!state.compIdempotencyKey || state.compRequestSignature !== compSignature) {
      state.compIdempotencyKey = crypto.randomUUID();
      state.compRequestSignature = compSignature;
    }
    compBody.IdempotencyKey = state.compIdempotencyKey;
    api(billBase() + '/comp', { method: 'POST', body: compBody }).then(function (result) {
      return compAnswered(result, compSignature);
    }, function () {
      state.compBusy = false;
      state.compError = 'Bağlantı kurulamadı. Tekrar deneyin.';
      render();
    });
  }

  // V1-RMD-292: bills.split is checked directly (RequireMutationAsync) - a voluntary tip is data entry of
  // money already handed over, never a discretionary decision a role might lack the authority for (see the
  // endpoint's own comment); no grant flow here, unlike the discount above.
  function submitTip() {
    var amount = Number(state.tipAmountDraft);
    if (!(amount > 0)) {
      state.tipError = 'Tutar sıfırdan büyük olmalı.';
      render();
      return;
    }
    state.tipBusy = true;
    state.tipError = null;
    render();
    var tipBody = { Amount: amount, Notes: state.tipNoteDraft || null };
    var tipSignature = JSON.stringify(tipBody);
    if (!state.tipIdempotencyKey || state.tipRequestSignature !== tipSignature) {
      state.tipIdempotencyKey = crypto.randomUUID();
      state.tipRequestSignature = tipSignature;
    }
    tipBody.IdempotencyKey = state.tipIdempotencyKey;
    api(billBase() + '/tip', { method: 'POST', body: tipBody }).then(function (result) {
      state.tipBusy = false;
      // V1-RMD-314: any real server response means this key has already been consumed/decided - only a
      // network failure (the catch below) keeps it for a retry.
      if (result.status < 500) state.tipIdempotencyKey = null;
      if (!result.ok) {
        // FORBIDDEN and FEATURE_DISABLED already carry a correct Turkish message from the server
        // (BillingSplitExceptionFilter's own Map) - no client-side override needed here, unlike discount's
        // GRANT_DENIED above.
        state.tipError = describeHttpFailure(result.status, result.body);
        render();
        return;
      }
      state.tipAmountDraft = '';
      state.tipNoteDraft = '';
      // V1-RMD-298: a tip now genuinely raises remainingAmount() (server-side ceiling fix) - same
      // refresh-summary-then-re-derive-amountDraft pattern as submitDiscount above.
      return refreshAdjustments().then(refreshSummary).then(function () {
        state.amountDraft = remainingAmount().toFixed(2);
        render();
      });
    }).catch(function () {
      state.tipBusy = false;
      state.tipError = 'Bağlantı kurulamadı. Tekrar deneyin.';
      render();
    });
  }

  // V1-RMD-443: the till's customer list (V1-RMD-442), filtered server-side by name or phone digits.
  function loadCustomers() {
    state.customersLoading = true;
    render();
    var query = state.customerSearch.trim() ? '?search=' + encodeURIComponent(state.customerSearch.trim()) : '';
    return api('/api/v1/terminals/' + state.terminalId + '/customers' + query).then(function (result) {
      state.customersLoading = false;
      if (!result.ok) {
        state.customers = [];
        state.error = describeHttpFailure(result.status, result.body);
      } else {
        state.customers = result.body;
        if (state.selectedCustomerId && !state.customers.some(function (c) { return c.customerId === state.selectedCustomerId; })) {
          state.selectedCustomerId = null;
        }
      }
      render();
    }).catch(function () {
      state.customersLoading = false;
      setError('Müşteri listesi okunamadı.');
    });
  }

  function selectedCustomer() {
    if (!state.customers || !state.selectedCustomerId) return null;
    return state.customers.filter(function (c) { return c.customerId === state.selectedCustomerId; })[0] || null;
  }

  // The key outlives a page reload (a lost response is retried after the cashier refreshes), but only for the
  // exact same bill state: the remaining amount is part of the context, so a request that did land (and
  // lowered it) never gets its key replayed onto a new payment.
  var TENDER_KEY_STORAGE = 'alkaros_tender_idempotency';
  var TENDER_KEY_MAX_AGE_MS = 10 * 60 * 1000;

  // state.tenderIdempotencyKey holds the {context, key, at} record; storage only carries it across a reload.
  function tenderKeyFor(context) {
    var stored = null;
    try { stored = JSON.parse(window.sessionStorage.getItem(TENDER_KEY_STORAGE)); } catch (err) { stored = null; }
    var now = Date.now();
    var record = [state.tenderIdempotencyKey, stored].filter(function (candidate) {
      return candidate && candidate.context === context && now - candidate.at < TENDER_KEY_MAX_AGE_MS;
    })[0] || { context: context, key: crypto.randomUUID(), at: now };
    try { window.sessionStorage.setItem(TENDER_KEY_STORAGE, JSON.stringify(record)); } catch (err) { /* unavailable: the in-memory record still covers a retry without a reload */ }
    return record;
  }

  function forgetTenderKey() {
    state.tenderIdempotencyKey = null;
    try { window.sessionStorage.removeItem(TENDER_KEY_STORAGE); } catch (err) { /* nothing stored */ }
  }

  function submitTender() {
    if (!state.selectedMethod) {
      setError('Ödeme yöntemini seçin.');
      return;
    }
    if (state.summaryStale) {
      setError('Hesap bilgisi güncellenemedi; yeni tahsilat eklemeden önce hesabı yeniden okuyun.');
      return;
    }
    var amount = Number(state.amountDraft);
    if (!(amount > 0)) {
      setError('Tutar sıfırdan büyük olmalı.');
      return;
    }
    if (amount > remainingAmount() + 0.004) {
      setError('Tutar kalan tutarı aşamaz.');
      return;
    }
    // Savunma amaçlı ikinci kontrol - düğme zaten bu durumda pasif, ama
    // programatik bir tıklama (ör. Enter tuşu) burada da engellenmeli.
    if (state.selectedMethod === 'Eft' && !state.eftConfirmed) {
      setError('Devam etmeden önce tutarı banka hesap hareketinde gördüğünüzü onaylayın.');
      return;
    }
    if (state.selectedMethod === 'Account' && !selectedCustomer()) {
      setError('Hesaba yazmak için bir müşteri seçin.');
      return;
    }
    if (state.selectedMethod === 'ExternalCard' && externalSlipProblem()) {
      setError(externalSlipProblem());
      return;
    }

    var tendered = Number(state.tenderedDraft);
    var hasTendered = state.selectedMethod === 'Cash' && String(state.tenderedDraft).trim() !== '' && tendered > 0;
    if (hasTendered && tendered < amount - 0.004) {
      setError('Alınan para tutardan az olamaz.');
      return;
    }

    setBusy(true);
    state.error = null;
    lastShownError = null;
    state.changeDue = null;
    state.drawerNotice = false;
    // V1-RMD-314: reuse the in-flight key across a retry of this exact attempt - see the field's own
    // doc comment. A brand-new key is minted only when none is pending.
    state.tenderIdempotencyKey = tenderKeyFor([
      state.billId, state.selectedMethod, amount.toFixed(2), hasTendered ? tendered.toFixed(2) : '',
      state.selectedMethod === 'Account' ? state.selectedCustomerId : '', state.noteDraft || '', remainingAmount().toFixed(2),
      state.selectedMethod === 'ExternalCard' ? state.externalSlipDraft.trim().toUpperCase() : '',
    ].join('|'));
    var idempotencyKey = state.tenderIdempotencyKey.key;

    var request = state.selectedMethod === 'Account'
      ? api(billBase() + '/account-charge', {
          method: 'POST',
          body: { CustomerId: state.selectedCustomerId, Amount: amount, IdempotencyKey: idempotencyKey },
        }).then(function (result) {
          if (!result.ok) return result;
          return { ok: true, status: result.status, body: { outcome: 'Approved', approvedAmount: result.body.approvedAmount } };
        })
      : state.selectedMethod === 'Cash'
      ? api('/api/v1/terminals/' + state.terminalId + '/cash-sessions/' + state.cashSessionId + '/cash-tender', {
          method: 'POST',
          body: { BillId: state.billId, AmountDue: amount, TenderedAmount: hasTendered ? tendered : amount, IdempotencyKey: idempotencyKey },
        }).then(function (result) {
          if (!result.ok) return result;
          return {
            ok: true, status: result.status,
            body: {
              outcome: 'Approved', approvedAmount: result.body.approvedAmount, changeAmount: result.body.changeAmount,
              drawerOpened: result.body.drawerOpened,
            },
          };
        })
      : state.selectedMethod === 'ExternalCard'
      ? api(tendersBase() + 'external-card', {
          method: 'POST',
          body: { Amount: amount, SlipNumber: state.externalSlipDraft.trim(), IdempotencyKey: idempotencyKey },
        })
      : api(tendersBase(), {
          method: 'POST',
          body: {
            Method: state.selectedMethod,
            Amount: amount,
            IdempotencyKey: idempotencyKey,
            Note: state.noteDraft || null,
          },
        });

    request.then(function (result) {
      state.busy = false;
      // V1-RMD-314: any real server response (success OR a definitive rejection) means this key has
      // already been consumed/decided - only a network failure (the catch below) keeps it for a retry.
      if (result.status < 500) forgetTenderKey();
      if (!result.ok) {
        state.error = describeHttpFailure(result.status, result.body);
        // A concurrently-created unresolved Payment (e.g. another tab, or
        // this exact lock having been dropped by a stale reload before this
        // fix) can reject a submit with TENDER_UNSETTLED_PAYMENT_EXISTS -
        // refresh so the real "manuel mutabakat gerekiyor" banner replaces
        // the generic error message instead of leaving the cashier with
        // only an ambiguous failure toast.
        var code = result.body && result.body.error && result.body.error.code;
        if (code === 'CARD_TERMINAL_NOT_CONFIGURED' || code === 'CARD_TERMINAL_CONFIGURED') return refreshSummary().then(render);
        if (code === 'TENDER_UNSETTLED_PAYMENT_EXISTS') {
          state.error = null;
          return refreshSummary().then(render);
        }
        render();
        return;
      }
      if (result.body && result.body.outcome === 'Declined') {
        // Ret para kaydı oluşturmaz; yeniden denemede yeni anahtar kullanılır.
        forgetTenderKey();
        state.error = 'Ödeme reddedildi. Başka bir yöntem deneyin.';
        render();
        return;
      }
      state.lastResult = result.body;
      state.changeDue = hasTendered && result.body && Number(result.body.changeAmount) > 0 ? Number(result.body.changeAmount) : null;
      state.drawerNotice = !!result.body && result.body.drawerOpened === false;
      state.tenderedDraft = '';
      state.noteDraft = '';
      state.externalSlipDraft = '';
      state.eftConfirmed = false;
      var payer = currentPayer();
      if (payer) {
        state.payerPending = { label: payer, before: state.summary.allocations.map(function (line) { return line.paymentId; }) };
        state.payerLabel = null;
      }
      if (state.splitLeft > 0) state.splitLeft -= 1;
      if (result.body.outcome === 'RequiresReconciliation') {
        // Bilinmeyen durum kilidi: bu satır onaylanana kadar bu sekmede
        // hesaba yeni bir tahsilat eklenemez - mükerrer tahsilat riskini
        // önler. Gerçek Token/Beko entegrasyonu (V13-HUG-001) gelene kadar
        // manuel mutabakat gerekiyor.
        state.locked = true;
        return refreshSummary().then(render);
      }
      return refreshSummary().then(function () {
        state.amountDraft = nextShare().toFixed(2);
        render();
      });
    }).catch(function () {
      state.busy = false;
      setError('Sunucuya ulaşılamadı. Tahsilat gerçekleşmiş olabilir; hesabı yenileyip kontrol edin.');
    });
  }

  // ---- rendering ---------------------------------------------------------

  // V1-RMD-362 (module-by-module UI audit, 2026-09-27): the same gap class V1-RMD-345 closed for
  // CustomerWeb and V1-RMD-361 closed for cash-session.js, missed on THIS page - #app is already
  // aria-live="polite" (index.html) so a screen reader hears the text, but nothing marked it as
  // specifically an error.
  function errorAlert() {
    if (!state.error) return '';
    return (
      '<div class="sp-alert sp-alert-danger" role="alert">' +
      '<span class="sp-alert-icon">!</span>' +
      '<div><div class="sp-alert-title">Hata</div>' +
      '<div class="sp-alert-body">' + escapeHtml(state.error) + '</div></div>' +
      '</div>'
    );
  }

  function renderMissingBill() {
    app.innerHTML =
      '<div class="sp-card sp-center-text">' +
      '<span class="sp-icon-circle danger">!</span>' +
      '<h1 class="sp-title">Hesap Bulunamadı</h1>' +
      '<p class="sp-subtitle">Hesap açılamadı. ' + QUEUE_BACK.reselect + '</p>' +
      '<a class="sp-btn sp-btn-primary" href="' + QUEUE_BACK.href + '">' + QUEUE_BACK.label + '</a>' +
      '</div>';
  }

  function renderLogin() {
    app.innerHTML =
      '<div class="sp-card">' +
      '<div>' +
      '<h1 class="sp-title">Kasa Girişi</h1>' +
      '<p class="sp-subtitle">Oturumunuz sona erdi. Devam etmek için tekrar giriş yapın.</p></div>' +
      errorAlert() +
      '<a class="sp-btn sp-btn-primary" href="/" style="display:inline-flex;align-items:center;justify-content:center;text-decoration:none;">Giriş ekranına dön</a>' +
      '</div>';
  }

  // Arrow keys inside a tablist/radiogroup: focus and select the next or previous enabled item, wrapping at the ends.
  function moveWithinGroup(event, role) {
    var step = { ArrowRight: 1, ArrowDown: 1, ArrowLeft: -1, ArrowUp: -1 }[event.key];
    var items = Array.prototype.slice.call(event.currentTarget.querySelectorAll('[role="' + role + '"]:not(:disabled)'));
    var index = items.indexOf(event.target);
    if (!step || index < 0 || event.altKey || event.ctrlKey || event.metaKey || event.shiftKey) return;
    event.preventDefault();
    var next = items[(index + step + items.length) % items.length];
    next.focus();
    next.click();
  }

  // V1-RMD-362: three mutually-exclusive buttons that pick ONE value (which the rest of the form's
  // behavior then depends on) had only a visual .is-active class - no ARIA grouping or state at
  // all, unlike Module 1/2's category/direction tabs (a genuinely different pattern: those are
  // VIEWS, this is a VALUE choice) - role="radiogroup"/"radio" + aria-checked is the correct
  // pattern for "exactly one of these applies" rather than role="tab".
  function renderMethodChips() {
    var terminalMissing = !!state.summary && state.summary.cardTerminalConfigured === false;
    var methods = ['Cash', 'BankCard', 'ExternalCard', 'Eft', 'Account'].filter(function (method) {
      return method === 'BankCard' ? !terminalMissing : method === 'ExternalCard' ? terminalMissing : true;
    });
    return (
      '<div class="sp-method-chips" role="radiogroup" aria-label="Ödeme yöntemi">' +
      methods.map(function (method) {
        var disabled = method === 'Cash' && state.cashState !== 'open';
        var active = state.selectedMethod === method;
        var reason = !disabled ? '' : state.cashState === 'closed' ? ' (kasa kapalı)' : state.cashState === 'notOwned' ? ' (kasa size ait değil)' : state.cashState === 'forbidden' ? ' (kasa izni yok)' : ' (kasa durumu bilinmiyor)';
        return (
          '<button type="button" class="sp-method-chip' + (active ? ' is-active' : '') + '" ' +
          'role="radio" aria-checked="' + active + '" ' +
          'data-method="' + method + '"' + (disabled ? ' disabled' : '') + '>' +
          escapeHtml(METHOD_LABELS[method]) + reason + '</button>'
        );
      }).join('') +
      '</div>' +
      (state.selectedMethod ? '' : '<p class="sp-hint" id="method-hint">Devam etmek için bir yöntem seçin.</p>')
    );
  }

  // V1-RMD-443: the customer picker for "Hesaba yaz". Radio semantics for the same reason as the method chips:
  // exactly one customer applies.
  function renderCustomerPicker() {
    var chosen = selectedCustomer();
    var list = state.customers === null || state.customersLoading
      ? '<div class="sp-alert-body" role="status">Müşteriler yükleniyor…</div>'
      : state.customers.length === 0
        ? '<div class="sp-alert-body" role="status">Eşleşen müşteri yok. Yeni müşteri Cari Hesaplar ekranından eklenir.</div>'
        : '<div class="sp-customer-list" role="radiogroup" aria-label="Müşteri">' +
          state.customers.map(function (c) {
            var active = c.customerId === state.selectedCustomerId;
            return (
              '<button type="button" class="sp-customer' + (active ? ' is-active' : '') + '" role="radio" aria-checked="' + active + '" ' +
              'data-customer-id="' + escapeHtml(c.customerId) + '">' +
              '<span class="sp-customer-name">' + escapeHtml(c.name) + (c.phoneMasked ? ' · ' + escapeHtml(c.phoneMasked) : '') + '</span>' +
              '<span class="sp-customer-meta">Borç ' + formatMoney(c.balance) + ' · Kullanılabilir ' + formatMoney(c.availableCredit) + '</span>' +
              '</button>'
            );
          }).join('') +
          '</div>';
    return (
      '<div class="sp-field"><span class="sp-field-label">Müşteri</span>' +
      '<div class="sp-row">' +
      '<input class="sp-input" type="search" id="customer-search" placeholder="Ad veya telefon" aria-label="Müşteri ara (ad veya telefon)" value="' +
      escapeHtml(state.customerSearch) + '">' +
      '<button class="sp-btn sp-btn-secondary" id="customer-search-submit" type="button">Ara</button>' +
      '</div>' + list +
      (chosen && chosen.creditLimit <= 0
        ? '<div class="sp-alert-body" id="credit-limit-note" role="status">Bu müşterinin kredi limiti 0; hesaba yazılamaz. Limiti yalnız yönetici belirleyebilir.</div>'
        : '') +
      '</div>'
    );
  }

  function renderAllocationLines() {
    var allocations = state.summary.allocations;
    if (allocations.length === 0) return '';
    return (
      '<div class="sp-field"><span class="sp-field-label">Uygulanan tahsilatlar</span>' +
      allocations.map(function (line) {
        return (
          '<div class="sp-line"><span class="sp-line-method">' + escapeHtml(METHOD_NAMES[line.method] || 'Tahsilat') + ' · ' + formatMoney(line.amount) +
          (state.payerByPayment[line.paymentId] ? ' · ' + escapeHtml(state.payerByPayment[line.paymentId]) : '') + '</span>' +
          '<span class="sp-line-status' + (line.paymentStatus === 'Approved' ? ' is-approved' : '') + '">' +
          escapeHtml(PAYMENT_STATUS_LABELS[line.paymentStatus] || 'Bilinmiyor') + '</span></div>'
        );
      }).join('') +
      '</div>'
    );
  }

  // V1-RMD-283: how a manager closes an unconfirmed card payment. "Not charged" needs one authorized person.
  // "Charged" moves money, so it needs TWO: one claims it with the slip number, a different one approves.
  function renderResolution() {
    var pending = state.summary.unsettledPayment && state.summary.unsettledPayment.pendingConfirmation;
    var disabled = state.busy ? ' disabled' : '';
    if (pending) {
      var mine = state.userId && pending.requestedBy === state.userId;
      return (
        '<div class="sp-field" id="pending-confirmation"><span class="sp-field-label">Onay bekliyor: fiş ' +
        escapeHtml(pending.slipNumber) + ' · ' + formatMoney(pending.amount) + '</span>' +
        (pending.mayDecide === false
          ? '<div class="sp-alert-body">Kart çekildi bildirimini siz yaptınız; ikinci bir yetkilinin onaylaması gerekir.</div>'
          : '<input class="sp-input" type="text" id="decision-note" maxlength="500" placeholder="Not (isteğe bağlı)" aria-label="Onay notu (isteğe bağlı)" value="' +
            escapeHtml(state.decisionNote) + '">' +
            '<button class="sp-btn sp-btn-primary" id="approve-confirmation" type="button"' + disabled + '>Onayla: kart çekildi</button>') +
        '<button class="sp-btn sp-btn-secondary" id="reject-confirmation" type="button"' + disabled + '>' +
        (mine || pending.mayDecide === false ? 'Bildirimi geri çek' : 'Reddet') + '</button></div>'
      );
    }
    return (
      '<div class="sp-field"><span class="sp-field-label">Yetkili müdür: kart çekildi mi? (fiş numarası ile, ikinci bir yetkili onaylar)</span>' +
      '<input class="sp-input" type="text" id="claim-slip" maxlength="32" placeholder="Fiş numarası" aria-label="Fiş numarası" value="' + escapeHtml(state.slipDraft) + '">' +
      '<button class="sp-btn sp-btn-secondary" id="claim-card-charged" type="button"' + disabled + '>Kart çekildi: onaya gönder</button></div>' +
      '<div class="sp-field"><span class="sp-field-label">Yetkili müdür: kart çekilmedi mi?</span>' +
      '<input class="sp-input" type="text" id="resolve-reason" maxlength="500" ' +
      'placeholder="Gerekçe (zorunlu)" aria-label="Kart çekilmedi gerekçesi (zorunlu)" value="' + escapeHtml(state.resolveReason) + '">' +
      '<button class="sp-btn sp-btn-secondary" id="resolve-not-charged" type="button"' + disabled + '>Kart çekilmedi olarak çöz</button></div>'
    );
  }

  // Only discounts and tips can be taken back; the server refuses the other kinds.
  var UNDOABLE_ADJUSTMENT_TYPES = ['Tip', 'DiscountPercentage', 'DiscountAmount'];

  function undoAdjustment(adjustmentId) {
    state.undoBusy = true;
    state.undoError = null;
    render();
    api(billBase() + '/adjustments/' + encodeURIComponent(adjustmentId) + '/undo', { method: 'POST' }).then(function (result) {
      var code = result.body && result.body.error && result.body.error.code;
      if (!result.ok) {
        if (result.status === 404) state.undoError = 'Bu kalem zaten kaldırılmış; liste yenilendi.';
        else state.undoError = describeHttpFailure(result.status, result.body);
      }
      // The undo itself is decided; a failed refresh afterwards must not read as a failed undo.
      return refreshAdjustments().then(refreshSummary).then(function () {
        if (result.ok) state.amountDraft = remainingAmount().toFixed(2);
      }).catch(function () {
        state.undoError = result.ok ? 'Geri alındı, ancak liste yenilenemedi. Sayfayı yenileyin.' : state.undoError;
      });
    }, function () {
      state.undoError = 'Bağlantı kurulamadı. Tekrar deneyin.';
    }).then(function () {
      state.undoBusy = false;
      render();
      var error = document.querySelector('[data-undo-error]');
      if (error) error.focus();
    });
  }

  function renderUndoError() {
    return state.undoError
      ? '<div class="sp-alert-body" role="alert" data-undo-error tabindex="-1" style="color:var(--color-danger)">' + escapeHtml(state.undoError) + '</div>'
      : '';
  }

  function renderAdjustmentList() {
    if (state.adjustmentItems.length === 0) return renderUndoError();
    var adjustedTotal = state.adjustmentSummary ? state.adjustmentSummary.adjustedPayableAmount : null;
    return (
      '<div class="sp-field"><span class="sp-field-label">Uygulanan indirim, bahşiş ve ücretler</span>' +
      state.adjustmentItems.map(function (item) {
        var isComp = !!COMP_REASON_LABELS[item.reason];
        var label = isComp ? 'İkram' : (ADJUSTMENT_TYPE_LABELS[item.adjustmentType] || item.adjustmentType);
        var sign = item.isDeduction ? '−' : '+';
        return (
          '<div class="sp-line"><span class="sp-line-method">' + escapeHtml(label) +
          (item.reason ? ' · ' + escapeHtml(COMP_REASON_LABELS[item.reason] || DISCOUNT_REASON_LABELS[item.reason] || item.reason) : '') + '</span>' +
          '<span class="sp-line-status is-approved">' + sign + formatMoney(item.amount) + '</span>' +
          (UNDOABLE_ADJUSTMENT_TYPES.indexOf(item.adjustmentType) !== -1
            ? '<button class="sp-btn sp-btn-secondary" type="button" data-undo-adjustment="' + escapeHtml(item.adjustmentId) + '"' +
              ' aria-label="' + escapeHtml(label + ' ' + formatMoney(item.amount) + ' geri al') + '"' +
              (state.undoBusy || state.busy || state.tipBusy || state.discountBusy || state.compBusy ? ' disabled' : '') + '>Geri al</button>'
            : '') +
          '</div>'
        );
      }).join('') +
      renderUndoError() +
      (adjustedTotal != null
        ? '<div class="sp-line"><span class="sp-line-method">Kaydedilen düzeltmelerle toplam</span>' +
          '<span class="sp-line-status is-approved">' + formatMoney(adjustedTotal) + '</span></div>'
        : '') +
      '</div>'
    );
  }

  // Percentage shortcuts only fill the form; the cashier still presses the send button, so every approval rule stays in force.
  function presetButtons(attribute, label, percents, disabled) {
    return '<div class="sp-row" role="group" aria-label="' + label + '">' + percents.map(function (percent) {
      return '<button class="sp-btn sp-btn-secondary" type="button" data-' + attribute + '="' + percent + '"' + disabled + '>%' + percent + '</button>';
    }).join('') + '</div>';
  }

  // The tip is a share of the bill without the tips already added to it.
  function tipBase() {
    var tips = state.adjustmentItems.reduce(function (sum, item) {
      return item.adjustmentType === 'Tip' && !item.isDeduction ? sum + Number(item.amount) : sum;
    }, 0);
    return Math.max(0, state.summary.payableAmount - tips);
  }

  function renderDiscountForm() {
    var disabled = state.discountBusy ? ' disabled' : '';
    return (
      '<div class="sp-field"><span class="sp-field-label">İndirim / düzeltme ekle</span>' +
      // V1-RMD-362: a bare .sp-alert-body with no role at all - a screen reader was never told a
      // discount attempt succeeded OR failed, only a sighted cashier watching the screen saw it.
      (state.discountNotice ? '<div class="sp-alert-body" id="discount-notice" role="status">' + escapeHtml(state.discountNotice) + '</div>' : '') +
      (state.discountError ? '<div class="sp-alert-body" role="alert" style="color:var(--color-danger)">' + escapeHtml(state.discountError) + '</div>' : '') +
      (state.discountConfirm
        ? '<div class="sp-alert-body" role="alert">Bu indirim hesabın kalan tutarının tamamını (' + escapeHtml(formatMoney(remainingAmount())) +
          ') kapatır; hesap tahsilat yapılmadan kapanır. Doğruysa "Evet, indirimi uygula" düğmesine basın.</div>'
        : '') +
      '<select class="sp-input" id="discount-reason" aria-label="İndirim gerekçesi">' +
      Object.keys(DISCOUNT_REASON_LABELS).map(function (code) {
        return '<option value="' + code + '"' + (state.discountReason === code ? ' selected' : '') + '>' +
          escapeHtml(DISCOUNT_REASON_LABELS[code]) + '</option>';
      }).join('') +
      '</select>' +
      presetButtons('discount-percent', 'İndirim yüzdesi', [5, 10, 20], disabled) +
      '<div class="sp-row">' +
      '<select class="sp-input" id="discount-calc-type" aria-label="İndirim hesaplama türü">' +
      '<option value="Percentage"' + (state.discountCalcType === 'Percentage' ? ' selected' : '') + '>Yüzde (%)</option>' +
      '<option value="FixedAmount"' + (state.discountCalcType === 'FixedAmount' ? ' selected' : '') + '>Tutar (₺)</option>' +
      '</select>' +
      '<input class="sp-input" type="number" step="0.01" min="0.01" id="discount-value" placeholder="Değer" aria-label="İndirim değeri" value="' +
      escapeHtml(state.discountValueDraft) + '">' +
      '</div>' +
      '<input class="sp-input" type="text" id="discount-note" maxlength="500" placeholder="Not (opsiyonel)" aria-label="İndirim notu (opsiyonel)" value="' +
      escapeHtml(state.discountNoteDraft) + '">' +
      '<button class="sp-btn sp-btn-secondary" id="submit-discount" type="button"' + disabled + '>' +
      (state.discountBusy ? 'Gönderiliyor…' : (state.discountPending ? 'Onay durumunu kontrol et' : (state.discountConfirm ? 'Evet, indirimi uygula' : 'İndirim uygula'))) + '</button>' +
      renderApproveHere('discount') +
      '</div>'
    );
  }

  function renderCompForm() {
    var disabled = state.compBusy ? ' disabled' : '';
    return (
      '<div class="sp-field"><span class="sp-field-label">İkram</span>' +
      (state.compNotice ? '<div class="sp-alert-body" role="status">' + escapeHtml(state.compNotice) + '</div>' : '') +
      (state.compError ? '<div class="sp-alert-body" role="alert" style="color:var(--color-danger)">' + escapeHtml(state.compError) + '</div>' : '') +
      (state.compConfirm
        ? '<div class="sp-alert-body" role="alert">Bu ikram hesabın kalan tutarının tamamını (' + escapeHtml(formatMoney(remainingAmount())) +
          ') kapatır; hesap tahsilat yapılmadan kapanır. Doğruysa "Evet, ikram et" düğmesine basın.</div>'
        : '') +
      '<select class="sp-input" id="comp-reason" aria-label="İkram gerekçesi"' + disabled + '>' +
      Object.keys(COMP_REASON_LABELS).map(function (code) {
        return '<option value="' + code + '"' + (state.compReason === code ? ' selected' : '') + '>' +
          escapeHtml(COMP_REASON_LABELS[code]) + '</option>';
      }).join('') +
      '</select>' +
      '<div class="sp-row">' +
      '<input class="sp-input" type="number" step="0.01" min="0.01" id="comp-amount" placeholder="Tutar" aria-label="İkram tutarı"' + disabled + ' value="' +
      escapeHtml(state.compAmountDraft) + '">' +
      '<button class="sp-btn sp-btn-secondary" id="comp-all" type="button"' + disabled + '>Kalanın tamamı</button>' +
      '</div>' +
      '<input class="sp-input" type="text" id="comp-note" maxlength="500" placeholder="Not (opsiyonel)" aria-label="İkram notu (opsiyonel)"' + disabled + ' value="' +
      escapeHtml(state.compNoteDraft) + '">' +
      '<button class="sp-btn sp-btn-secondary" id="submit-comp" type="button"' + disabled + '>' +
      (state.compBusy ? 'Gönderiliyor…' : (state.compPending ? 'Onay durumunu kontrol et' : (state.compConfirm ? 'Evet, ikram et' : 'İkram et'))) + '</button>' +
      renderApproveHere('comp') +
      '</div>'
    );
  }

  function renderTipForm() {
    var disabled = state.tipBusy ? ' disabled' : '';
    return (
      '<div class="sp-field"><span class="sp-field-label">Gönüllü bahşiş ekle</span>' +
      (state.tipError ? '<div class="sp-alert-body" role="alert" style="color:var(--color-danger)">' + escapeHtml(state.tipError) + '</div>' : '') +
      presetButtons('tip-percent', 'Bahşiş yüzdesi', [10, 15, 20], disabled) +
      '<div class="sp-row">' +
      '<input class="sp-input" type="number" step="0.01" min="0.01" id="tip-amount" placeholder="Tutar" aria-label="Bahşiş tutarı" value="' +
      escapeHtml(state.tipAmountDraft) + '">' +
      '<input class="sp-input" type="text" id="tip-note" maxlength="500" placeholder="Not (opsiyonel)" aria-label="Bahşiş notu (opsiyonel)" value="' +
      escapeHtml(state.tipNoteDraft) + '">' +
      '</div>' +
      '<button class="sp-btn sp-btn-secondary" id="submit-tip" type="button"' + disabled + '>' +
      (state.tipBusy ? 'Gönderiliyor…' : 'Bahşiş ekle') + '</button>' +
      '</div>'
    );
  }

  // ---- iptal ve iade -------------------------------------------------------

  var REFUND_STATUS_LABELS = {
    Requested: 'Onay bekliyor',
    AwaitingManualRefund: 'Elle iade bekliyor',
    Completed: 'Tamamlandı',
    Rejected: 'Reddedildi',
  };

  // A retry of the same refund after a lost response reuses its key, so the server returns the stored request
  // instead of paying out twice; the key is dropped once the server answered.
  function requestRefundCall(body) {
    var signature = JSON.stringify(body);
    if (!state.refundRequestKey || state.refundRequestSignature !== signature) {
      state.refundRequestKey = crypto.randomUUID();
      state.refundRequestSignature = signature;
    }
    return api(billBase() + '/refund-requests', {
      method: 'POST', body: body, headers: { 'X-Idempotency-Key': state.refundRequestKey },
    });
  }

  function refundsBase() {
    return '/api/v1/terminals/' + state.terminalId + '/billing/refund-requests';
  }

  // The remaining shift allowance is a convenience: when it cannot be read it is simply not shown.
  function loadRefundAllowance() {
    return api('/api/v1/terminals/' + state.terminalId + '/billing/refund-allowance').then(function (result) {
      state.refundAllowance = result.ok && result.body && result.body.hasOpenSession ? result.body : null;
      render();
    }).catch(function () {
      state.refundAllowance = null;
    });
  }

  // Item lines come from the receipt summary; without them only whole-payment refunds are offered.
  function loadBillItems() {
    return api(billBase() + '/receipt').then(function (result) {
      state.billItems = result.ok && result.body && Array.isArray(result.body.items) ? result.body.items : [];
      state.billTable = result.ok && result.body && result.body.tableNumber ? result.body.tableNumber : null;
      document.querySelector('.sp-back').setAttribute('href', state.billTable ? '/tables' : '/');
      state.billRead = !!result.ok;
      state.billStatus = result.ok && result.body ? result.body.status : null;
      render();
    }).catch(function () {
      state.billItems = [];
      state.billTable = null;
      state.billRead = false;
      state.billStatus = null;
    });
  }

  function loadRefundRequests() {
    loadRefundAllowance();
    loadBillItems();
    return api(refundsBase()).then(function (result) {
      // Yetkisi olmayan kullanıcı için liste sessizce boş kalır; işlemler zaten sunucuda 403 ile reddedilir.
      state.refundListFailed = !result.ok && result.status !== 403;
      state.refundListRead = result.ok;
      state.refundRequests = result.ok && Array.isArray(result.body)
        ? result.body.filter(function (row) { return row.billId === state.billId; })
        : [];
      render();
    }).catch(function () {
      state.refundListFailed = true;
      state.refundListRead = false;
      state.refundRequests = [];
      render();
    });
  }

  // What the completed refund requests of this bill took back, from one payment or from the whole bill.
  function completedRefundTotal(paymentId) {
    return (state.refundRequests || []).reduce(function (sum, row) {
      return row.status === 'Completed' && typeof row.amount === 'number' && (!paymentId || row.paymentId === paymentId) ? sum + row.amount : sum;
    }, 0);
  }

  function openRefundFor(paymentId) {
    return (state.refundRequests || []).some(function (row) {
      return row.paymentId === paymentId && (row.status === 'Requested' || row.status === 'AwaitingManualRefund');
    });
  }

  var REASON_PRESETS = [
    'Müşteri vazgeçti', 'Yanlış sipariş', 'Mutfak hatası', 'Ürün sorunlu', 'İkram', 'Yanlış tutar girildi',
  ];
  var REASON_OTHER = 'Diğer';

  // Hazır gerekçe listesi; "Diğer" seçilirse serbest metin alanı açılır.
  // key: cancel | refund:<paymentId> | note:<requestId>
  function reasonValue(key) {
    if (key === 'cancel') return state.cancelReason;
    if (key === 'items') return state.itemReason;
    if (key.indexOf('refund:') === 0) return state.refundReasons[key.slice(7)] || '';
    return state.refundNotes[key.slice(5)] || '';
  }

  function setReasonValue(key, value) {
    if (key === 'cancel') state.cancelReason = value;
    else if (key === 'items') state.itemReason = value;
    else if (key.indexOf('refund:') === 0) state.refundReasons[key.slice(7)] = value;
    else state.refundNotes[key.slice(5)] = value;
  }

  function renderReasonField(key, label) {
    var choice = state.reasonChoices[key] || '';
    var textAttr = key === 'cancel' ? 'id="cancel-reason"'
      : key === 'items' ? 'data-item-reason="1"'
      : key.indexOf('refund:') === 0 ? 'data-refund-reason="' + escapeHtml(key.slice(7)) + '"'
      : 'data-refund-note="' + escapeHtml(key.slice(5)) + '"';
    var options = '<option value="">Gerekçe seçin</option>' +
      REASON_PRESETS.concat([REASON_OTHER]).map(function (name) {
        return '<option value="' + escapeHtml(name) + '"' + (choice === name ? ' selected' : '') + '>' + escapeHtml(name) + '</option>';
      }).join('');
    return (
      '<label class="sp-field"><span class="sp-field-label">' + escapeHtml(label) + '</span>' +
      '<select class="sp-input" data-reason-select="' + escapeHtml(key) + '" aria-label="' + escapeHtml(label) + '"' +
      (state.refundBusy ? ' disabled' : '') + '>' + options + '</select></label>' +
      (choice === REASON_OTHER
        ? '<label class="sp-field"><span class="sp-field-label">Gerekçeyi yazın</span>' +
          '<input class="sp-input" type="text" maxlength="500" ' + textAttr + ' aria-label="Gerekçeyi yazın" value="' + escapeHtml(reasonValue(key)) + '"></label>'
        : '')
    );
  }

  function onReasonChange(event) {
    var el = event.target;
    if (el.getAttribute && el.getAttribute('data-cancel-order') !== null) {
      state.cancelOrder = el.checked;
      state.confirmKey = null;
      render();
      return;
    }
    if (el.getAttribute && el.getAttribute('data-item-payment') !== null) {
      state.itemPayment = el.value;
      render();
      return;
    }
    if (el.getAttribute && el.getAttribute('data-item-stock') !== null) {
      state.itemStock = el.value;
      render();
      return;
    }
    var key = el.getAttribute && el.getAttribute('data-reason-select');
    if (!key) return;
    state.reasonChoices[key] = el.value;
    setReasonValue(key, el.value === REASON_OTHER ? '' : el.value);
    state.confirmKey = null;
    render();
  }

  // Yıkıcı eylemler iki adımlı: ilk dokunuş "Emin misiniz?" gösterir, ikincisi çalıştırır.
  function confirmButtons(action, id, label, confirmLabel, disabledAttr, variant, amount) {
    var key = action + ':' + id;
    var named = confirmLabel + ' · ' + [billPlace() ? escapeHtml(billPlace()) : '', formatMoney(amount)].filter(Boolean).join(' · ');
    var attrs = ' data-refund-action="' + action + '"' + (id ? ' data-request-id="' + id + '"' : '');
    if (state.confirmKey === key) {
      return (
        '<span class="sp-alert-body" role="alert">Emin misiniz? Bu işlem geri alınamaz.</span>' +
        '<button class="sp-btn sp-btn-danger" type="button"' + attrs + disabledAttr + '>' + named + '</button>' +
        '<button class="sp-btn sp-btn-secondary" type="button" data-refund-action="dismiss">Vazgeç</button>'
      );
    }
    return '<button class="sp-btn ' + variant + '" type="button"' + attrs + disabledAttr + '>' + label + '</button>';
  }

  function renderCancelSection() {
    if (state.summary.allocations.length > 0 || state.locked) return '';
    var disabled = state.refundBusy ? ' disabled' : '';
    return (
      '<div class="sp-field" id="cancel-section"><span class="sp-field-label">Hesabı iptal et</span>' +
      renderReasonField('cancel', 'İptal gerekçesi') +
      '<label class="sp-check"><input type="checkbox" id="cancel-order" data-cancel-order' + (state.cancelOrder ? ' checked' : '') + (state.refundBusy ? ' disabled' : '') + '>' +
      '<span><strong>Siparişi de iptal et</strong><small>İşaretlerseniz sipariş de iptal edilir ve geri alınamaz. Hazırlanmış kalemler fire sayılır, hazırlanmamışların stoğu geri gelir, masa boşalır. İşaretlemezseniz yalnız hesap iptal edilir; sipariş masada kalır, yeniden hesap açabilirsiniz.</small></span></label>' +
      '<p class="sp-hint" id="cancel-hint" role="status"' + (state.cancelReason.trim() ? ' hidden' : '') + '>Hesabı iptal etmek için bir gerekçe seçin ya da yazın.</p>' +
      confirmButtons('cancel', '', 'Hesabı iptal et', (state.cancelOrder ? 'Evet, hesabı ve siparişi iptal et' : 'Evet, hesabı iptal et'), (state.cancelReason.trim() ? '' : ' aria-describedby="cancel-hint" disabled') + (disabled ? ' disabled' : ''), 'sp-btn-destructive', state.summary.payableAmount) +
      '</div>'
    );
  }

  function parseQuantity(value) {
    var text = String(value || '').trim().replace(',', '.');
    if (!text) return null;
    var parsed = Number(text);
    return isFinite(parsed) && parsed >= 0 ? parsed : NaN;
  }

  function itemLeft(item) {
    return item.quantity - (item.refundedQuantity || 0);
  }

  // Names a payment for the refund screen: method and amount, plus its order among the same method's payments
  // (the server lists them by payment time) so two equal cash payments stay distinguishable.
  function paymentLabel(line, fallbackName) {
    var same = state.summary.allocations.filter(function (other) { return other.method === line.method; });
    var name = METHOD_NAMES[line.method] || fallbackName;
    return (name ? name + ' · ' : '') + formatMoney(line.amount) + (same.length > 1 ? ' · ' + (same.indexOf(line) + 1) + '. ödeme' : '');
  }

  function itemPayments() {
    return state.summary.allocations.filter(function (line) {
      return (line.paymentStatus === 'Approved' || line.paymentStatus === 'PartiallyRefunded') && !openRefundFor(line.paymentId);
    });
  }

  // With a single payment to take the refund from there is nothing to choose: it is selected for the cashier.
  function selectedItemPayment() {
    var payments = itemPayments();
    var picked = payments.filter(function (line) { return line.paymentId === state.itemPayment; })[0];
    return picked ? picked.paymentId : (payments.length === 1 ? payments[0].paymentId : '');
  }

  function refundableItems() {
    if (state.refundListFailed || itemPayments().length === 0) return [];
    return state.billItems.filter(function (item) { return itemLeft(item) > 0; });
  }

  // Selected lines, or null when any typed quantity is not a number within what is left.
  function chosenItems() {
    var chosen = [];
    var valid = true;
    refundableItems().forEach(function (item) {
      var quantity = parseQuantity(state.itemQty[item.billItemId]);
      if (quantity === null || quantity === 0) return;
      if (isNaN(quantity) || quantity > itemLeft(item)) {
        valid = false;
        return;
      }
      chosen.push({ billItemId: item.billItemId, quantity: quantity, restoreStock: state.itemStock === 'yes' });
    });
    return valid ? chosen : null;
  }

  function itemsReady() {
    var chosen = chosenItems();
    return !!chosen && chosen.length > 0 && !!selectedItemPayment() && !!state.itemStock && !!state.itemReason.trim();
  }

  function itemsMissingText() {
    var chosen = chosenItems();
    if (!chosen) return 'Ürün adedini sayı olarak, kalan adedi aşmayacak şekilde yazın.';
    if (chosen.length === 0) return 'İade edilecek ürünün adedini yazın.';
    if (!selectedItemPayment()) return 'İadenin düşeceği ödemeyi seçin.';
    if (!state.itemStock) return 'Ürünlerin stoğa dönüp dönmeyeceğini seçin.';
    return 'İade gerekçesini seçin ya da yazın.';
  }

  function renderItemRefund() {
    var items = refundableItems();
    if (items.length === 0) return '';
    var disabled = state.refundBusy ? ' disabled' : '';
    var quantities = items.map(function (item) {
      return (
        '<label class="sp-field"><span class="sp-field-label">' + escapeHtml(item.name) + ' · kalan ' + itemLeft(item) +
        ' · iade adedi</span>' +
        '<input class="sp-input" type="text" inputmode="decimal" data-item-qty="' + escapeHtml(item.billItemId) + '" value="' +
        escapeHtml(state.itemQty[item.billItemId] || '') + '"' + disabled + '></label>'
      );
    }).join('');
    var paymentOptions = '<option value="">Ödeme seçin</option>' + itemPayments().map(function (line) {
      return '<option value="' + escapeHtml(line.paymentId) + '"' + (selectedItemPayment() === line.paymentId ? ' selected' : '') + '>' +
        escapeHtml(paymentLabel(line, 'Ödeme')) + '</option>';
    }).join('');
    var stockOptions =
      '<option value="">Seçin</option>' +
      '<option value="yes"' + (state.itemStock === 'yes' ? ' selected' : '') + '>Evet, stoğa geri dönsün</option>' +
      '<option value="no"' + (state.itemStock === 'no' ? ' selected' : '') + '>Hayır, stoğa dönmesin</option>';
    return (
      '<div class="sp-field" id="item-refund"><span class="sp-field-label">Ürün bazlı iade</span>' + quantities +
      '<label class="sp-field"><span class="sp-field-label">İadenin düşeceği ödeme</span>' +
      '<select class="sp-input" data-item-payment="1" aria-label="İadenin düşeceği ödeme"' + disabled + '>' + paymentOptions + '</select></label>' +
      '<label class="sp-field"><span class="sp-field-label">Stoğa geri dönüş</span>' +
      '<select class="sp-input" data-item-stock="1" aria-label="Stoğa geri dönüş"' + disabled + '>' + stockOptions + '</select></label>' +
      renderReasonField('items', 'İade gerekçesi') +
      '<button class="sp-btn sp-btn-destructive" type="button" data-refund-action="request-items" data-disabled-reason=""' +
      (state.refundBusy || !itemsReady() ? ' disabled' : '') + '>Seçilen ürünleri iade et</button></div>'
    );
  }

  // Without a readable list (a caller who may not see refunds gets none) the remainder is unknown and is not named.
  function refundLabel(line) {
    return paymentLabel(line, '') + (line.paymentStatus === 'PartiallyRefunded' && state.refundListRead ? ' · kalan ' + formatMoney(line.amount - completedRefundTotal(line.paymentId)) : '');
  }

  function renderRefundLines() {
    var lines = state.summary.allocations.filter(function (line) {
      return (line.paymentStatus === 'Approved' || line.paymentStatus === 'PartiallyRefunded') && !openRefundFor(line.paymentId);
    });
    if (lines.length === 0) return '';
    if (state.refundListFailed) {
      return '<div class="sp-alert-body" role="status">İade istekleri okunamadı. İade istemeden önce sayfayı yenileyin.</div>';
    }
    var disabled = state.refundBusy ? ' disabled' : '';
    return (
      '<div class="sp-field"><span class="sp-field-label">İade iste</span>' +
      lines.map(function (line) {
        var id = escapeHtml(line.paymentId);
        return (
          '<div class="sp-line"><span class="sp-line-method">' + escapeHtml(refundLabel(line)) + '</span>' +
          renderReasonField('refund:' + line.paymentId, 'İade gerekçesi (' + refundLabel(line) + ')') +
          '<button class="sp-btn sp-btn-destructive" type="button" data-refund-action="request" data-payment-id="' + id + '"' +
          ' data-disabled-reason="İade istemek için bir gerekçe seçin ya da yazın."' +
          (disabled || (String(state.refundReasons[line.paymentId] || '').trim() ? '' : ' disabled')) + '>İade iste</button></div>'
        );
      }).join('') +
      '</div>'
    );
  }

  // Yalnız payments.refund.approve yetkisi olan kullanıcı, onaylanmış ama tamamlanmamış iadeyi iptal edebilir.
  function renderCancelApproved(row, id, disabled) {
    if (!state.canApproveRefund) return '';
    if (row.mayDecide === false) return '<span class="sp-alert-body">Başka bir yetkili onaylamalı.</span>';
    return (
      '<span class="sp-alert-body">Fiş ya da havale gerçekten yapılmadıysa iptal edin; yapıldıysa iadeyi tamamlayın.</span>' +
      renderReasonField('note:' + row.requestId, 'İade iptal gerekçesi') +
      confirmButtons(
        'cancel-approved', id, 'Onaylı iadeyi iptal et', 'Evet, onaylı iadeyi iptal et',
        ' data-disabled-reason="İptal etmek için gerekçeyi seçin ya da yazın."' +
        (disabled || (String(state.refundNotes[row.requestId] || '').trim() ? '' : ' disabled')), 'sp-btn-destructive', row.amount)
    );
  }

  function renderRefundApproveHere(requestId) {
    var mine = state.refundApprover.id === requestId ? state.refundApprover : { name: '', error: null, busy: false };
    var disabled = mine.busy || state.refundBusy ? ' disabled' : '';
    var id = escapeHtml(requestId);
    return (
      '<div class="sp-field"><span class="sp-field-label">İade onayı · Yönetici burada onaylasın</span>' +
      (mine.error ? '<div class="sp-alert-body" role="alert" style="color:var(--color-danger)">' + escapeHtml(mine.error) + '</div>' : '') +
      '<input class="sp-input" type="text" data-approver-name="' + id + '" id="refund-approver-name-' + id + '" autocomplete="off" maxlength="64"' +
      ' placeholder="Yönetici kullanıcı adı" aria-label="Yönetici kullanıcı adı (iade onayı)"' + disabled + ' value="' + escapeHtml(mine.name) + '">' +
      '<input class="sp-input" type="password" id="refund-approver-secret-' + id + '" autocomplete="off" maxlength="256"' +
      ' placeholder="Yönetici şifresi" aria-label="Yönetici şifresi (iade onayı)"' + disabled + '>' +
      '<button class="sp-btn sp-btn-secondary" type="button" data-refund-action="approve-here" data-request-id="' + id + '"' + disabled + '>' +
      (mine.busy ? 'Onaylanıyor…' : 'Yönetici onayı ver') + '</button></div>'
    );
  }

  // The manager's password is read from the field when the button is pressed and is never kept in state.
  function approveRefundHere(requestId) {
    var name = document.getElementById('refund-approver-name-' + requestId).value.trim();
    var secret = document.getElementById('refund-approver-secret-' + requestId).value;
    if (!name || !secret) {
      state.refundApprover = { id: requestId, name: name, error: 'Yönetici adı ve şifresini girin.', busy: false };
      render();
      return;
    }
    state.refundApprover = { id: requestId, name: name, error: null, busy: true };
    render();
    api(refundsBase() + '/' + requestId + '/approve', {
      method: 'POST', body: { ManagerUsername: name, ManagerPassword: secret },
    }).then(function (result) {
      if (!result.ok) {
        state.refundApprover = { id: requestId, name: name, error: describeHttpFailure(result.status, result.body), busy: false };
        render();
        if (result.status === 409) loadEverything();
        return;
      }
      state.refundApprover = { id: null, name: '', error: null, busy: false };
      if (result.body && result.body.billCancelled) {
        showRefundDone(result.body);
        return;
      }
      state.refundNotice = 'İade isteği onaylandı.';
      loadEverything();
    }).catch(function () {
      state.refundApprover = { id: requestId, name: name, error: 'Bağlantı kesildi. Onay gitmiş olabilir; iade isteklerini kontrol edin.', busy: false };
      render();
    });
  }

  function renderRefundRequests() {
    var rows = state.refundRequests || [];
    if (rows.length === 0) return '';
    var disabled = state.refundBusy ? ' disabled' : '';
    return (
      '<div class="sp-field"><span class="sp-field-label">İade istekleri</span>' +
      rows.map(function (row) {
        var id = escapeHtml(row.requestId);
        var actions = '';
        if (row.status === 'Requested' && row.mayDecide === false) {
          actions = '<span class="sp-alert-body">Başka bir yetkili onaylamalı.</span>' + renderRefundApproveHere(row.requestId);
        } else if (row.status === 'Requested') {
          actions =
            renderReasonField('note:' + row.requestId, 'Ret gerekçesi') +
            confirmButtons('approve', id, 'Onayla', 'Evet, iadeyi onayla', disabled, 'sp-btn-primary', row.amount) +
            '<button class="sp-btn sp-btn-secondary" type="button" data-refund-action="reject" data-request-id="' + id + '"' +
            ' data-disabled-reason="Reddetmek için ret gerekçesini seçin ya da yazın."' +
            (disabled || (String(state.refundNotes[row.requestId] || '').trim() ? '' : ' disabled')) + '>Reddet</button>';
        } else if (row.status === 'AwaitingManualRefund' && row.method === 'Eft') {
          actions =
            '<span class="sp-alert-body">Havale / EFT iadesi için fiş numarası gerekmez; parayı gönderince onaylayın.</span>' +
            '<button class="sp-btn sp-btn-primary" type="button" data-refund-action="complete" data-request-id="' + id + '"' +
            disabled + '>Havale gönderildi</button>' + renderCancelApproved(row, id, disabled);
        } else if (row.status === 'AwaitingManualRefund') {
          actions =
            (row.method === 'ExternalCard' ? '<span class="sp-alert-body">Kart iadesi banka POS cihazında yapılır; çıkan iade fişinin numarasını yazın.</span>' : '') +
            '<label class="sp-field"><span class="sp-field-label">İade fiş numarası</span>' +
            '<input class="sp-input" type="text" maxlength="50" data-refund-slip="' + id + '" aria-label="İade fiş numarası" ' +
            'value="' + escapeHtml(state.refundSlips[row.requestId] || '') + '"></label>' +
            '<button class="sp-btn sp-btn-primary" type="button" data-refund-action="complete" data-request-id="' + id + '"' +
            ' data-disabled-reason="İadeyi tamamlamak için fiş numarasını yazın."' +
            (disabled || (String(state.refundSlips[row.requestId] || '').trim() ? '' : ' disabled')) + '>İadeyi tamamla</button>' +
            renderCancelApproved(row, id, disabled);
        }
        return (
          '<div class="sp-line"><span class="sp-line-method">' + formatMoney(row.amount) + ' · ' +
          escapeHtml(METHOD_NAMES[row.method] || 'Bilinmiyor') + '</span>' +
          '<span class="sp-line-status">' + escapeHtml(REFUND_STATUS_LABELS[row.status] || 'Bilinmiyor') + '</span>' +
          (row.selfApproved ? '<span class="sp-line-status">Kendi onayı</span>' : '') +
          '<span class="sp-alert-body">' + escapeHtml(row.reason) + '</span>' + actions + '</div>'
        );
      }).join('') +
      '</div>'
    );
  }

  function renderAllowanceLine() {
    var shift = state.refundAllowance;
    if (!shift || !(shift.allowance > 0)) return '';
    return '<div class="sp-alert-body" id="refund-allowance">Kalan vardiya iade bütçeniz: <strong>' +
      escapeHtml(formatMoney(shift.remaining)) + '</strong></div>';
  }

  function renderRefundSection(includeCancel) {
    return (
      (state.refundError
        ? '<div class="sp-alert sp-alert-danger" role="alert"><span class="sp-alert-icon">!</span>' +
          '<div><div class="sp-alert-title">Hata</div><div class="sp-alert-body">' + escapeHtml(state.refundError) + '</div></div></div>'
        : '') +
      (state.refundNotice
        ? '<div class="sp-alert-body" role="status">' + escapeHtml(state.refundNotice) + '</div>'
        : '') +
      renderAllowanceLine() +
      renderRefundLines() + renderItemRefund() + renderRefundRequests() + (includeCancel ? renderCancelSection() : '')
    );
  }

  function refundAction(action, element) {
    var requestId = element.getAttribute('data-request-id');
    if (action === 'reload') {
      state.error = null;
      state.phase = 'checking';
      render();
      loadEverything();
      return;
    }
    if (action === 'approve-here') {
      approveRefundHere(requestId);
      return;
    }
    if (action === 'dismiss') {
      state.confirmKey = null;
      render();
      return;
    }
    if (action === 'cancel' || action === 'approve' || action === 'cancel-approved') {
      var key = action + ':' + (requestId || '');
      if (state.confirmKey !== key) {
        state.confirmKey = key;
        render();
        return;
      }
    }
    state.confirmKey = null;
    var call;
    if (action === 'cancel') {
      call = api(billBase() + '/cancel', { method: 'POST', body: state.cancelOrder ? { reason: state.cancelReason, cancelOrder: true } : { reason: state.cancelReason } });
    } else if (action === 'request') {
      var paymentId = element.getAttribute('data-payment-id');
      call = requestRefundCall({ paymentId: paymentId, reason: state.refundReasons[paymentId] || '' });
    } else if (action === 'request-items') {
      call = requestRefundCall({ paymentId: selectedItemPayment(), reason: state.itemReason, items: chosenItems() || [] });
    } else if (action === 'approve') {
      call = api(refundsBase() + '/' + requestId + '/approve', { method: 'POST' });
    } else if (action === 'reject' || action === 'cancel-approved') {
      call = api(refundsBase() + '/' + requestId + '/reject', {
        method: 'POST', body: { note: state.refundNotes[requestId] || '' },
      });
    } else {
      var completing = (state.refundRequests || []).filter(function (row) { return row.requestId === requestId; })[0];
      call = api(refundsBase() + '/' + requestId + '/complete', {
        method: 'POST',
        body: { slipNumber: completing && completing.method === 'Eft' ? null : (state.refundSlips[requestId] || ''), note: null },
      });
    }
    state.refundBusy = true;
    state.refundError = null;
    state.refundNotice = null;
    render();
    call.then(function (result) {
      state.refundBusy = false;
      if (result.ok) state.refundRequestKey = null;
      if (result.ok && action === 'approve') {
        delete state.refundNotes[requestId];
        delete state.reasonChoices['note:' + requestId];
      }
      if (!result.ok) {
        state.refundError = describeHttpFailure(result.status, result.body);
        render();
        if (result.status === 409) loadEverything();
        return;
      }
      if (action !== 'cancel' && result.body && result.body.billCancelled) {
        showRefundDone(result.body);
        return;
      }
      if (action === 'cancel') {
        state.orderCancelled = !!(result.body && result.body.orderCancelled);
        state.phase = 'cancelled';
        render();
        return;
      }
      var asksRefund = action === 'request' || action === 'request-items';
      var fromAllowance = asksRefund && result.body && result.body.approvedFromAllowance;
      state.refundNotice = fromAllowance
        ? (result.body.status === 'Completed'
          ? 'İade vardiya bütçenizden tamamlandı.'
          : result.body.method === 'Eft'
            ? 'İade vardiya bütçenizden ayrıldı; havaleyi gönderince onaylayarak tamamlayın.'
            : 'İade vardiya bütçenizden ayrıldı; fiş numarasını girerek tamamlayın.')
        : asksRefund ? 'İade isteği gönderildi; onay bekliyor.'
        : action === 'reject' ? 'İade isteği reddedildi.'
        : action === 'cancel-approved' ? 'Onaylı iade iptal edildi; para iade edilmedi. Hesap yeniden kapatılabilir.'
        : action === 'approve' ? 'İade isteği onaylandı.' : 'İade tamamlandı.';
      if (action === 'request-items') {
        if (result.body && result.body.amount != null) {
          state.refundNotice += ' İade tutarı: ' + formatMoney(result.body.amount);
        }
        state.itemQty = {};
        state.itemPayment = '';
        state.itemStock = '';
        state.itemReason = '';
        delete state.reasonChoices.items;
      }
      loadEverything();
    }).catch(function () {
      state.refundBusy = false;
      state.refundError = 'Sunucuya ulaşılamadı.';
      render();
    });
  }

  function onRefundClick(event) {
    var printButton = event.target.closest ? event.target.closest('[data-receipt-action="print"]') : null;
    if (printButton) {
      if (printButton.disabled || state.resetBusy) return;
      // The first print of a bill is the original and every later one says KOPYA, so the cashier confirms before one is used up.
      if (!state.receiptConfirm) {
        state.receiptConfirm = true;
        state.receiptError = null;
        render();
        return;
      }
      state.receiptConfirm = false;
      printReceipt();
      return;
    }
    if (event.target.closest && event.target.closest('[data-receipt-action="reset"]')) {
      resetOriginalReceipt();
      return;
    }
    if (event.target.closest && event.target.closest('[data-receipt-action="cancel"]')) {
      state.receiptConfirm = false;
      render();
      return;
    }
    var element = event.target.closest ? event.target.closest('[data-refund-action]') : null;
    if (element && !element.disabled) refundAction(element.getAttribute('data-refund-action'), element);
  }

  // Under every button that is off for a missing entry, one sentence names what is missing.
  var reasonHintCount = 0;
  function syncDisabledReasons() {
    app.querySelectorAll('[data-disabled-reason]').forEach(function (button) {
      var next = button.nextElementSibling;
      var hint = next && next.hasAttribute('data-reason-hint') ? next : null;
      var text = button.disabled && !state.refundBusy
        ? (button.getAttribute('data-refund-action') === 'request-items' ? itemsMissingText() : button.getAttribute('data-disabled-reason'))
        : '';
      if (!text) {
        if (hint) hint.remove();
        button.removeAttribute('aria-describedby');
        return;
      }
      if (!hint) {
        hint = document.createElement('p');
        hint.className = 'sp-hint';
        hint.setAttribute('data-reason-hint', '');
        hint.setAttribute('role', 'status');
        hint.id = 'reason-hint-' + (reasonHintCount += 1);
        button.after(hint);
      }
      hint.textContent = text;
      button.setAttribute('aria-describedby', hint.id);
    });
  }

  function toggleItemsButton() {
    var button = app.querySelector('[data-refund-action="request-items"]');
    if (button) button.disabled = state.refundBusy || !itemsReady();
    syncDisabledReasons();
  }

  function onRefundInput(event) {
    var el = event.target;
    var filled = !!String(el.value || '').trim();
    if (el.id === 'reset-approver-name') {
      state.resetApproverName = el.value;
      return;
    }
    if (el.id === 'reset-reason') {
      state.resetReason = el.value;
      return;
    }
    function toggle(selector) {
      var button = app.querySelector(selector);
      if (button) button.disabled = state.refundBusy || !filled;
      syncDisabledReasons();
    }
    if (el.id === 'cancel-reason') {
      state.cancelReason = el.value;
      document.getElementById('cancel-hint').hidden = filled;
      var cancelButton = app.querySelector('[data-refund-action="cancel"]');
      if (cancelButton) {
        if (filled) cancelButton.removeAttribute('aria-describedby');
        else cancelButton.setAttribute('aria-describedby', 'cancel-hint');
      }
      toggle('[data-refund-action="cancel"]');
      return;
    }
    var approverFor = el.getAttribute && el.getAttribute('data-approver-name');
    if (approverFor) {
      state.refundApprover = { id: approverFor, name: el.value, error: null, busy: false };
      return;
    }
    var reasonFor = el.getAttribute && el.getAttribute('data-refund-reason');
    if (reasonFor) {
      state.refundReasons[reasonFor] = el.value;
      toggle('[data-refund-action="request"][data-payment-id="' + reasonFor + '"]');
      return;
    }
    var qtyFor = el.getAttribute && el.getAttribute('data-item-qty');
    if (qtyFor) {
      state.itemQty[qtyFor] = el.value;
      toggleItemsButton();
      return;
    }
    if (el.getAttribute && el.getAttribute('data-item-reason') !== null) {
      state.itemReason = el.value;
      toggleItemsButton();
      return;
    }
    var slipFor = el.getAttribute && el.getAttribute('data-refund-slip');
    if (slipFor) {
      state.refundSlips[slipFor] = el.value;
      toggle('[data-refund-action="complete"][data-request-id="' + slipFor + '"]');
      return;
    }
    var noteFor = el.getAttribute && el.getAttribute('data-refund-note');
    if (noteFor) {
      state.refundNotes[noteFor] = el.value;
      if (state.confirmKey === 'cancel-approved:' + noteFor) {
        state.confirmKey = null;
        render();
        var box = app.querySelector('[data-refund-note="' + noteFor + '"]');
        if (box) {
          box.focus();
          box.setSelectionRange(box.value.length, box.value.length);
        }
      }
      toggle('[data-refund-action="reject"][data-request-id="' + noteFor + '"]');
      toggle('[data-refund-action="cancel-approved"][data-request-id="' + noteFor + '"]');
    }
  }

  function renderChangeDue() {
    if (!(state.changeDue > 0)) return '';
    return (
      '<div class="sp-change-due" role="status" id="change-due">' +
      '<span>Para üstü</span><strong>' + formatMoney(state.changeDue) + '</strong></div>'
    );
  }

  // Not an error: the money is taken and the bill is settled; only the drawer has to be opened by hand.
  function renderDrawerNotice() {
    return state.drawerNotice ? '<p class="sp-hint sp-drawer-notice" id="drawer-notice" role="status">' + DRAWER_NOT_OPENED + '</p>' : '';
  }

  var QUICK_CASH_NOTES = [5, 10, 20, 50, 100, 200];

  function renderQuickCash() {
    return '<div class="sp-quick-cash" role="group" aria-label="Hızlı nakit tutarı">' +
      QUICK_CASH_NOTES.map(function (note) {
        return '<button class="sp-btn sp-btn-secondary" type="button" data-quick-cash="' + note + '">' + formatMoney(note) + '</button>';
      }).join('') +
      '<button class="sp-btn sp-btn-secondary" type="button" data-quick-cash="exact">Tam tutar</button></div>';
  }

  // A banknote button replaces the cash taken (a wrong press is fixed by pressing again); "exact" is the amount being paid.
  function applyQuickCash(value) {
    var tendered = value === 'exact' ? Number(state.amountDraft) : Number(value);
    if (state.busy || !(tendered > 0)) return;
    var input = document.getElementById('tendered-draft');
    state.tenderedDraft = tendered.toFixed(2);
    state.tenderIdempotencyKey = null;
    if (input) input.value = state.tenderedDraft;
    updateChangePreview();
  }

  // Cash taken that is less than the amount can never be sent: the button stays off until the amount is covered.
  function tenderedIsShort() {
    var tendered = Number(state.tenderedDraft);
    return state.selectedMethod === 'Cash' && String(state.tenderedDraft).trim() !== '' && tendered > 0
      && tendered < Number(state.amountDraft) - 0.004;
  }

  // Mirrors the server rule (4-32 letters, digits, - and /; never a card number): the server stays the judge, this only says why the button is off.
  function externalSlipProblem() {
    var slip = state.externalSlipDraft.trim();
    if (!slip) return 'Devam etmek için POS fiş numarasını yazın.';
    if (!SLIP_PATTERN.test(slip)) return SLIP_RULE_TEXT;
    var digits = slip.replace(/[-\/]/g, '');
    if (/^\d{13,19}$/.test(digits) && luhnValid(digits)) return 'Bu bir kart numarasına benziyor. ' + CARD_NUMBER_WARNING;
    return '';
  }

  function luhnValid(digits) {
    var sum = 0;
    for (var i = 0; i < digits.length; i++) {
      var digit = Number(digits.charAt(digits.length - 1 - i));
      if (i % 2 === 1 && (digit *= 2) > 9) digit -= 9;
      sum += digit;
    }
    return sum % 10 === 0;
  }

  function submitTenderHint() {
    if (state.selectedMethod === 'ExternalCard') return externalSlipProblem();
    if (state.selectedMethod === 'Eft' && !state.eftConfirmed) return 'Devam etmek için tutarı banka hesap hareketinde gördüğünüzü işaretleyin.';
    if (state.selectedMethod === 'Account' && !selectedCustomer()) return 'Devam etmek için bir müşteri seçin.';
    return '';
  }

  function submitTenderDisabled() {
    return !!(state.busy || state.summaryStale || !state.selectedMethod || tenderedIsShort() || (state.selectedMethod === 'Eft' && !state.eftConfirmed)
      || (state.selectedMethod === 'ExternalCard' && !!externalSlipProblem())
      || (state.selectedMethod === 'Account' && !selectedCustomer()));
  }

  // Alınan para girildikçe sayfayı yeniden çizmeden önizlemeyi ve düğmeyi günceller.
  function updateChangePreview() {
    var preview = document.getElementById('change-preview');
    var amount = Number(state.amountDraft);
    var tendered = Number(state.tenderedDraft);
    var filled = String(state.tenderedDraft).trim() !== '' && tendered > 0;
    var short = filled && tendered < amount - 0.004;
    if (preview) {
      preview.textContent = !filled ? ''
        : short ? 'Alınan para tutardan az.'
        : 'Para üstü: ' + formatMoney(Math.max(0, tendered - amount));
      preview.className = 'sp-change-preview' + (short ? ' is-short' : '');
    }
    var submit = document.getElementById('submit-tender');
    if (submit) submit.disabled = submitTenderDisabled();
  }

  // Bilgi fişi: mali olmayan hesap özeti; sunucudan okunur, #receipt-print içine yazılır ve tarayıcı yazdırma penceresi açılır.
  var RECEIPT_METHODS = { Cash: 'Nakit', Account: 'Cari hesap', Card: 'Banka kartı', ExternalCard: 'Harici POS kartı', Eft: 'Havale / EFT' };
  var RECEIPT_ADJUSTMENTS = {
    DiscountPercentage: 'İndirim', DiscountAmount: 'İndirim', ServiceFee: 'Hizmet bedeli',
    Kuver: 'Kuver', Tip: 'Bahşiş',
  };
  var RECEIPT_PAYMENT_STATUS = { Refunded: 'İade edildi', PartiallyRefunded: 'Kısmen iade edildi' };

  // Net amount kept after refunds; shown only when something was paid back.
  function receiptNetRow(receipt) {
    var refunded = receipt.payments.reduce(function (sum, payment) { return sum + (payment.refundedAmount || 0); }, 0);
    if (!(refunded > 0)) return '';
    var paid = receipt.payments.reduce(function (sum, payment) { return sum + payment.amount; }, 0);
    return '<tr class="sp-receipt-total"><td>Net tahsilat</td><td>' + formatMoney(paid - refunded) + '</td></tr>';
  }

  // KDV dökümü: oran başına matrah ve KDV; toplam satırı ödenecek tutardaki KDV'dir.
  function receiptTaxHtml(receipt) {
    var lines = receipt.taxLines || [];
    if (!lines.length) return '';
    return '<table>' +
      lines.map(function (line) {
        return '<tr><td>KDV %' + escapeHtml(Number(line.ratePercent).toLocaleString('tr-TR')) +
          ' (matrah ' + formatMoney(line.net) + ')</td><td>' + formatMoney(line.tax) + '</td></tr>';
      }).join('') +
      '<tr class="sp-receipt-total"><td>Toplam KDV</td><td>' + formatMoney(receipt.taxTotal) + '</td></tr>' +
      '</table>';
  }

  // The options a line was ordered with, each with its extra charge when it has one, so the guest can see why a line costs what it does.
  function receiptOptionsHtml(item) {
    if (!item.options || item.options.length === 0) return '';
    return '<br>' + escapeHtml(item.options.map(function (option) {
      return option.price > 0 ? option.name + ' +' + formatMoney(option.price) : option.name;
    }).join(', '));
  }

  function receiptHtml(receipt, isCopy) {
    var opened = receipt.openedAt ? new Date(receipt.openedAt).toLocaleString('tr-TR', { timeZone: 'Europe/Istanbul' }) : '';
    return (
      '<h1>Bilgi Fişi</h1>' +
      (isCopy ? '<p class="sp-receipt-copy">KOPYA</p>' : '') +
      '<p class="sp-receipt-note">Bu belge mali fiş değildir.</p>' +
      '<p>Hesap: ' + escapeHtml(receipt.billNumber) + (receipt.tableNumber ? '<br>Masa: ' + escapeHtml(receipt.tableNumber) : '') + '<br>' + escapeHtml(opened) + '</p>' +
      '<table>' +
      receipt.items.map(function (item) {
        return '<tr><td>' + escapeHtml(Number(item.quantity).toLocaleString('tr-TR')) + ' × ' + escapeHtml(item.name) + receiptOptionsHtml(item) + '</td><td>' + formatMoney(item.amount) + '</td></tr>' +
          (item.lineDiscount > 0
            ? '<tr class="sp-receipt-refund"><td>İndirim / ikram</td><td>-' + formatMoney(item.lineDiscount) + '</td></tr>'
            : '') +
          (item.completedRefundedQuantity > 0
            ? '<tr class="sp-receipt-refund"><td>İade edildi: ' + escapeHtml(Number(item.completedRefundedQuantity).toLocaleString('tr-TR')) + ' adet</td><td></td></tr>'
            : '');
      }).join('') +
      '</table>' +
      '<table>' +
      '<tr><td>Ara toplam</td><td>' + formatMoney(receipt.subtotal) + '</td></tr>' +
      receipt.adjustments.map(function (adjustment) {
        return '<tr><td>' + escapeHtml(RECEIPT_ADJUSTMENTS[adjustment.type] || 'Ayarlama') + '</td><td>' +
          (adjustment.isDeduction ? '-' : '') + formatMoney(adjustment.amount) + '</td></tr>';
      }).join('') +
      '<tr class="sp-receipt-total"><td>Toplam</td><td>' + formatMoney(receipt.payableAmount) + '</td></tr>' +
      '</table>' +
      receiptTaxHtml(receipt) +
      '<table>' +
      receipt.payments.map(function (payment) {
        var status = RECEIPT_PAYMENT_STATUS[payment.status];
        return '<tr><td>' + escapeHtml(RECEIPT_METHODS[payment.method] || 'Diğer') +
          (status ? ' (' + escapeHtml(status) + ')' : '') + '</td><td>' + formatMoney(payment.amount) + '</td></tr>' +
          (payment.refundedAmount > 0
            ? '<tr class="sp-receipt-refund"><td>İade</td><td>-' + formatMoney(payment.refundedAmount) + '</td></tr>'
            : '');
      }).join('') +
      receiptNetRow(receipt) +
      '</table>' +
      '<p class="sp-receipt-note">Teşekkür ederiz.</p>'
    );
  }

  function printReceipt() {
    state.receiptBusy = true;
    state.receiptError = null;
    render();
    // The server decides which print is the original (the first one for the bill, from any terminal) and records every one.
    api(billBase() + '/receipt/print', { method: 'POST' }).then(function (result) {
      state.receiptBusy = false;
      if (!result.ok || !result.body) {
        state.receiptError = 'Fiş verisi okunamadı. Tekrar deneyin.';
        render();
        return;
      }
      var sheet = document.getElementById('receipt-print');
      if (!sheet) {
        sheet = document.createElement('div');
        sheet.id = 'receipt-print';
        sheet.className = 'sp-receipt';
        document.body.appendChild(sheet);
      }
      sheet.innerHTML = receiptHtml(result.body, result.body.isCopy);
      render();
      window.print();
    }).catch(function () {
      state.receiptBusy = false;
      state.receiptError = 'Fiş verisi okunamadı. Tekrar deneyin.';
      render();
    });
  }

  function renderSavedShares() {
    if (!state.savedShares.length) return '';
    return '<div class="sp-field"><span class="sp-field-label">Kayıtlı dağılım (kişi başı)</span><div class="sp-method-chips">' +
      state.savedShares.map(function (share, index) {
        return '<button type="button" class="sp-method-chip" data-share="' + index + '">' +
          escapeHtml(share.label) + ' · ' + formatMoney(share.amount) + '</button>';
      }).join('') + '</div></div>';
  }

  function renderLoadError() {
    app.innerHTML =
      '<div class="sp-card sp-center-text">' +
      '<span class="sp-icon-circle danger">!</span>' +
      '<h1 class="sp-title">Hesap Okunamadı</h1>' +
      errorAlert() +
      '<button class="sp-btn sp-btn-primary" type="button" data-refund-action="reload">Tekrar dene</button>' +
      '</div>';
  }

  function backLink(href, label, primary) {
    return '<a class="sp-btn ' + (primary ? 'sp-btn-primary' : 'sp-btn-secondary') + '" href="' + href + '" ' +
      'style="display:inline-flex;align-items:center;justify-content:center;text-decoration:none;">' + label + '</a>';
  }

  var QUEUE_BACK = queryParam('from') === 'recent-sales'
    ? { href: '/recent-sales', label: 'Son satışlara dön', reselect: 'Son satışlardan tekrar seçin.' }
    : queryParam('from') === 'billing' && queryParam('billId')
      ? { href: '/billing?billId=' + encodeURIComponent(queryParam('billId')), label: 'Hesap bölmeye dön', splitScreen: true, reselect: 'Hesap bölme ekranından tekrar seçin.' }
      : { href: '/pending-checks', label: 'Bekleyen hesaplara dön', reselect: 'Bekleyen hesaplardan tekrar seçin.' };
  var BACK_LINK = backLink(QUEUE_BACK.href, QUEUE_BACK.label);

  // A refund that closes the bill is its own result: what was paid back and how, never "bill cancelled".
  // The screen shows at once with the last refund's amount; earlier partial refunds of the bill are added as soon as the list
  // answers, so the amount ends up as what the customer got back in all. A list that cannot be read leaves the last amount.
  function showRefundDone(refund) {
    state.refundDone = refund;
    state.phase = 'refunded';
    render();
    if (typeof refund.amount !== 'number') return;
    var unreadable = function () {
      if (state.refundDone !== refund) return;
      state.refundDone = Object.assign({}, refund, { totalUnknown: true });
      if (state.phase === 'refunded') render();
    };
    api(refundsBase() + '?billId=' + encodeURIComponent(state.billId)).then(function (result) {
      if (!result.ok || !Array.isArray(result.body)) { unreadable(); return; }
      if (state.refundDone !== refund) return;
      var total = result.body.reduce(function (sum, row) {
        return row.billId === state.billId && row.status === 'Completed' && row.requestId !== refund.requestId && typeof row.amount === 'number' ? sum + row.amount : sum;
      }, refund.amount);
      state.refundDone = Object.assign({}, refund, { amount: total });
      if (state.phase === 'refunded') render();
    }).catch(unreadable);
  }

  var REFUND_METHOD_NOTES = {
    Cash: function () { return 'Parayı müşteriye geri verin.'; },
    ExternalCard: function (refund) { return 'Kart iadesi banka POS cihazında yapıldı' + (refund.slipNumber ? '; iade fişi: ' + refund.slipNumber : '') + '.'; },
    Eft: function () { return 'Havale iadesi kaydedildi.'; },
  };
  REFUND_METHOD_NOTES.Card = REFUND_METHOD_NOTES.ExternalCard;

  function renderRefunded() {
    var refund = state.refundDone;
    var note = REFUND_METHOD_NOTES[refund.method];
    app.innerHTML =
      '<div class="sp-card sp-center-text">' +
      '<span class="sp-icon-circle success">✓</span>' +
      '<h1 class="sp-title">İade Tamamlandı</h1>' +
      '<p class="sp-subtitle">' + escapeHtml((typeof refund.amount === 'number' ? formatMoney(refund.amount) + ' iade edildi. ' : '') + (note ? note(refund) + ' ' : '') + (refund.totalUnknown ? 'Önceki iadelerin toplamı okunamadı. ' : '') + 'Hesap iade sonrası kapandı.') + '</p>' +
      (state.billTable ? backLink('/tables', 'Masaya dön', true) : '') +
      BACK_LINK +
      '</div>';
  }

  function renderCancelled() {
    app.innerHTML =
      '<div class="sp-card sp-center-text">' +
      '<span class="sp-icon-circle danger">!</span>' +
      '<h1 class="sp-title">Hesap İptal Edildi</h1>' +
      '<p class="sp-subtitle">' + (state.orderCancelled
        ? 'Hesap ve sipariş iptal edildi; masa boşaldı.'
        : 'Bu hesap iptal edildi. Sipariş için gerekirse yeni hesap açılabilir.') + '</p>' +
      (state.billTable && !state.orderCancelled ? backLink('/tables', 'Masaya dön', true) : '') +
      BACK_LINK +
      '</div>';
  }

  // Rarely used sections fold away so the payment form stays under the summary. The cashier's own choice (a click on
  // the heading) wins and survives every redraw; until then a section with a result to show opens by itself.
  function renderFold(name, title, body, forceOpen) {
    if (!body) return '';
    var open = state.folds[name] === undefined ? forceOpen : state.folds[name];
    return '<details class="sp-fold" id="fold-' + name + '" data-fold="' + name + '"' + (open ? ' open' : '') + '>' +
      '<summary id="fold-' + name + '-summary">' + title + '</summary>' + body + '</details>';
  }

  function refundNeedsAttention() {
    return !!(state.refundError || state.refundNotice || state.confirmKey || (state.refundRequests && state.refundRequests.length > 0));
  }

  // The refund fold sits at the bottom of the page: keep it in view while the screen is still loading and redrawing, until the cashier touches anything.
  function showRefundInView(foldName) {
    if (!state.showRefund) return;
    var fold = document.getElementById('fold-' + foldName);
    if (fold && fold.scrollIntoView) fold.scrollIntoView({ block: 'start' });
  }

  function bindFolds() {
    document.querySelectorAll('details.sp-fold > summary').forEach(function (summary) {
      summary.addEventListener('click', function () {
        var details = summary.parentElement;
        state.folds[details.getAttribute('data-fold')] = !details.open;
      });
    });
  }

  // Which table the bill belongs to, and the lines the cashier added without a kitchen ticket.
  function billPlace() {
    return state.billTable ? 'Masa ' + state.billTable : state.billRead ? 'Hızlı satış' : '';
  }

  function renderBillContext() {
    var added = state.billItems.filter(function (item) { return item.addedWithoutKitchenReason; });
    return (billPlace() ? '<p class="sp-place">' + escapeHtml(billPlace()) + '</p>' : '') +
      (added.length
        ? '<p class="sp-kitchenless-note">Kasada eklendi (mutfağa gitmedi): ' +
          added.slice(0, 2).map(function (item) { return escapeHtml(item.name); }).join(', ') +
          (added.length > 2 ? ' ve ' + (added.length - 2) + ' kalem daha' : '') + '</p>'
        : '');
  }

  function renderReady() {
    var s = state.summary;
    var remaining = remainingAmount();
    app.innerHTML =
      '<div class="sp-card">' +
      '<div>' +
      '<h1 class="sp-title">Tahsilat</h1>' + renderBillContext() + '</div>' +
      errorAlert() +
      (state.locked
        ? '<div class="sp-alert sp-alert-warning" role="alert"><span class="sp-alert-icon">!</span>' +
          '<div><div class="sp-alert-title">Manuel mutabakat gerekiyor</div>' +
          '<div class="sp-alert-body">Son kart tahsilatı otomatik onaylanamadı. ' +
          'Terminal ekranında onay görmediyseniz tahsil edilmiş sayılmaz; bu hesaba yeni bir tahsilat ' +
          'eklemeden önce mutabakat tamamlanmalı. Mutabakatı yalnızca müdür tamamlayabilir; müdüre yönlendirin.</div></div></div>' +
          renderResolution()
        : '') +
      renderCashStateNotice() +
      renderStaleNotice() +
      renderChangeDue() +
      renderDrawerNotice() +
      '<div class="sp-summary-row is-total"><span>Hesap toplamı</span><span class="value">' + formatMoney(s.payableAmount) + '</span></div>' +
      '<div class="sp-summary-row is-paid"><span>Ödenen</span><span class="value">' + formatMoney(s.allocatedTotal) + '</span></div>' +
      '<div class="sp-summary-row is-remaining' + (remaining <= 0.004 ? ' is-zero' : '') + '">' +
      '<span>Kalan</span><span class="value">' + formatMoney(remaining) + '</span></div>' +
      '<div class="sp-divider"></div>' +
      (state.locked ? '' :
        '<div class="sp-field"><span class="sp-field-label">Ödeme yöntemi</span>' + renderMethodChips() + '</div>' +
        '<div class="sp-field"><span class="sp-field-label">Tutar</span>' +
        '<label class="sp-amount-field"><input type="number" step="0.01" min="0.01" id="amount-draft" aria-label="Ödeme tutarı" value="' + state.amountDraft + '">' +
        '<span class="sp-amount-suffix" aria-hidden="true">₺</span></label>' +
        '<div class="sp-row" role="group" aria-label="Eşit bölme">' +
        [2, 3, 4].map(function (people) {
          return '<button class="sp-btn sp-btn-secondary" type="button" data-split-people="' + people + '">' + people + ' kişi</button>';
        }).join('') + '</div></div>' +
        (state.selectedMethod === 'Cash'
          ? '<div class="sp-field"><span class="sp-field-label">Alınan para <span style="font-weight:400;color:var(--color-text-muted)">(isteğe bağlı)</span></span>' +
            '<label class="sp-amount-field"><input type="number" step="0.01" min="0.01" id="tendered-draft" aria-label="Alınan para (isteğe bağlı)" value="' + escapeHtml(state.tenderedDraft) + '">' +
            '<span class="sp-amount-suffix" aria-hidden="true">₺</span></label>' + renderQuickCash() +
            '<div class="sp-change-preview" id="change-preview" role="status"></div></div>'
          : '') +
        (state.selectedMethod === 'BankCard' || state.selectedMethod === 'Eft'
          ? '<div class="sp-field"><span class="sp-field-label">Not <span style="font-weight:400;color:var(--color-text-muted)">(opsiyonel)</span></span>' +
            '<input class="sp-input" type="text" id="note-draft" aria-label="Ödeme notu (opsiyonel)" value="' + escapeHtml(state.noteDraft) + '"></div>'
          : '') +
        (state.selectedMethod === 'Account' ? renderCustomerPicker() : '') +
        (state.selectedMethod === 'ExternalCard'
          ? '<div class="sp-field"><label class="sp-field-label" for="external-slip">POS fiş numarası</label>' +
            '<input class="sp-input" type="text" id="external-slip" maxlength="32" autocomplete="off" aria-describedby="external-slip-warning" value="' + escapeHtml(state.externalSlipDraft) + '">' +
            '<p class="sp-hint" id="external-slip-warning">' + CARD_NUMBER_WARNING + '</p></div>'
          : '') +
        (state.selectedMethod === 'Eft'
          ? '<div class="sp-confirm-row"><input type="checkbox" id="eft-confirm"' + (state.eftConfirmed ? ' checked' : '') + '>' +
            '<label for="eft-confirm">Tutarı işletmenin banka hesap hareketinde gördüm</label></div>'
          : '') +
        (currentPayer() ? '<p class="sp-hint" id="payer-hint" role="status">Ödeyen: ' + escapeHtml(currentPayer()) + '</p>' : '') +
        (submitTenderHint() ? '<p class="sp-hint" id="submit-hint" role="status">' + submitTenderHint() + '</p>' : '') +
        '<button class="sp-btn sp-btn-primary" id="submit-tender" ' + (submitTenderHint() ? 'aria-describedby="submit-hint" ' : '') +
        (submitTenderDisabled() ? 'disabled' : '') + '>' +
        (state.busy ? 'Gönderiliyor…' : 'Ödemeyi Ekle') + '</button>' +
        renderFold('split', 'Eşit bölüştür',
          '<div class="sp-row">' +
          '<input class="sp-input" type="number" min="2" max="' + MAX_SPLIT_PEOPLE + '" step="1" id="split-count" aria-label="Kişi sayısı" value="' + state.splitCount + '">' +
          '<button class="sp-btn sp-btn-secondary" id="apply-split" type="button">Hesapla</button>' +
          '</div>' + renderSavedShares(), state.savedShares.length > 0) +
        '<a class="sp-btn sp-btn-secondary" id="split-by-item" href="/billing?billId=' + encodeURIComponent(state.billId) + '">Ürüne veya kişiye göre böl</a>') +
      renderAdjustmentList() +
      renderAllocationLines() +
      (state.locked ? '' : renderFold('discount-tip', 'İndirim ve bahşiş', renderDiscountForm() + renderTipForm(),
        !!(state.discountNotice || state.discountError || state.discountConfirm || state.tipError))) +
      (state.locked ? '' : renderFold('comp', 'İkram', renderCompForm(),
        !!(state.compNotice || state.compError || state.compConfirm || state.compPending))) +
      renderFold('refund', 'İade ve iptal', renderRefundSection(true), refundNeedsAttention()) +
      '</div>';

    bindFolds();
    showRefundInView('refund');

    document.querySelectorAll('[role="radiogroup"]').forEach(function (group) {
      group.addEventListener('keydown', function (event) { moveWithinGroup(event, 'radio'); });
    });

    document.querySelectorAll('.sp-method-chip[data-method]').forEach(function (button) {
      button.addEventListener('click', function () {
        if (button.disabled) return;
        var method = button.getAttribute('data-method');
        state.selectedMethod = method;
        state.eftConfirmed = false;
        // V1-RMD-314: a different method is a genuinely different tender attempt - never replay the
        // previous method's in-flight key onto this one.
        state.tenderIdempotencyKey = null;
        if (method === 'Account' && state.customers === null) loadCustomers();
        render();
        // render() replaces the whole card's innerHTML, destroying the
        // clicked chip and creating a fresh node in its place - without
        // this, a keyboard/switch-access user's focus silently falls back
        // to <body> after every method selection (same class of bug as
        // WaiterPwa's own re-render-loses-focus fixes: re-find the fresh
        // node by its stable data attribute and re-apply focus to it).
        var refreshedChip = document.querySelector('.sp-method-chip[data-method="' + method + '"]');
        if (refreshedChip) refreshedChip.focus();
      });
    });
    var splitCountInput = document.getElementById('split-count');
    if (splitCountInput) splitCountInput.addEventListener('input', function () { state.splitCount = this.value; });
    document.querySelectorAll('[data-share]').forEach(function (button) {
      button.addEventListener('click', function () {
        var share = state.savedShares[Number(button.getAttribute('data-share'))];
        if (!share) return;
        state.splitLeft = 0;
        state.payerLabel = share.label;
        state.amountDraft = Math.min(share.amount, remainingAmount()).toFixed(2);
        state.tenderIdempotencyKey = null;
        render();
      });
    });
    document.querySelectorAll('[data-split-people]').forEach(function (button) {
      button.addEventListener('click', function () {
        state.splitCount = Number(button.getAttribute('data-split-people'));
        submitEqualSplit();
      });
    });
    var applySplit = document.getElementById('apply-split');
    if (applySplit) applySplit.addEventListener('click', submitEqualSplit);
    var amountInput = document.getElementById('amount-draft');
    if (amountInput) amountInput.addEventListener('input', function () {
      state.payerLabel = null;
      state.amountDraft = this.value;
      // V1-RMD-314: a hand-edited amount is a genuinely different tender attempt - never replay the
      // previous amount's in-flight key onto this one.
      state.tenderIdempotencyKey = null;
    });
    var externalSlipInput = document.getElementById('external-slip');
    if (externalSlipInput) externalSlipInput.addEventListener('input', function () {
      state.externalSlipDraft = this.value;
      state.tenderIdempotencyKey = null;
      var submit = document.getElementById('submit-tender');
      if (submit) submit.disabled = submitTenderDisabled();
      var hint = document.getElementById('submit-hint');
      if (hint) { hint.textContent = submitTenderHint(); hint.hidden = !hint.textContent; }
    });
    var noteInput = document.getElementById('note-draft');
    if (noteInput) noteInput.addEventListener('input', function () { state.noteDraft = this.value; });
    var tenderedInput = document.getElementById('tendered-draft');
    if (tenderedInput) {
      tenderedInput.addEventListener('input', function () {
        state.tenderedDraft = this.value;
        // Farklı bir tahsilat denemesi; önceki anahtar yeniden kullanılmaz.
        state.tenderIdempotencyKey = null;
        updateChangePreview();
      });
      updateChangePreview();
    }
    if (amountInput) amountInput.addEventListener('input', updateChangePreview);
    // The same guard as the button: nothing is sent while it is off or a tender is already on its way.
    [amountInput, tenderedInput].forEach(function (field) {
      if (field) field.addEventListener('keydown', function (event) {
        if (event.key !== 'Enter' || submitTenderDisabled()) return;
        event.preventDefault();
        submitTender();
      });
    });
    document.querySelectorAll('[data-quick-cash]').forEach(function (button) {
      button.addEventListener('click', function () { applyQuickCash(button.getAttribute('data-quick-cash')); });
    });
    var eftConfirmInput = document.getElementById('eft-confirm');
    if (eftConfirmInput) eftConfirmInput.addEventListener('change', function () {
      state.eftConfirmed = this.checked;
      render();
      // Same re-render-destroys-the-node issue as the method chips above -
      // re-find the fresh checkbox by its stable id and restore focus to it.
      var refreshedCheckbox = document.getElementById('eft-confirm');
      if (refreshedCheckbox) refreshedCheckbox.focus();
    });
    var slipInput = document.getElementById('claim-slip');
    if (slipInput) slipInput.addEventListener('input', function () { state.slipDraft = this.value; });
    var claimButton = document.getElementById('claim-card-charged');
    if (claimButton) claimButton.addEventListener('click', claimCardCharged);
    var decisionNoteInput = document.getElementById('decision-note');
    if (decisionNoteInput) decisionNoteInput.addEventListener('input', function () { state.decisionNote = this.value; });
    var approveButton = document.getElementById('approve-confirmation');
    if (approveButton) approveButton.addEventListener('click', function () { decideConfirmation('approve'); });
    var rejectButton = document.getElementById('reject-confirmation');
    if (rejectButton) rejectButton.addEventListener('click', function () { decideConfirmation('reject'); });
    var resolveReasonInput = document.getElementById('resolve-reason');
    if (resolveReasonInput) resolveReasonInput.addEventListener('input', function () { state.resolveReason = this.value; });
    var resolveButton = document.getElementById('resolve-not-charged');
    if (resolveButton) resolveButton.addEventListener('click', resolveNotCharged);
    var submitButton = document.getElementById('submit-tender');
    if (submitButton) submitButton.addEventListener('click', submitTender);
    // The cash session page brings the cashier back here once the drawer is open: the address is added as the link is used.
    document.querySelectorAll('#cash-state-notice a').forEach(function (link) {
      link.addEventListener('click', function () {
        link.setAttribute('href', link.getAttribute('href').split('?')[0] + '?returnTo=' + encodeURIComponent(window.location.pathname + window.location.search));
      });
    });
    var retryCashButton = document.getElementById('retry-cash-state');
    if (retryCashButton) retryCashButton.addEventListener('click', retryCashState);
    var retrySummaryButton = document.getElementById('retry-summary');
    if (retrySummaryButton) retrySummaryButton.addEventListener('click', retrySummary);
    // Editing the request after it went to a manager starts a new one; the old pending request is left to expire.
    function editedDiscount() {
      state.discountConfirm = false;
      state.discountPending = false;
      state.discountNotice = null;
      persistApprovals();
      var notice = document.getElementById('discount-notice');
      if (notice) notice.remove();
      var button = document.getElementById('submit-discount');
      if (button && !state.discountBusy) button.textContent = 'İndirim uygula';
    }
    var discountReasonInput = document.getElementById('discount-reason');
    if (discountReasonInput) discountReasonInput.addEventListener('change', function () { state.discountReason = this.value; if (state.discountPending) editedDiscount(); });
    var discountCalcTypeInput = document.getElementById('discount-calc-type');
    if (discountCalcTypeInput) discountCalcTypeInput.addEventListener('change', function () { state.discountCalcType = this.value; editedDiscount(); });
    var discountValueInput = document.getElementById('discount-value');
    if (discountValueInput) discountValueInput.addEventListener('input', function () { state.discountValueDraft = this.value; editedDiscount(); });
    var discountNoteInput = document.getElementById('discount-note');
    if (discountNoteInput) discountNoteInput.addEventListener('input', function () { state.discountNoteDraft = this.value; if (state.discountPending) editedDiscount(); });
    Array.prototype.forEach.call(document.querySelectorAll('[data-undo-adjustment]'), function (button) {
      button.addEventListener('click', function () { undoAdjustment(button.getAttribute('data-undo-adjustment')); });
    });
    // Editing the request after it went to a manager starts a new one; the old pending request is left to expire.
    function editedComp() { state.compConfirm = false; state.compPending = false; state.compNotice = null; persistApprovals(); }
    var compReasonInput = document.getElementById('comp-reason');
    if (compReasonInput) compReasonInput.addEventListener('change', function () { state.compReason = this.value; editedComp(); });
    var compAmountInput = document.getElementById('comp-amount');
    if (compAmountInput) compAmountInput.addEventListener('input', function () { state.compAmountDraft = this.value; editedComp(); });
    var compNoteInput = document.getElementById('comp-note');
    if (compNoteInput) compNoteInput.addEventListener('input', function () { state.compNoteDraft = this.value; editedComp(); });
    var compAllButton = document.getElementById('comp-all');
    if (compAllButton) compAllButton.addEventListener('click', function () { state.compAmountDraft = remainingAmount().toFixed(2); editedComp(); render(); });
    var submitCompButton = document.getElementById('submit-comp');
    if (submitCompButton) submitCompButton.addEventListener('click', submitComp);
    ['discount', 'comp'].forEach(function (kind) {
      var approveButton = document.getElementById(kind + '-approve-here');
      if (approveButton) approveButton.addEventListener('click', function () { approveHere(kind); });
      var approverName = document.getElementById(kind + '-approver-name');
      if (approverName) approverName.addEventListener('input', function () { state[kind + 'ApproverName'] = this.value; });
      var approverSecret = document.getElementById(kind + '-approver-secret');
      if (approverSecret) approverSecret.addEventListener('keydown', function (event) { if (event.key === 'Enter') approveHere(kind); });
    });
    var submitDiscountButton = document.getElementById('submit-discount');
    if (submitDiscountButton) submitDiscountButton.addEventListener('click', submitDiscount);
    document.querySelectorAll('[data-tip-percent]').forEach(function (button) {
      button.addEventListener('click', function () {
        state.tipAmountDraft = (Math.round(tipBase() * Number(button.getAttribute('data-tip-percent'))) / 100).toFixed(2);
        render();
      });
    });
    document.querySelectorAll('[data-discount-percent]').forEach(function (button) {
      button.addEventListener('click', function () {
        state.discountCalcType = 'Percentage';
        state.discountValueDraft = button.getAttribute('data-discount-percent');
        editedDiscount();
        render();
      });
    });
    var tipAmountInput = document.getElementById('tip-amount');
    if (tipAmountInput) tipAmountInput.addEventListener('input', function () { state.tipAmountDraft = this.value; });
    var tipNoteInput = document.getElementById('tip-note');
    if (tipNoteInput) tipNoteInput.addEventListener('input', function () { state.tipNoteDraft = this.value; });
    var submitTipButton = document.getElementById('submit-tip');
    if (submitTipButton) submitTipButton.addEventListener('click', submitTip);
    var customerSearchInput = document.getElementById('customer-search');
    if (customerSearchInput) {
      customerSearchInput.addEventListener('input', function () { state.customerSearch = this.value; });
      customerSearchInput.addEventListener('keydown', function (event) { if (event.key === 'Enter') loadCustomers(); });
    }
    var customerSearchButton = document.getElementById('customer-search-submit');
    if (customerSearchButton) customerSearchButton.addEventListener('click', loadCustomers);
    document.querySelectorAll('.sp-customer').forEach(function (button) {
      button.addEventListener('click', function () {
        var customerId = button.getAttribute('data-customer-id');
        state.selectedCustomerId = customerId;
        // A different customer is a different charge attempt - never replay the previous one's key.
        state.tenderIdempotencyKey = null;
        render();
        var refreshed = document.querySelector('.sp-customer[data-customer-id="' + customerId + '"]');
        if (refreshed) refreshed.focus();
      });
    });
  }

  // A bill that closed with nothing collected was settled by comps and discounts, not paid.
  var CLOSED_BY = {
    comp: { title: 'İkramla Kapandı', paid: 'Bu hesap tahsilat ve ikramla kapandı.', text: 'Bu hesabın tamamı ikram edildi; tahsilat yapılmadı.' },
    discount: { title: 'İndirimle Kapandı', paid: 'Bu hesap tahsilat ve indirimle kapandı.', text: 'Bu hesap indirimle kapandı; tahsilat yapılmadı.' },
    both: { title: 'İndirim ve İkramla Kapandı', paid: 'Bu hesap tahsilat, indirim ve ikramla kapandı.', text: 'Bu hesap indirim ve ikramla kapandı; tahsilat yapılmadı.' },
  };

  function closedHeading() {
    var refunds = state.refundRequests || [];
    var awaitingDecision = refunds.some(function (row) { return row.status === 'Requested'; });
    var awaitingSlip = refunds.some(function (row) { return row.status === 'AwaitingManualRefund'; });
    // A refund opened or approved after the bill closed cannot hold it open.
    var billClosed = state.billStatus === 'Paid';
    if (!billClosed && (awaitingDecision || awaitingSlip))
      return {
        title: 'Tahsilat Tamam, Hesap Açık',
        text: awaitingDecision
          ? 'İade isteği yönetici onayı bekliyor; karar verilene kadar hesap kapanmaz.'
          : 'İade onaylandı; aşağıdaki İade bölümünden kart için fiş numarasını yazıp “İadeyi tamamla”ya, havale için “Havale gönderildi”ye basın. Bu yapılana kadar hesap kapanmaz.',
        waiting: true,
      };
    var collected = !!state.summary && Number(state.summary.allocatedTotal) > 0.004;
    var deductions = state.adjustmentItems.filter(function (item) { return item.isDeduction; });
    var comps = deductions.filter(function (item) { return !!COMP_REASON_LABELS[item.reason]; }).length;
    var kind = deductions.length === 0 ? null : (comps === deductions.length ? CLOSED_BY.comp : (comps === 0 ? CLOSED_BY.discount : CLOSED_BY.both));
    var heading;
    if (collected) {
      var refunded = billClosed ? completedRefundTotal() : 0;
      var paid = kind ? kind.paid : 'Bu hesabın tamamı tahsil edildi.';
      heading = { title: 'Hesap Ödendi', text: refunded > 0.004 ? paid.replace(/\.$/, '; ' + formatMoney(refunded) + ' iade edildi.') : paid };
    } else
      heading = kind || { title: 'Hesap Kapandı', text: 'Bu hesapta tahsil edilecek tutar kalmadı.' };
    if (awaitingSlip) {
      var awaiting = refunds.filter(function (row) { return row.status === 'AwaitingManualRefund'; });
      var transfers = awaiting.filter(function (row) { return row.method === 'Eft'; }).length;
      var proof = transfers === 0 ? 'fiş girişi' : transfers === awaiting.length ? 'havale gönderimi' : 'fiş girişi veya havale gönderimi';
      return { title: heading.title, text: 'İade onaylandı, ' + proof + ' bekleniyor.' + (awaitingDecision ? ' Ayrıca yönetici kararı bekleyen iade isteği var.' : '') };
    }
    return awaitingDecision ? { title: heading.title, text: 'İade isteği gönderildi, yönetici kararı bekleniyor.' } : heading;
  }

  // A print that was cancelled or whose answer got lost still used up the original; a manager gives it back with a reason.
  function resetOriginalReceipt() {
    var reason = state.resetReason.trim();
    state.resetNotice = null;
    if (!reason || reason.length > 500) {
      state.resetError = 'Sıfırlama gerekçesi 1 ile 500 karakter arasında olmalı.';
      render();
      return;
    }
    var body = { Reason: reason, IdempotencyKey: null };
    if (!state.canApproveRefund) {
      // A manager at the till signs in here; the password is read from the field now and never kept in state.
      var secretBox = document.getElementById('reset-approver-secret');
      var name = state.resetApproverName.trim();
      if (!name || !secretBox || !secretBox.value) {
        state.resetError = 'Yönetici adı ve şifresini girin.';
        render();
        return;
      }
      body.ManagerUsername = name;
      body.ManagerPassword = secretBox.value;
    }
    state.resetBusy = true;
    state.resetError = null;
    render();
    if (!state.resetIdempotencyKey || state.resetKeyReason !== reason) {
      state.resetIdempotencyKey = crypto.randomUUID();
      state.resetKeyReason = reason;
    }
    body.IdempotencyKey = state.resetIdempotencyKey;
    api(billBase() + '/receipt/original-reset', { method: 'POST', body: body }).then(function (result) {
      state.resetBusy = false;
      if (result.status < 500) state.resetIdempotencyKey = null;
      if (result.ok) {
        state.resetReason = '';
        state.resetApproverName = '';
        state.receiptConfirm = false;
        state.resetNotice = 'Orijinal fiş hakkı geri verildi; bir sonraki basım orijinal olur.';
      } else {
        var code = result.body && result.body.error && result.body.error.code;
        state.resetError = code === 'REASON_REQUIRED' ? 'Sıfırlama gerekçesi 1 ile 500 karakter arasında olmalı.'
          : describeHttpFailure(result.status, result.body);
      }
      render();
    }, function () {
      state.resetBusy = false;
      state.resetError = 'Bağlantı kurulamadı. Tekrar deneyin.';
      render();
    });
  }

  function renderReceiptReset() {
    var inPlace = !state.canApproveRefund;
    return '<div class="sp-card"><span class="sp-field-label">' + (inPlace ? 'Orijinal fişi sıfırla (yönetici onayıyla)' : 'Orijinal fişi sıfırla (yönetici)') + '</span>' +
      (state.resetNotice ? '<div class="sp-alert-body" role="status">' + escapeHtml(state.resetNotice) + '</div>' : '') +
      (state.resetError ? '<div class="sp-alert-body" role="alert" style="color:var(--color-danger)">' + escapeHtml(state.resetError) + '</div>' : '') +
      '<input class="sp-input" type="text" id="reset-reason" maxlength="500" placeholder="Gerekçe (zorunlu)" aria-label="Orijinal fişi sıfırlama gerekçesi"' +
      (state.resetBusy ? ' disabled' : '') + ' value="' + escapeHtml(state.resetReason) + '">' +
      (inPlace
        ? '<input class="sp-input" type="text" id="reset-approver-name" autocomplete="off" maxlength="64" placeholder="Yönetici kullanıcı adı" aria-label="Yönetici kullanıcı adı (fiş sıfırlama)"' +
          (state.resetBusy ? ' disabled' : '') + ' value="' + escapeHtml(state.resetApproverName) + '">' +
          '<input class="sp-input" type="password" id="reset-approver-secret" autocomplete="off" maxlength="256" placeholder="Yönetici şifresi" aria-label="Yönetici şifresi (fiş sıfırlama)"' +
          (state.resetBusy ? ' disabled' : '') + '>'
        : '') +
      '<button class="sp-btn sp-btn-secondary" type="button" id="reset-receipt" data-receipt-action="reset"' +
      (state.resetBusy || state.receiptBusy ? ' disabled' : '') + '>' + (state.resetBusy ? 'Gönderiliyor…' : 'Orijinal hakkını geri ver') + '</button>' +
      '</div>';
  }

  // The first button after a paid bill starts the next job; without a read receipt the place is unknown and printing stays primary.
  function nextJobLink() {
    if (state.billTable) return backLink('/tables', 'Masalara dön', true);
    return state.billRead ? backLink('/', 'Yeni satış', true) : '';
  }

  function renderPaid() {
    var heading = closedHeading();
    var nextJob = state.receiptConfirm ? '' : nextJobLink();
    app.innerHTML =
      '<div class="sp-card sp-center-text">' +
      (heading.waiting ? '<span class="sp-icon-circle">…</span>' : '<span class="sp-icon-circle success">✓</span>') +
      '<h1 class="sp-title">' + heading.title + '</h1>' +
      '<p class="sp-subtitle">' + heading.text + '</p>' +
      renderBillContext() +
      renderChangeDue() +
      renderDrawerNotice() +
      (state.receiptError
        ? '<div class="sp-alert-body" role="alert">' + escapeHtml(state.receiptError) + '</div>'
        : '') +
      (state.receiptConfirm
        ? '<div class="sp-alert-body" role="alert" id="receipt-confirm">İlk basım orijinaldir, sonrakiler KOPYA yazar.</div>'
        : '') +
      nextJob +
      '<button class="sp-btn ' + (nextJob ? 'sp-btn-secondary' : 'sp-btn-primary') + '" type="button" id="print-receipt" data-receipt-action="print"' +
      (state.receiptBusy ? ' disabled' : '') + '>' +
      (state.receiptBusy ? 'Fiş hazırlanıyor…' : (state.receiptConfirm ? 'Evet, yazdır' : 'Fişi yazdır')) + '</button>' +
      (state.receiptConfirm
        ? '<button class="sp-btn sp-btn-secondary" type="button" id="cancel-receipt" data-receipt-action="cancel">Vazgeç</button>'
        : '') +
      // A paid bill has no split screen to go back to: from there the next job is the only way on.
      (QUEUE_BACK.splitScreen ? '' : BACK_LINK) +
      '</div>' +
      '<div class="sp-card">' + renderFold('refundPaid', 'İade', renderRefundSection(false), refundNeedsAttention()) + '</div>' +
      renderReceiptReset();
    bindFolds();
    showRefundInView('refundPaid');
  }

  // The error box sits at the top of the page while the pay button is sticky at the bottom: bring an error into view, also the
  // same one again after a new attempt (submitTender and setError forget the last shown error).
  var lastShownError = null;
  function render() {
    renderPhase();
    syncDisabledReasons();
    if (state.error && state.error !== lastShownError) {
      var alertBox = app.querySelector('.sp-alert-danger[role="alert"]');
      if (alertBox && alertBox.scrollIntoView) alertBox.scrollIntoView({ block: 'nearest' });
    }
    lastShownError = state.error;
  }

  function renderPhase() {
    if (state.phase === 'checking') {
      app.innerHTML = '<div class="sp-loading">Hesap yükleniyor…</div>';
      return;
    }
    if (state.summary) ensurePendingConfirmationPoll();
    ensureApprovalPoll();
    app.setAttribute('aria-busy', state.busy ? 'true' : 'false');
    switch (state.phase) {
      case 'missingBill': return renderMissingBill();
      case 'login': return renderLogin();
      case 'loadError': return renderLoadError();
      case 'ready': return renderReady();
      case 'paid': return renderPaid();
      case 'cancelled': return renderCancelled();
      case 'refunded': return renderRefunded();
      default: return renderReady();
    }
  }

  ['click', 'change', 'input', 'keydown', 'focusin'].forEach(function (name) {
    app.addEventListener(name, function () { state.showRefund = false; }, true);
  });
  app.addEventListener('click', onRefundClick);
  app.addEventListener('input', onRefundInput);
  app.addEventListener('change', onReasonChange);

  bootstrap();
})();
