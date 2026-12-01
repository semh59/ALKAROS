import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { fileURLToPath } from "node:url";
import { readFileSync } from "node:fs";
import { dirname, resolve } from "node:path";
import { loadApp } from "./support/loadApp.js";
import { installFetchRouter } from "./support/fetchRouter.js";

const here = dirname(fileURLToPath(import.meta.url));
const repoRoot = resolve(here, "..", "..", "..");
const pageDir = resolve(repoRoot, "src/Clients/Cashier/wwwroot/payments/split-payment");
const htmlPath = resolve(pageDir, "index.html");
const scriptPath = resolve(pageDir, "split-payment.js");

const TERMINAL_ID = "11111111-1111-1111-1111-111111111111";
const BILL_ID = "22222222-2222-2222-2222-222222222222";
const PAYMENT_ID = "33333333-3333-3333-3333-333333333333";
const REQUEST_ID = "44444444-4444-4444-4444-444444444444";

const paidSummary = {
  billId: BILL_ID, payableAmount: 100, allocatedTotal: 100, remainingAmount: 0,
  allocations: [{ allocationId: "a1", paymentId: PAYMENT_ID, amount: 100, paymentStatus: "Approved" }],
  unsettledPayment: null,
};
const unpaidSummary = {
  billId: BILL_ID, payableAmount: 100, allocatedTotal: 0, remainingAmount: 100, allocations: [], unsettledPayment: null,
};

function request(status, extra = {}) {
  return {
    requestId: REQUEST_ID, billId: BILL_ID, paymentId: PAYMENT_ID, amount: 100, method: "Cash", reason: "Yanlış tutar",
    status, requestedBy: "u1", requestedAt: "2026-10-13T10:00:00Z", decidedBy: null, decidedAt: null,
    slipNumber: null, billCancelled: false, ...extra,
  };
}

function routes({ summary, requests = [], post = {}, approver = false, receipt = null }) {
  const base = `/api/v1/terminals/${TERMINAL_ID}/billing`;
  return [
    { test: (url) => url.endsWith("/api/v1/auth/session/current"), body: { terminalId: TERMINAL_ID, userId: "u2", capabilities: approver ? ["payments.refund.approve"] : [] } },
    { test: (url) => url.endsWith("/tenders/"), body: summary },
    { test: (url) => url.includes("/cash-sessions/active"), status: 404 },
    ...(receipt ? [{ test: (url) => url.endsWith("/receipt"), body: receipt }] : []),
    { test: (url) => url.endsWith("/adjustments"), body: { adjustments: [], summary: null } },
    { test: (url, init) => url.endsWith(`${base}/bills/${BILL_ID}/cancel`) && init?.method === "POST", ...(post.cancel ?? { body: {} }) },
    { test: (url, init) => url.endsWith(`${base}/bills/${BILL_ID}/refund-requests`) && init?.method === "POST", ...(post.request ?? { body: request("Requested") }) },
    { test: (url, init) => url.endsWith("/approve") && init?.method === "POST", ...(post.approve ?? { body: request("Completed") }) },
    { test: (url, init) => url.endsWith("/reject") && init?.method === "POST", body: request("Rejected") },
    { test: (url, init) => url.endsWith("/complete") && init?.method === "POST", ...(post.complete ?? { body: request("Completed") }) },
    { test: (url, init) => url.split("?")[0].endsWith(`${base}/refund-requests`) && (init?.method ?? "GET") === "GET", body: requests },
  ];
}

async function open(routeSet) {
  window.history.replaceState({}, "", `/?billId=${BILL_ID}`);
  const fetchMock = installFetchRouter(routeSet);
  await loadApp(htmlPath, scriptPath);
  return fetchMock;
}

const app = () => document.getElementById("app");

function posted(fetchMock, suffix) {
  const call = fetchMock.mock.calls.find(([url, init]) => url.endsWith(suffix) && init?.method === "POST");
  return call ? { url: call[0], body: call[1].body ? JSON.parse(call[1].body) : null } : null;
}

function clickTwice(selector) {
  document.querySelector(selector).click();
  document.querySelector(selector).click();
}

function reasonKey(selector) {
  if (selector === "#cancel-reason") return "cancel";
  const refund = selector.match(/data-refund-reason="([^"]+)"/);
  if (refund) return "refund:" + refund[1];
  const note = selector.match(/data-refund-note="([^"]+)"/);
  return note ? "note:" + note[1] : null;
}

function type(selector, value) {
  const key = reasonKey(selector);
  if (key && !document.querySelector(selector)) {
    const select = document.querySelector('[data-reason-select="' + key + '"]');
    select.value = "Diğer";
    select.dispatchEvent(new Event("change", { bubbles: true }));
  }
  const input = document.querySelector(selector);
  input.value = value;
  input.dispatchEvent(new Event("input", { bubbles: true }));
}

describe("split-payment.js cancel and refund", () => {
  beforeEach(() => vi.resetModules());
  afterEach(() => {
    vi.unstubAllGlobals();
    document.body.innerHTML = "";
  });

  it.each([
    ["request", paidSummary, [], '[data-refund-action="request"]', "İade istemek için bir gerekçe seçin ya da yazın.", '[data-refund-reason="' + PAYMENT_ID + '"]'],
    ["reject", paidSummary, [request("Requested")], '[data-refund-action="reject"]', "Reddetmek için ret gerekçesini seçin ya da yazın.", '[data-refund-note="' + REQUEST_ID + '"]'],
    ["complete", paidSummary, [request("AwaitingManualRefund")], '[data-refund-action="complete"]', "İadeyi tamamlamak için fiş numarasını yazın.", '[data-refund-slip="' + REQUEST_ID + '"]'],
  ])("says why the %s button is off and drops the sentence when the missing text is typed", async (_name, summary, requests, buttonSelector, sentence, fieldSelector) => {
    await open(routes({ summary, requests }));
    await vi.waitFor(() => expect(document.querySelector(buttonSelector)).not.toBeNull());
    const button = () => document.querySelector(buttonSelector);

    expect(button().disabled).toBe(true);
    expect(button().nextElementSibling.hasAttribute("data-reason-hint")).toBe(true);
    expect(button().nextElementSibling.textContent).toBe(sentence);
    expect(button().getAttribute("aria-describedby")).toBe(button().nextElementSibling.id);

    type(fieldSelector, "Yanlış tutar");

    expect(button().disabled).toBe(false);
    expect(button().nextElementSibling?.hasAttribute("data-reason-hint") ?? false).toBe(false);
    expect(button().hasAttribute("aria-describedby")).toBe(false);
  });

  it("keeps one sentence per row under the right button, brings it back when the text is cleared and shows none while a request is being sent", async () => {
    const second = "55555555-5555-5555-5555-555555555555";
    const twoPaid = { ...paidSummary, allocations: [...paidSummary.allocations, { allocationId: "a2", paymentId: second, amount: 40, paymentStatus: "Approved" }] };
    const fetchMock = await open(routes({ summary: twoPaid, requests: [], post: { request: { delayMs: 60, body: request("Requested") } } }));
    await vi.waitFor(() => expect(document.querySelectorAll('[data-refund-action="request"]')).toHaveLength(2));
    const buttons = () => [...document.querySelectorAll('[data-refund-action="request"]')];
    const hints = () => document.querySelectorAll("[data-reason-hint]");

    expect(hints()).toHaveLength(2);
    expect(new Set([...hints()].map((node) => node.id)).size).toBe(2);
    buttons().forEach((button) => expect(button.getAttribute("aria-describedby")).toBe(button.nextElementSibling.id));
    expect([...hints()].every((node) => node.getAttribute("role") === "status" && node.className === "sp-hint")).toBe(true);

    type('[data-refund-reason="' + PAYMENT_ID + '"]', "Yanlış tutar");
    expect(hints()).toHaveLength(1);
    expect(buttons()[1].nextElementSibling.id).toBe(buttons()[1].getAttribute("aria-describedby"));

    type('[data-refund-reason="' + PAYMENT_ID + '"]', "");
    expect(hints()).toHaveLength(2);

    type('[data-refund-reason="' + PAYMENT_ID + '"]', "Yanlış tutar");
    document.querySelector('[data-refund-action="request"][data-payment-id="' + PAYMENT_ID + '"]').click();
    await vi.waitFor(() => expect(buttons().every((button) => button.disabled)).toBe(true));
    expect(hints()).toHaveLength(0);
    await vi.waitFor(() => expect(posted(fetchMock, "/refund-requests")).not.toBeNull());
  });

  it("lets a sentence under a button inside a payment or request row take a line of its own", () => {
    const css = readFileSync(resolve(pageDir, "split-payment.css"), "utf8");
    expect(css).toMatch(/\.sp-line\s*\{\s*flex-wrap:\s*wrap;\s*\}/);
    expect(css).toMatch(/\.sp-line \.sp-hint\s*\{[^}]*flex-basis:\s*100%/);
  });

  it("offers approve and reject only on the requests the server says the caller may decide", async () => {
    await open(routes({
      summary: paidSummary,
      requests: [request("Requested", { requestId: "own", mayDecide: false }), request("Requested", { requestId: "other", mayDecide: true })],
    }));
    await vi.waitFor(() => expect(document.querySelector('[data-refund-action="approve"]')).not.toBeNull());

    expect([...document.querySelectorAll('[data-refund-action="approve"]')].map((node) => node.getAttribute("data-request-id"))).toEqual(["other"]);
    expect([...document.querySelectorAll('[data-refund-action="reject"]')].map((node) => node.getAttribute("data-request-id"))).toEqual(["other"]);
    expect(app().textContent).toContain("Başka bir yetkili onaylamalı.");
  });

  it.each([
    [false, false, "Kart çekildi bildirimini siz yaptınız"],
    [true, true, "Onayla: kart çekildi"],
  ])("shows the card-charged approval of the caller's own claim only when the server says it may decide (mayDecide %s)", async (mayDecide, approvable) => {
    const pending = { confirmationId: "c1", slipNumber: "FIS-1", amount: 100, requestedBy: "u2", requestedAt: "2026-10-13T10:00:00Z", mayDecide };
    await open(routes({
      summary: { ...unpaidSummary, unsettledPayment: { paymentId: PAYMENT_ID, status: "Unknown", reason: "x", pendingConfirmation: pending } },
    }));
    await vi.waitFor(() => expect(document.getElementById("pending-confirmation")).not.toBeNull());

    expect(document.getElementById("approve-confirmation") !== null).toBe(approvable);
    expect(document.getElementById("reject-confirmation").textContent).toBe("Bildirimi geri çek");
  });

  it("asks for a refund of an approved payment with the typed reason", async () => {
    const fetchMock = await open(routes({ summary: paidSummary }));
    await vi.waitFor(() => expect(app().textContent).toContain("Hesap Ödendi"));
    await vi.waitFor(() => expect(document.querySelector('[data-refund-action="request"]')).not.toBeNull());

    type(`[data-refund-reason="${PAYMENT_ID}"]`, "Müşteri fazla ödedi");
    document.querySelector('[data-refund-action="request"]').click();

    await vi.waitFor(() => expect(posted(fetchMock, "/refund-requests")).not.toBeNull());
    expect(posted(fetchMock, "/refund-requests").body).toEqual({ paymentId: PAYMENT_ID, reason: "Müşteri fazla ödedi" });
    await vi.waitFor(() => expect(app().textContent).toContain("İade isteği gönderildi"));
  });

  it("retries a refund request that hit a server fault under the same idempotency key", async () => {
    const routeSet = routes({ summary: paidSummary, post: { request: { status: 500, body: {} } } });
    const requestUrl = `/api/v1/terminals/${TERMINAL_ID}/billing/bills/${BILL_ID}/refund-requests`;
    const refundRoute = routeSet.find((route) => route.test(requestUrl, { method: "POST" }));
    const fetchMock = await open(routeSet);
    await vi.waitFor(() => expect(document.querySelector('[data-refund-action="request"]')).not.toBeNull());
    type(`[data-refund-reason="${PAYMENT_ID}"]`, "Müşteri fazla ödedi");

    document.querySelector('[data-refund-action="request"]').click();
    await vi.waitFor(() => expect(app().textContent).toContain("Sunucu tarafında bir sorun"));
    refundRoute.status = 200;
    refundRoute.body = request("Requested");
    document.querySelector('[data-refund-action="request"]').click();
    await vi.waitFor(() => expect(app().textContent).toContain("İade isteği gönderildi"));

    const keys = fetchMock.mock.calls
      .filter(([url, init]) => url.endsWith("/refund-requests") && init?.method === "POST")
      .map(([, init]) => init.headers["X-Idempotency-Key"]);
    expect(keys).toHaveLength(2);
    expect(keys[0]).toBeTruthy();
    expect(keys[1]).toBe(keys[0]);
  });

  it("cancels an unpaid bill with the reason and shows it as cancelled", async () => {
    const fetchMock = await open(routes({ summary: unpaidSummary }));
    await vi.waitFor(() => expect(document.querySelector('[data-reason-select="cancel"]')).not.toBeNull());

    type("#cancel-reason", "Müşteri vazgeçti");
    clickTwice('[data-refund-action="cancel"]');

    await vi.waitFor(() => expect(app().textContent).toContain("Hesap İptal Edildi"));
    expect(posted(fetchMock, "/cancel").body).toEqual({ reason: "Müşteri vazgeçti" });
  });

  it("offers no cancel for a bill that already has money on it", async () => {
    await open(routes({ summary: { ...paidSummary, remainingAmount: 40, allocatedTotal: 60 } }));
    await vi.waitFor(() => expect(app().textContent).toContain("Tahsilat"));

    expect(document.querySelector('[data-reason-select="cancel"]')).toBeNull();
    expect(document.querySelector('[data-refund-action="cancel"]')).toBeNull();
  });

  it("shows the Turkish server message when the cancel is refused, never a raw status", async () => {
    await open(routes({
      summary: unpaidSummary,
      post: { cancel: { status: 409, body: { error: { code: "BILL_HAS_PAYMENT", message: "Bu hesapta ödeme var; iptal etmeden önce ödeme iade edilmeli." } } } },
    }));
    await vi.waitFor(() => expect(document.querySelector('[data-reason-select="cancel"]')).not.toBeNull());

    type("#cancel-reason", "Deneme");
    clickTwice('[data-refund-action="cancel"]');

    await vi.waitFor(() => expect(app().textContent).toContain("önce ödeme iade edilmeli"));
    expect(app().textContent).not.toContain("409");
  });

  it("lets an approver reject a waiting request with a note", async () => {
    const fetchMock = await open(routes({ summary: paidSummary, requests: [request("Requested")] }));
    await vi.waitFor(() => expect(document.querySelector('[data-refund-action="approve"]')).not.toBeNull());
    expect(app().textContent).toContain("Onay bekliyor");

    type(`[data-refund-note="${REQUEST_ID}"]`, "Gerekçe yetersiz");
    document.querySelector('[data-refund-action="reject"]').click();
    await vi.waitFor(() => expect(posted(fetchMock, "/reject")).not.toBeNull());
    expect(posted(fetchMock, "/reject").body).toEqual({ note: "Gerekçe yetersiz" });
  });

  it("lets an approver approve a waiting request", async () => {
    const fetchMock = await open(routes({ summary: paidSummary, requests: [request("Requested")] }));
    await vi.waitFor(() => expect(document.querySelector('[data-refund-action="approve"]')).not.toBeNull());

    clickTwice('[data-refund-action="approve"]');

    await vi.waitFor(() => expect(posted(fetchMock, "/approve")).not.toBeNull());
    expect(posted(fetchMock, "/approve").url).toContain(`/refund-requests/${REQUEST_ID}/approve`);
  });

  it.each([
    ["Cash", null, "₺100,00 iade edildi. Parayı müşteriye geri verin."],
    ["ExternalCard", "IF-7781", "₺100,00 iade edildi. Kart iadesi banka POS cihazında yapıldı; iade fişi: IF-7781."],
    ["Eft", null, "₺100,00 iade edildi. Havale iadesi kaydedildi."],
    ["Card", "IF-9001", "₺100,00 iade edildi. Kart iadesi banka POS cihazında yapıldı; iade fişi: IF-9001."],
  ])("says the refund is done, with the amount and the %s note, when the approval closed the bill", async (method, slipNumber, sentence) => {
    await open(routes({
      summary: paidSummary, requests: [request("Requested")],
      post: { approve: { body: request("Completed", { billCancelled: true, method, slipNumber }) } },
    }));
    await vi.waitFor(() => expect(document.querySelector('[data-refund-action="approve"]')).not.toBeNull());

    clickTwice('[data-refund-action="approve"]');

    await vi.waitFor(() => expect(app().textContent).toContain("İade Tamamlandı"));
    expect(app().textContent).toContain(sentence);
    expect(app().textContent).toContain("Hesap iade sonrası kapandı.");
    expect(app().textContent).not.toContain("Hesap İptal Edildi");
    expect(app().textContent).not.toContain("iptal edildi");
    expect(app().querySelector("a.sp-btn").textContent).toBe("Bekleyen hesaplara dön");
  });

  it("keeps the cancelled screen for a real cancel even when the answer also says the bill closed", async () => {
    await open(routes({ summary: unpaidSummary, post: { cancel: { body: { billCancelled: true } } } }));
    await vi.waitFor(() => expect(document.querySelector('[data-reason-select="cancel"]')).not.toBeNull());

    type("#cancel-reason", "Müşteri vazgeçti");
    clickTwice('[data-refund-action="cancel"]');

    await vi.waitFor(() => expect(app().textContent).toContain("Hesap İptal Edildi"));
    expect(app().textContent).not.toContain("İade Tamamlandı");
  });

  it.each([
    ["adds the bill's earlier completed refunds to the last one", [request("Completed", { requestId: "55555555-5555-5555-5555-555555555555", amount: 40 }), request("Requested", { amount: 60 })], "₺100,00 iade edildi."],
    ["ignores other bills' and unfinished refunds", [request("Completed", { billId: "99999999-9999-9999-9999-999999999999", requestId: "66666666-6666-6666-6666-666666666666", amount: 500 }), request("Rejected", { requestId: "77777777-7777-7777-7777-777777777777", amount: 30 }), request("Requested", { amount: 60 })], "₺60,00 iade edildi."],
  ])("the refund screen %s", async (_name, requests, sentence) => {
    await open(routes({
      summary: paidSummary, requests,
      post: { approve: { body: request("Completed", { billCancelled: true, amount: 60 }) } },
    }));
    await vi.waitFor(() => expect(document.querySelector('[data-refund-action="approve"]')).not.toBeNull());

    clickTwice('[data-refund-action="approve"]');

    await vi.waitFor(() => expect(app().textContent).toContain(sentence));
  });

  it("counts the last refund once when the list shows it completed by the time the screen is built", async () => {
    const requests = [request("Completed", { requestId: "55555555-5555-5555-5555-555555555555", amount: 40 }), request("Requested", { amount: 60 })];
    const fetchMock = await open(routes({
      summary: paidSummary, requests,
      post: { approve: { body: request("Completed", { billCancelled: true, amount: 60 }) } },
    }));
    await vi.waitFor(() => expect(document.querySelector('[data-refund-action="approve"]')).not.toBeNull());
    document.querySelector('[data-refund-action="approve"]').click();
    requests[1].status = "Completed";
    document.querySelector('[data-refund-action="approve"]').click();

    await vi.waitFor(() => expect(app().textContent).toContain("₺100,00 iade edildi."));
    expect(fetchMock.mock.calls.some(([url]) => url.endsWith(`/billing/refund-requests?billId=${BILL_ID}`))).toBe(true);
  });

  it("still shows the refund screen with the last refund's amount when the list cannot be read at that moment", async () => {
    let offline = false;
    await open([
      { test: (url) => { if (offline && url.split("?")[0].endsWith("/billing/refund-requests")) throw new Error("offline"); return false; } },
      ...routes({
        summary: paidSummary, requests: [request("Requested", { amount: 60 })],
        post: { approve: { body: request("Completed", { billCancelled: true, amount: 60 }) } },
      }),
    ]);
    await vi.waitFor(() => expect(document.querySelector('[data-refund-action="approve"]')).not.toBeNull());
    document.querySelector('[data-refund-action="approve"]').click();
    offline = true;
    document.querySelector('[data-refund-action="approve"]').click();

    await vi.waitFor(() => expect(app().textContent).toContain("İade Tamamlandı"));
    expect(app().textContent).toContain("₺60,00 iade edildi.");
    expect(app().textContent).toContain("Önceki iadelerin toplamı okunamadı.");
  });

  it("keeps the last refund's amount when the list answers with an error", async () => {
    let failing = false;
    await open([
      { test: (url) => failing && url.split("?")[0].endsWith("/billing/refund-requests"), status: 500, body: [request("Completed", { requestId: "55555555-5555-5555-5555-555555555555", amount: 40 })] },
      ...routes({
        summary: paidSummary, requests: [request("Requested", { amount: 60 })],
        post: { approve: { body: request("Completed", { billCancelled: true, amount: 60 }) } },
      }),
    ]);
    await vi.waitFor(() => expect(document.querySelector('[data-refund-action="approve"]')).not.toBeNull());
    document.querySelector('[data-refund-action="approve"]').click();
    failing = true;
    document.querySelector('[data-refund-action="approve"]').click();

    await vi.waitFor(() => expect(app().textContent).toContain("İade Tamamlandı"));
    await new Promise((resolve) => setTimeout(resolve, 30));
    expect(app().textContent).toContain("₺60,00 iade edildi.");
    expect(app().textContent).toContain("Önceki iadelerin toplamı okunamadı.");
    expect(app().textContent).not.toContain("₺100,00");
  });

  it("adds no amount from the list when the answer carries none", async () => {
    const requests = [request("Completed", { requestId: "55555555-5555-5555-5555-555555555555", amount: 40 }), request("Requested")];
    const fetchMock = await open(routes({
      summary: paidSummary, requests,
      post: { approve: { body: request("Completed", { billCancelled: true, amount: undefined }) } },
    }));
    await vi.waitFor(() => expect(document.querySelector('[data-refund-action="approve"]')).not.toBeNull());

    clickTwice('[data-refund-action="approve"]');

    await vi.waitFor(() => expect(app().textContent).toContain("İade Tamamlandı"));
    await new Promise((resolve) => setTimeout(resolve, 30));
    expect(app().textContent).not.toContain("iade edildi.");
    expect(app().textContent).not.toContain("₺");
    expect(fetchMock.mock.calls.some(([url]) => url.includes("/billing/refund-requests?billId="))).toBe(false);
  });

  it("names no amount when the answer carries none", async () => {
    await open(routes({
      summary: paidSummary, requests: [request("Requested")],
      post: { approve: { body: request("Completed", { billCancelled: true, amount: undefined }) } },
    }));
    await vi.waitFor(() => expect(document.querySelector('[data-refund-action="approve"]')).not.toBeNull());

    clickTwice('[data-refund-action="approve"]');

    await vi.waitFor(() => expect(app().textContent).toContain("İade Tamamlandı"));
    expect(app().textContent).not.toContain("₺0,00");
    expect(app().textContent).toContain("Parayı müşteriye geri verin. Hesap iade sonrası kapandı.");
  });

  it("says the refund is done when the card refund's slip number closes the bill", async () => {
    await open(routes({
      summary: paidSummary,
      requests: [request("AwaitingManualRefund", { method: "ExternalCard" })],
      post: { complete: { body: request("Completed", { billCancelled: true, method: "ExternalCard", slipNumber: "IF-7781" }) } },
    }));
    await vi.waitFor(() => expect(document.querySelector('[data-refund-slip]')).not.toBeNull());

    type(`[data-refund-slip="${REQUEST_ID}"]`, "IF-7781");
    clickTwice('[data-refund-action="complete"]');

    await vi.waitFor(() => expect(app().textContent).toContain("İade Tamamlandı"));
    expect(app().textContent).toContain("iade fişi: IF-7781");
    expect(app().textContent).not.toContain("Hesap İptal Edildi");
  });

  it("offers a refund only for approved payments that have no open request", async () => {
    const refunded = {
      ...paidSummary,
      allocations: [
        { allocationId: "a1", paymentId: PAYMENT_ID, amount: 100, paymentStatus: "Refunded" },
        { allocationId: "a2", paymentId: "55555555-5555-5555-5555-555555555555", amount: 50, paymentStatus: "Approved" },
      ],
    };
    await open(routes({
      summary: refunded,
      requests: [request("Requested", { paymentId: "55555555-5555-5555-5555-555555555555" })],
    }));
    await vi.waitFor(() => expect(document.querySelector('[data-refund-action="approve"]')).not.toBeNull());

    expect(document.querySelector('[data-refund-action="request"]')).toBeNull();
  });

  it("lists only the refund requests of this bill", async () => {
    await open(routes({
      summary: paidSummary,
      requests: [request("Requested", { billId: "99999999-9999-9999-9999-999999999999", reason: "Başka hesabın isteği" })],
    }));
    await vi.waitFor(() => expect(app().textContent).toContain("Hesap Ödendi"));
    await vi.waitFor(() => expect(document.querySelector('[data-refund-action="request"]')).not.toBeNull());

    expect(app().textContent).not.toContain("Başka hesabın isteği");
  });

  it("completes a card refund with the slip number", async () => {
    const fetchMock = await open(routes({ summary: paidSummary, requests: [request("AwaitingManualRefund", { method: "Card" })] }));
    await vi.waitFor(() => expect(document.querySelector('[data-refund-action="complete"]')).not.toBeNull());
    expect(app().textContent).toContain("Elle iade bekliyor");

    type(`[data-refund-slip="${REQUEST_ID}"]`, "POS-4471");
    document.querySelector('[data-refund-action="complete"]').click();

    await vi.waitFor(() => expect(posted(fetchMock, "/complete")).not.toBeNull());
    expect(posted(fetchMock, "/complete").body).toEqual({ slipNumber: "POS-4471", note: null });
  });

  function pickReason(key, value) {
    const select = document.querySelector('[data-reason-select="' + key + '"]');
    select.value = value;
    select.dispatchEvent(new Event("change", { bubbles: true }));
  }

  const cancelApproved = () => document.querySelector('[data-refund-action="cancel-approved"]');

  it.each(["Card", "Eft"])("lets an approver cancel an approved %s refund with a reason and a second tap", async (method) => {
    const fetchMock = await open(routes({ summary: paidSummary, approver: true, requests: [request("AwaitingManualRefund", { method })] }));
    await vi.waitFor(() => expect(cancelApproved()).not.toBeNull());
    expect(cancelApproved().disabled).toBe(true);

    pickReason("note:" + REQUEST_ID, "İkram");
    expect(cancelApproved().disabled).toBe(false);
    cancelApproved().click();
    expect(posted(fetchMock, "/reject")).toBeNull();
    expect(app().textContent).toContain("Evet, onaylı iadeyi iptal et");
    cancelApproved().click();

    await vi.waitFor(() => expect(posted(fetchMock, "/reject")).not.toBeNull());
    expect(posted(fetchMock, "/reject").body).toEqual({ note: "İkram" });
    await vi.waitFor(() => expect(app().textContent).toContain("Onaylı iade iptal edildi; para iade edilmedi. Hesap yeniden kapatılabilir."));
  });

  it("sends a reason typed under Diğer and enables the cancel only while it is filled", async () => {
    const fetchMock = await open(routes({ summary: paidSummary, approver: true, requests: [request("AwaitingManualRefund", { method: "Card" })] }));
    await vi.waitFor(() => expect(cancelApproved()).not.toBeNull());

    type(`[data-refund-note="${REQUEST_ID}"]`, "Elle yazılan neden");
    expect(cancelApproved().disabled).toBe(false);
    type(`[data-refund-note="${REQUEST_ID}"]`, "  ");
    expect(cancelApproved().disabled).toBe(true);
    type(`[data-refund-note="${REQUEST_ID}"]`, "Elle yazılan neden");
    clickTwice('[data-refund-action="cancel-approved"]');

    await vi.waitFor(() => expect(posted(fetchMock, "/reject")).not.toBeNull());
    expect(posted(fetchMock, "/reject").body).toEqual({ note: "Elle yazılan neden" });
  });

  it("drops the second-tap question when a typed reason changes", async () => {
    const fetchMock = await open(routes({ summary: paidSummary, approver: true, requests: [request("AwaitingManualRefund", { method: "Card" })] }));
    await vi.waitFor(() => expect(cancelApproved()).not.toBeNull());
    type(`[data-refund-note="${REQUEST_ID}"]`, "Birinci neden");
    cancelApproved().click();
    expect(app().textContent).toContain("Evet, onaylı iadeyi iptal et");

    type(`[data-refund-note="${REQUEST_ID}"]`, "İkinci neden");

    expect(app().textContent).not.toContain("Evet, onaylı iadeyi iptal et");
    expect(document.querySelector(`[data-refund-note="${REQUEST_ID}"]`).value).toBe("İkinci neden");
    expect(posted(fetchMock, "/reject")).toBeNull();
  });

  it("does not carry the reason chosen for a rejection over to the cancel of the same request once it was approved", async () => {
    const requests = [request("Requested", { method: "Card" })];
    await open(routes({ summary: paidSummary, approver: true, requests, post: { approve: { body: request("AwaitingManualRefund", { method: "Card" }) } } }));
    await vi.waitFor(() => expect(document.querySelector('[data-refund-action="approve"]')).not.toBeNull());
    pickReason("note:" + REQUEST_ID, "İkram");
    requests[0] = request("AwaitingManualRefund", { method: "Card" });
    clickTwice('[data-refund-action="approve"]');

    await vi.waitFor(() => expect(cancelApproved()).not.toBeNull());
    expect(cancelApproved().disabled).toBe(true);
    expect(document.querySelector('[data-reason-select="note:' + REQUEST_ID + '"]').value).toBe("");
  });

  it("drops the second-tap question when the reason changes", async () => {
    const fetchMock = await open(routes({ summary: paidSummary, approver: true, requests: [request("AwaitingManualRefund", { method: "Card" })] }));
    await vi.waitFor(() => expect(cancelApproved()).not.toBeNull());
    pickReason("note:" + REQUEST_ID, "İkram");
    cancelApproved().click();
    expect(app().textContent).toContain("Evet, onaylı iadeyi iptal et");

    pickReason("note:" + REQUEST_ID, "");

    expect(app().textContent).not.toContain("Evet, onaylı iadeyi iptal et");
    expect(cancelApproved().disabled).toBe(true);
    expect(posted(fetchMock, "/reject")).toBeNull();
  });

  it("offers no cancel of an approved refund without the approve permission, to someone who must not decide it, or once it is completed", async () => {
    await open(routes({ summary: paidSummary, requests: [request("AwaitingManualRefund", { method: "Card" })] }));
    await vi.waitFor(() => expect(document.querySelector('[data-refund-action="complete"]')).not.toBeNull());
    expect(cancelApproved()).toBeNull();
    expect(app().textContent).not.toContain("Onaylı iadeyi iptal et");

    document.body.innerHTML = "";
    vi.resetModules();
    await open(routes({ summary: paidSummary, approver: true, requests: [request("AwaitingManualRefund", { method: "Card", mayDecide: false })] }));
    await vi.waitFor(() => expect(document.querySelector('[data-refund-action="complete"]')).not.toBeNull());
    expect(cancelApproved()).toBeNull();
    expect(app().textContent).toContain("Başka bir yetkili onaylamalı.");

    document.body.innerHTML = "";
    vi.resetModules();
    await open(routes({ summary: paidSummary, approver: true, requests: [request("Completed", { method: "Card" })] }));
    await vi.waitFor(() => expect(app().textContent).toContain("Tamamlandı"));
    expect(cancelApproved()).toBeNull();
  });

  it("completes a transfer refund without a slip field and sends no slip number", async () => {
    const fetchMock = await open(routes({ summary: paidSummary, requests: [request("AwaitingManualRefund", { method: "Eft" })] }));
    await vi.waitFor(() => expect(document.querySelector('[data-refund-action="complete"]')).not.toBeNull());

    expect(document.querySelector("[data-refund-slip]")).toBeNull();
    expect(app().textContent).toContain("Havale / EFT");
    expect(app().textContent).toContain("fiş numarası gerekmez");
    document.querySelector('[data-refund-action="complete"]').click();

    await vi.waitFor(() => expect(posted(fetchMock, "/complete")).not.toBeNull());
    expect(posted(fetchMock, "/complete").body).toEqual({ slipNumber: null, note: null });
  });

  it("names the method and, for repeated methods, the payment order on every refund request card", async () => {
    const pay = (id, amount, method) => ({ allocationId: "a" + id, paymentId: "p" + id, amount, paymentStatus: "Approved", method });
    await open(routes({
      summary: { ...paidSummary, allocations: [pay(1, 85, "Cash"), pay(2, 85, "Cash"), pay(3, 50, "Eft")] },
    }));
    await vi.waitFor(() => expect(document.querySelector('[data-refund-action="request"]')).not.toBeNull());

    const field = [...document.querySelectorAll(".sp-field")].find((node) => node.querySelector(".sp-field-label")?.textContent === "İade iste");
    expect([...field.querySelectorAll(".sp-line-method")].map((node) => node.textContent)).toEqual([
      "Nakit · ₺85,00 · 1. ödeme", "Nakit · ₺85,00 · 2. ödeme", "Havale / EFT · ₺50,00",
    ]);
    expect([...field.querySelectorAll("[data-reason-select]")].map((node) => node.getAttribute("aria-label"))).toEqual([
      "İade gerekçesi (Nakit · ₺85,00 · 1. ödeme)", "İade gerekçesi (Nakit · ₺85,00 · 2. ödeme)", "İade gerekçesi (Havale / EFT · ₺50,00)",
    ]);
  });

  it("keeps the payment order stable when an earlier payment of the same method was already refunded", async () => {
    const pay = (id, status) => ({ allocationId: "a" + id, paymentId: "p" + id, amount: 85, paymentStatus: status, method: "Cash" });
    await open(routes({ summary: { ...paidSummary, allocations: [pay(1, "Refunded"), pay(2, "Approved"), pay(3, "Approved")] } }));
    await vi.waitFor(() => expect(document.querySelector('[data-refund-action="request"]')).not.toBeNull());

    expect([...document.querySelectorAll(".sp-line-method")].map((node) => node.textContent).filter((text) => text.includes("ödeme"))).toEqual([
      "Nakit · ₺85,00 · 2. ödeme", "Nakit · ₺85,00 · 3. ödeme",
    ]);
  });

  it("names every method the server can send and marks a self-approved request", async () => {
    await open(routes({
      summary: paidSummary,
      requests: [
        request("Completed", { requestId: "r-cash", method: "Cash" }),
        request("Completed", { requestId: "r-card", method: "Card" }),
        request("Completed", { requestId: "r-eft", method: "Eft", selfApproved: true }),
        request("Completed", { requestId: "r-acc", method: "Account" }),
      ],
    }));
    await vi.waitFor(() => expect(app().textContent).toContain("Havale / EFT"));

    const text = app().textContent;
    const refundNames = [...document.querySelectorAll(".sp-line-method")].map((node) => node.textContent.split(" · ")[1]).filter(Boolean);
    expect(refundNames).toEqual(["Nakit", "Kart", "Havale / EFT", "Cari hesap"]);
    expect(text.match(/Kendi onayı/g)).toHaveLength(1);
    expect(text).not.toContain("Bilinmiyor");
  });

  it("explains a refused self decision with a fixed sentence, never the server text", async () => {
    await open(routes({
      summary: paidSummary,
      requests: [request("Requested")],
      post: { approve: { status: 403, body: { error: { code: "SELF_DECISION", message: "raw english text" } } } },
    }));
    await vi.waitFor(() => expect(document.querySelector('[data-refund-action="approve"]')).not.toBeNull());

    document.querySelector('[data-refund-action="approve"]').click();
    await vi.waitFor(() => expect(document.querySelector('[data-refund-action="approve"]')).not.toBeNull());
    document.querySelector('[data-refund-action="approve"]').click();

    await vi.waitFor(() => expect(app().textContent).toContain("Yönetici kendi talebini onaylayabilir"));
    expect(app().textContent).not.toContain("raw english text");
  });
});

describe("split-payment.js after a part refund", () => {
  beforeEach(() => vi.resetModules());
  afterEach(() => {
    vi.unstubAllGlobals();
    document.body.innerHTML = "";
  });

  const partlyRefunded = { ...paidSummary, allocations: [{ allocationId: "a1", paymentId: PAYMENT_ID, amount: 100, paymentStatus: "PartiallyRefunded" }] };
  const completed = (amount, extra = {}) => request("Completed", { requestId: crypto.randomUUID(), amount, ...extra });

  it("still offers the refund of a partly refunded payment, names what is left and asks under the same payment", async () => {
    const fetchMock = await open(routes({ summary: partlyRefunded, requests: [completed(40), completed(10, { paymentId: "other" })] }));
    await vi.waitFor(() => expect(document.querySelector('[data-refund-action="request"]')).not.toBeNull());

    expect(document.querySelector(".sp-line-method").textContent).toBe("₺100,00 · kalan ₺60,00");
    type(`[data-refund-reason="${PAYMENT_ID}"]`, "Müşteri fazla ödedi");
    document.querySelector('[data-refund-action="request"]').click();

    await vi.waitFor(() => expect(posted(fetchMock, "/refund-requests")).not.toBeNull());
    expect(posted(fetchMock, "/refund-requests").body).toEqual({ paymentId: PAYMENT_ID, reason: "Müşteri fazla ödedi" });
  });

  it("names no remainder on a payment nothing was refunded from and offers nothing on a fully refunded one", async () => {
    await open(routes({ summary: paidSummary }));
    await vi.waitFor(() => expect(document.querySelector('[data-refund-action="request"]')).not.toBeNull());
    expect(document.querySelector(".sp-line-method").textContent).not.toContain("kalan");

    document.body.innerHTML = "";
    vi.resetModules();
    const refunded = { ...paidSummary, allocations: [{ allocationId: "a1", paymentId: PAYMENT_ID, amount: 100, paymentStatus: "Refunded" }] };
    await open(routes({ summary: refunded, requests: [completed(100)], receipt: { status: "Paid", items: [] } }));
    await vi.waitFor(() => expect(document.querySelector(".sp-subtitle")?.textContent).toBe("Bu hesabın tamamı tahsil edildi; ₺100,00 iade edildi."));
    expect(document.querySelector('[data-refund-action="request"]')).toBeNull();
  });

  it.each([
    ["a closed bill with completed refunds says how much was refunded", "Paid", [completed(40), completed(10)], "Bu hesabın tamamı tahsil edildi; ₺50,00 iade edildi."],
    ["a closed bill whose refunds were rejected or are still open says nothing of a refund", "Paid", [request("Rejected")], "Bu hesabın tamamı tahsil edildi."],
    ["a bill that is not closed keeps the plain sentence", "Open", [completed(40)], "Bu hesabın tamamı tahsil edildi."],
  ])("%s", async (_name, billStatus, requests, sentence) => {
    await open(routes({ summary: partlyRefunded, requests, receipt: { status: billStatus, items: [] } }));
    await vi.waitFor(() => expect(document.querySelector(".sp-subtitle")).not.toBeNull());
    await vi.waitFor(() => expect(document.querySelector(".sp-subtitle").textContent).toBe(sentence));
  });
});

describe("split-payment.js after a part refund, edge cases", () => {
  beforeEach(() => vi.resetModules());
  afterEach(() => {
    vi.unstubAllGlobals();
    document.body.innerHTML = "";
  });

  const SECOND_ID = "55555555-5555-5555-5555-555555555555";
  const partly = (id, amount, extra = {}) => ({ allocationId: "a-" + id, paymentId: id, amount, paymentStatus: "PartiallyRefunded", method: "Cash", ...extra });
  const done = (paymentId, amount, extra = {}) => request("Completed", { requestId: crypto.randomUUID(), paymentId, amount, ...extra });
  const summaryOf = (...allocations) => ({ ...paidSummary, allocations });

  it("names each payment's own remainder beside its order number, and the label of the reason field says the same", async () => {
    await open(routes({
      summary: summaryOf(partly(PAYMENT_ID, 100), partly(SECOND_ID, 100)),
      requests: [done(PAYMENT_ID, 40), done(SECOND_ID, 25)],
    }));
    await vi.waitFor(() => expect(document.querySelectorAll('[data-refund-action="request"]')).toHaveLength(2));

    expect([...document.querySelectorAll(".sp-line-method")].map((node) => node.textContent).filter((text) => text.includes("kalan"))).toEqual([
      "Nakit · ₺100,00 · 1. ödeme · kalan ₺60,00", "Nakit · ₺100,00 · 2. ödeme · kalan ₺75,00",
    ]);
    expect([...document.querySelectorAll("[data-reason-select]")].map((node) => node.getAttribute("aria-label"))).toEqual([
      "İade gerekçesi (Nakit · ₺100,00 · 1. ödeme · kalan ₺60,00)", "İade gerekçesi (Nakit · ₺100,00 · 2. ödeme · kalan ₺75,00)",
    ]);
  });

  it("does not take a rejected or open request off the remainder and hides the block while one is open for the payment", async () => {
    await open(routes({
      summary: summaryOf(partly(PAYMENT_ID, 100), partly(SECOND_ID, 100)),
      requests: [done(PAYMENT_ID, 40), request("Rejected", { requestId: crypto.randomUUID(), amount: 30 }), request("Requested", { requestId: crypto.randomUUID(), paymentId: SECOND_ID, amount: 20 })],
    }));
    await vi.waitFor(() => expect(document.querySelector('[data-refund-action="request"]')).not.toBeNull());

    expect([...document.querySelectorAll(".sp-line-method")].map((node) => node.textContent).filter((text) => text.includes("kalan"))).toEqual(["Nakit · ₺100,00 · 1. ödeme · kalan ₺60,00"]);
    expect(document.querySelectorAll('[data-refund-action="request"]')).toHaveLength(1);
  });

  it("names no remainder when the refund list cannot be read for this caller", async () => {
    await open([
      { test: (url) => url.split("?")[0].endsWith("/refund-requests"), status: 403, body: {} },
      ...routes({ summary: summaryOf(partly(PAYMENT_ID, 100)) }),
    ]);
    await vi.waitFor(() => expect(document.querySelector('[data-refund-action="request"]')).not.toBeNull());

    expect(document.querySelector(".sp-line-method").textContent).toBe("Nakit · ₺100,00");
    expect(app().textContent).not.toContain("iade edildi.");
  });

  it.each([
    ["CustomerSatisfaction", "Bu hesap tahsilat ve ikramla kapandı; ₺40,00 iade edildi."],
    ["PromotionalOffer", "Bu hesap tahsilat ve indirimle kapandı; ₺40,00 iade edildi."],
  ])("keeps what closed the bill in the heading of a refunded bill (%s)", async (reason, sentence) => {
    const adjustment = { adjustmentId: "a1", adjustmentType: "DiscountAmount", isDeduction: true, amount: 10, reason };
    await open([
      { test: (url) => url.endsWith("/adjustments"), body: { adjustments: [adjustment], summary: null } },
      ...routes({ summary: summaryOf(partly(PAYMENT_ID, 100)), requests: [done(PAYMENT_ID, 40)], receipt: { status: "Paid", items: [] } }),
    ]);
    await vi.waitFor(() => expect(document.querySelector(".sp-subtitle")?.textContent).toBe(sentence));
  });

  it("names a refund of a single kuruş", async () => {
    await open(routes({ summary: summaryOf(partly(PAYMENT_ID, 100)), requests: [done(PAYMENT_ID, 0.01)], receipt: { status: "Paid", items: [] } }));
    await vi.waitFor(() => expect(document.querySelector(".sp-subtitle")?.textContent).toBe("Bu hesabın tamamı tahsil edildi; ₺0,01 iade edildi."));
  });
});
