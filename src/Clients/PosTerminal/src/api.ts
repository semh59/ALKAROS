import type {
  AccentPaletteResponse,
  ApiErrorBody,
  CatalogProduct,
  DisplaySessionStatus,
  DisplaySnapshot,
  LoginResponse,
  MutationResult,
  NfcOrderResult,
  OpenHelpRequest,
  PairingCompleted,
  PairingCreated,
  QnbConnectionTestResult,
  QnbCredentialStatus,
  QrBrandingResponse,
  RelayCredentialStatus,
  RuntimeConfiguration,
  SettingRecord,
  TableOrder,
  TokenTerminalCredentialStatus,
  UserLookupResult,
} from "./contracts";
import { sessionLockedText } from "./strings";

// V1-CDP-002/004: fetchIdleScreensaver's result — the content type decides
// whether CustomerDisplay.tsx renders an <img> or a <video>.
export interface IdleScreensaver {
  url: string;
  contentType: string;
}

// V1-CUI-012: fetchBusinessLogo's result — an object URL for the real,
// currently-set logo (or null when none is set), unlike
// CustomerDisplayScreensaverSettings.tsx's own screen, whose read endpoint
// requires a display session a manager's PosTerminal login does not have.
// GET /api/v1/qr/logo is deliberately public, so this screen CAN show the
// server's actual current state on every load, not just this session's own
// last upload.
export interface BusinessLogoPreview {
  url: string;
}

// V1-RMD-291: a session dropped on the server (expiry, revocation, a
// terminal reassigned) used to be handled ad hoc — Cashier.tsx caught it on
// some calls, six separate spots in workspace.tsx each showed their own
// 'unauthorized' text with no way back to the login screen, and
// pendingChecksApi.ts showed a message that never went anywhere. One place
// now owns it: whoever renders the login screen registers a callback once;
// `request()` calls it on every 401 from here on, from any workspace.
let onSessionExpired: (() => void) | null = null;
export function registerSessionExpiredHandler(handler: (() => void) | null): void {
  onSessionExpired = handler;
}

export function notifySessionExpired(): void {
  onSessionExpired?.();
}

export class ApiError extends Error {
  constructor(
    public readonly status: number,
    public readonly code: string,
    message: string,
    public readonly retryAfterSeconds?: number,
  ) {
    super(message);
  }
}

// V12-QRT-001: Cloudflare Tunnel has no server-side outage queue — a
// customer's request that arrives while the local connector is restarting
// (or the Host itself is mid-deploy) gets a bare 502/503/504 immediately,
// nothing is held or retried on the transport's behalf. Durability instead
// comes from here: a bounded, backed-off retry on the CLIENT, safe only
// because the caller passes an idempotent request (a stable, client-
// generated submission id the server treats as a dedupe key — see
// `NfcOrderingStore`'s `ux_orders_table_submission`) so a retry after a
// dropped response replays the same order instead of creating a second one.
// A definitive rejection (validation, conflict, business rule) is never in
// this set and always surfaces on the first attempt.
const RetryableStatuses = new Set([0, 502, 503, 504]);
const RetryDelaysMs = [500, 1_000, 2_000];

async function withIdempotentRetry<T>(attempt: () => Promise<T>): Promise<T> {
  for (let retriesLeft = RetryDelaysMs.length; ; retriesLeft--) {
    try {
      return await attempt();
    } catch (reason) {
      const retryable = reason instanceof ApiError && RetryableStatuses.has(reason.status);
      if (!retryable || retriesLeft === 0) throw reason;
      await new Promise((resolve) => setTimeout(resolve, RetryDelaysMs[RetryDelaysMs.length - retriesLeft]));
    }
  }
}

const pendingSubmissions = new Map<string, string>();

function retryAfterSeconds(headers: Headers): number | undefined {
  const seconds = Number.parseInt(headers.get("Retry-After") ?? "", 10);
  return Number.isFinite(seconds) && seconds > 0 ? Math.min(seconds, 300) : undefined;
}

// `keepSessionOn401`: the manager-only help-request calls answer 401 to a cashier-only session, which
// must not be read as that cashier's own session having ended.
async function request<T>(
  path: string,
  init?: RequestInit,
  keepSessionOn401 = false,
  onHeaders?: (headers: Headers) => void,
): Promise<T> {
  let response: Response;
  try {
    const timeout = AbortSignal.timeout(8_000);
    response = await fetch(path, {
      ...init,
      signal: init?.signal ? AbortSignal.any([init.signal, timeout]) : timeout,
      credentials: "same-origin",
      headers: {
        "Content-Type": "application/json",
        "X-Correlation-Id": crypto.randomUUID(),
        ...init?.headers,
      },
    });
  } catch {
    throw new ApiError(
      0,
      "NETWORK_UNAVAILABLE",
      "Sunucuya ulaşılamadı. Bağlantıyı kontrol edip tekrar deneyin.",
    );
  }
  if (!response.ok) {
    let body: ApiErrorBody | undefined;
    try {
      body = (await response.json()) as ApiErrorBody;
    } catch {
      body = undefined;
    }
    // Idempotent to call redundantly (e.g. a rejected login, where there was
    // never a session to drop) - the handler only sets state to what it
    // already is in that case.
    if (response.status === 401 && !keepSessionOn401) onSessionExpired?.();
    const code = body?.error?.code ?? "REQUEST_FAILED";
    throw new ApiError(
      response.status,
      code,
      code === "SESSION_LOCKED" ? sessionLockedText : (body?.error?.message ?? "İşlem tamamlanamadı."),
      retryAfterSeconds(response.headers),
    );
  }
  onHeaders?.(response.headers);
  if (response.status === 204) return undefined as T;
  return (await response.json()) as T;
}

// The Host pages the catalog (X-Next-Cursor); stopping after the first page silently dropped every product
// beyond it from the till.
const MaximumCatalogPages = 50;
async function fetchAllCatalogPages(terminalId: string): Promise<CatalogProduct[]> {
  const products: CatalogProduct[] = [];
  let cursor: string | null = null;
  for (let page = 0; page < MaximumCatalogPages; page++) {
    let next: string | null = null;
    const query = cursor === null ? "" : `?cursor=${encodeURIComponent(cursor)}`;
    products.push(...await request<CatalogProduct[]>(
      `/api/v1/terminals/${terminalId}/catalog${query}`,
      undefined,
      false,
      (headers) => { next = headers.get("X-Next-Cursor"); },
    ));
    if (next === null) break;
    cursor = next;
  }
  return products;
}

export const api = {
  health: () => request<{ status: string }>("/health/ready"),
  login: (username: string, password: string, terminalId: string) =>
    request<LoginResponse>("/api/v1/auth/login", {
      method: "POST",
      body: JSON.stringify({ username, password, terminalId }),
    }),
  session: (terminalId: string) =>
    request<LoginResponse>(`/api/v1/auth/session?terminalId=${terminalId}`),
  openHelpRequests: (terminalId: string) =>
    request<OpenHelpRequest[]>(`/api/v1/terminals/${terminalId}/help-requests/open`, undefined, true),
  acknowledgeHelpRequest: (terminalId: string, helpRequestId: string) =>
    request<void>(`/api/v1/terminals/${terminalId}/help-requests/${helpRequestId}/acknowledge`, { method: "POST" }, true),
  runtimeConfig: (terminalId: string) =>
    request<RuntimeConfiguration>(`/api/v1/terminals/${terminalId}/runtime-configuration`),
  logout: (terminalId: string) =>
    request<void>(`/api/v1/auth/logout?terminalId=${terminalId}`, {
      method: "POST",
      body: "{}",
    }),
  catalog: (terminalId: string) => fetchAllCatalogPages(terminalId),
  activeOrder: (terminalId: string) =>
    request<DisplaySnapshot>(`/api/v1/terminals/${terminalId}/orders/active`),
  startOrder: (terminalId: string) =>
    request<{ orderId: string; orderNumber: string; revision: number }>(
      `/api/v1/terminals/${terminalId}/orders`,
      { method: "POST", body: "{}" },
    ),
  startTableOrder: (terminalId: string, tableId: string, expectedTableRowVersion: number) =>
    request<{ orderId: string; orderNumber: string; revision: number }>(
      `/api/v1/terminals/${terminalId}/orders/table`,
      {
        method: "POST",
        body: JSON.stringify({ tableId, expectedTableRowVersion }),
      },
    ),
  tableOrder: (terminalId: string, tableId: string) =>
    request<TableOrder>(`/api/v1/terminals/${terminalId}/orders/table/${tableId}`),
  addItem: (
    terminalId: string,
    orderId: string,
    productId: string,
    expectedRevision: number,
    modifierIds: string[] = [],
    quantity = 1,
    specialInstructions = "",
  ) =>
    request<MutationResult>(`/api/v1/terminals/${terminalId}/orders/${orderId}/items`, {
      method: "POST",
      body: JSON.stringify({
        productId,
        quantity,
        expectedRevision,
        ...(modifierIds.length > 0 ? { modifiers: modifierIds.map((modifierId) => ({ modifierId })) } : {}),
        ...(specialInstructions ? { specialInstructions } : {}),
      }),
    }),
  changeQuantity: (
    terminalId: string,
    orderId: string,
    itemId: string,
    quantity: number,
    expectedRevision: number,
  ) =>
    request<MutationResult>(
      `/api/v1/terminals/${terminalId}/orders/${orderId}/items/${itemId}`,
      { method: "PATCH", body: JSON.stringify({ quantity, expectedRevision }) },
    ),
  removeItem: (
    terminalId: string,
    orderId: string,
    itemId: string,
    expectedRevision: number,
  ) =>
    request<MutationResult>(
      `/api/v1/terminals/${terminalId}/orders/${orderId}/items/${itemId}?expectedRevision=${expectedRevision}`,
      { method: "DELETE" },
    ),
  addWithoutKitchen: async (
    terminalId: string,
    orderId: string,
    productId: string,
    expectedRowVersion: number,
    reasonCode: string,
  ) => {
    // A retry after a timeout must carry the key of the attempt that may have reached the server.
    const attempt = `kitchenless:${orderId}:${productId}:${expectedRowVersion}:${reasonCode}`;
    const idempotencyKey = pendingSubmissions.get(attempt) ?? crypto.randomUUID();
    pendingSubmissions.set(attempt, idempotencyKey);
    try {
      const result = await request<{ rowVersion: number }>(
        `/api/v1/terminals/${terminalId}/orders/${orderId}/items/without-kitchen`,
        { method: "POST", body: JSON.stringify({ idempotencyKey, expectedRowVersion, productId, quantity: 1, reasonCode }) },
      );
      pendingSubmissions.delete(attempt);
      return result;
    } catch (error) {
      if (error instanceof ApiError && error.status >= 400 && error.status < 500) pendingSubmissions.delete(attempt);
      throw error;
    }
  },
  voidSentItem: async (
    terminalId: string,
    orderId: string,
    itemId: string,
    expectedRowVersion: number,
    reasonCode: string,
  ) => {
    // Pending approval and a lost answer keep the key, so the request the manager approved is the one applied.
    const attempt = `void-sent:${orderId}:${itemId}:${reasonCode}`;
    const idempotencyKey = pendingSubmissions.get(attempt) ?? crypto.randomUUID();
    pendingSubmissions.set(attempt, idempotencyKey);
    try {
      const result = await request<{ status: "Applied" | "Pending"; stockRestored?: boolean; grantId?: string }>(
        `/api/v1/terminals/${terminalId}/orders/${orderId}/items/${itemId}/void-sent`,
        { method: "POST", body: JSON.stringify({ idempotencyKey, expectedRowVersion, reasonCode }) },
      );
      if (result.status === "Applied") pendingSubmissions.delete(attempt);
      return result;
    } catch (error) {
      if (error instanceof ApiError && error.status >= 400 && error.status < 500) pendingSubmissions.delete(attempt);
      throw error;
    }
  },
  /** A manager answers the waiting void at the till; the void is then asked for again under the same key and applies. */
  approveVoidSentInPlace: async (
    terminalId: string,
    orderId: string,
    itemId: string,
    grantId: string,
    expectedRowVersion: number,
    reasonCode: string,
    username: string,
    password: string,
  ) => {
    const idempotencyKey = pendingSubmissions.get(`void-sent:${orderId}:${itemId}:${reasonCode}`)!;
    try {
      await request(
        `/api/v1/terminals/${terminalId}/orders/${orderId}/items/${itemId}/approvals/${grantId}/approve`,
        { method: "POST", body: JSON.stringify({ idempotencyKey, username, password }) },
      );
    } catch (error) {
      // Already answered: an earlier try approved it and only the void itself was lost, so that void is asked for again.
      if (!(error instanceof ApiError && error.status === 409)) throw error;
    }
    return api.voidSentItem(terminalId, orderId, itemId, expectedRowVersion, reasonCode);
  },
  submitOrder: async (terminalId: string, orderId: string, expectedRevision: number) => {
    // A retry after a timeout must carry the key of the attempt that may have reached the server.
    const attempt = `${orderId}:${expectedRevision}`;
    const operationId = pendingSubmissions.get(attempt) ?? crypto.randomUUID();
    pendingSubmissions.set(attempt, operationId);
    try {
      const result = await request<{ rowVersion: number }>(
        `/api/v1/terminals/${terminalId}/orders/${orderId}/submit`,
        { method: "POST", body: JSON.stringify({ operationId, expectedRevision }) },
      );
      pendingSubmissions.delete(attempt);
      return result;
    } catch (error) {
      // A refusal (4xx) never reached the order; only a failure that may have been processed keeps its key.
      if (error instanceof ApiError && error.status >= 400 && error.status < 500) pendingSubmissions.delete(attempt);
      throw error;
    }
  },
  createPairing: (displayId: string) =>
    request<PairingCreated>("/api/v1/customer-displays/pairing-requests", {
      method: "POST",
      body: JSON.stringify({ displayId }),
    }),
  approvePairing: (terminalId: string, code: string) =>
    request<void>(`/api/v1/terminals/${terminalId}/pairings/approve`, {
      method: "POST",
      body: JSON.stringify({ code }),
    }),
  completePairing: (requestId: string, secret: string) =>
    request<PairingCompleted>(
      `/api/v1/customer-displays/pairing-requests/${requestId}/complete`,
      { method: "POST", body: JSON.stringify({ secret }) },
    ),
  snapshot: (displayId: string) =>
    request<DisplaySnapshot>(`/api/v1/customer-displays/${displayId}/snapshot`),
  // V1-CDP-002: the endpoint returns raw image (or, since V1-CDP-004, video)
  // bytes, not JSON, so this bypasses the generic `request` helper entirely;
  // a missing screensaver (404) is the expected default, not an error — it
  // resolves to null so the Idle screen falls back to the branded card
  // without ever throwing. The content type comes back alongside the object
  // URL so the caller knows whether to render an <img> or a <video>.
  fetchIdleScreensaver: async (displayId: string): Promise<IdleScreensaver | null> => {
    let response: Response;
    try {
      response = await fetch(`/api/v1/customer-displays/${displayId}/screensaver`, {
        credentials: "same-origin",
      });
    } catch {
      return null;
    }
    if (!response.ok) return null;
    const blob = await response.blob();
    return { url: URL.createObjectURL(blob), contentType: blob.type };
  },
  // V1-CDP-003: multipart body, so this bypasses `request` too — a manually
  // set "Content-Type: application/json" header would break the browser's
  // own multipart boundary.
  uploadScreensaver: async (file: File): Promise<void> => {
    const body = new FormData();
    body.append("file", file);
    let response: Response;
    try {
      response = await fetch("/api/v1/management/customer-display/screensaver", {
        method: "PUT",
        credentials: "same-origin",
        body,
      });
    } catch {
      throw new ApiError(0, "NETWORK_UNAVAILABLE", "Sunucuya ulaşılamadı. Bağlantıyı kontrol edip tekrar deneyin.");
    }
    if (!response.ok) {
      let errorBody: ApiErrorBody | undefined;
      try {
        errorBody = (await response.json()) as ApiErrorBody;
      } catch {
        errorBody = undefined;
      }
      if (response.status === 401) onSessionExpired?.();
      throw new ApiError(
        response.status,
        errorBody?.error?.code ?? "REQUEST_FAILED",
        errorBody?.error?.message ?? "İşlem tamamlanamadı.",
      );
    }
  },
  removeScreensaver: () =>
    request<void>("/api/v1/management/customer-display/screensaver", { method: "DELETE" }),
  displaySession: (terminalId: string) =>
    request<DisplaySessionStatus>(`/api/v1/terminals/${terminalId}/display-sessions/current`),
  revokeDisplay: (terminalId: string) =>
    request<{ revoked: number }>(`/api/v1/terminals/${terminalId}/display-sessions/revoke`, {
      method: "POST",
      body: "{}",
    }),
  // V12-NFC-001/004: no terminalId, no session — the tapped table's own id
  // is the only context this unauthenticated surface has.
  nfcCatalog: (tableId: string) =>
    request<CatalogProduct[]>(`/api/v1/nfc/tables/${tableId}/catalog`),
  placeNfcOrder: (
    tableId: string,
    items: { id: string; productId: string; quantity: number; modifiers?: { modifierId: string }[] }[],
    submissionId: string,
  ) =>
    withIdempotentRetry(() =>
      request<NfcOrderResult>(`/api/v1/nfc/tables/${tableId}/orders`, {
        method: "POST",
        body: JSON.stringify({ items, id: submissionId }),
      }),
    ),
  // V12-QRT-003: manager-only. saveRelayCredential never returns the value
  // back; relayCredentialStatus reports only configured/updatedAt.
  saveRelayCredential: (
    terminalId: string,
    cloudflareApiToken: string,
    accountId: string,
    zoneId: string,
    baseDomain: string,
  ) =>
    request<void>(`/api/v1/terminals/${terminalId}/relay-credential/`, {
      method: "POST",
      body: JSON.stringify({ cloudflareApiToken, accountId, zoneId, baseDomain }),
    }),
  relayCredentialStatus: (terminalId: string) =>
    request<RelayCredentialStatus>(`/api/v1/terminals/${terminalId}/relay-credential/status`),
  // V12-QRT-001: chains CreateTunnel -> GetTunnelToken -> CreateDnsRecord on
  // the backend; returns only the resulting hostname, never the tunnel
  // run-token.
  provisionRelayTunnel: (terminalId: string, subdomainLabel: string) =>
    request<{ hostname: string }>(`/api/v1/terminals/${terminalId}/relay-credential/provision`, {
      method: "POST",
      body: JSON.stringify({ subdomainLabel }),
    }),
  // V13-HUG-005: manager-only, same shape as saveRelayCredential/
  // relayCredentialStatus above — saveTokenTerminalCredential never returns
  // the client secret back; tokenTerminalCredentialStatus reports only
  // configured/updatedAt plus the non-secret merchant/branch/terminal/client ids.
  saveTokenTerminalCredential: (
    terminalId: string,
    merchantId: string,
    branchId: string,
    tokenTerminalId: string,
    clientId: string,
    clientSecret: string,
  ) =>
    request<void>(`/api/v1/terminals/${terminalId}/token-credential/`, {
      method: "POST",
      body: JSON.stringify({ merchantId, branchId, terminalId: tokenTerminalId, clientId, clientSecret }),
    }),
  tokenTerminalCredentialStatus: (terminalId: string) =>
    request<TokenTerminalCredentialStatus>(`/api/v1/terminals/${terminalId}/token-credential/status`),
  // V14-QNB-006: manager-only, same shape as saveTokenTerminalCredential/
  // tokenTerminalCredentialStatus above — saveQnbCredential never returns
  // the password back; qnbCredentialStatus reports only configured/updatedAt
  // plus the non-secret userId/vergiTcKimlikNo.
  saveQnbCredential: (terminalId: string, userId: string, password: string, vergiTcKimlikNo: string) =>
    request<void>(`/api/v1/terminals/${terminalId}/qnb-credential/`, {
      method: "POST",
      body: JSON.stringify({ userId, password, vergiTcKimlikNo }),
    }),
  qnbCredentialStatus: (terminalId: string) =>
    request<QnbCredentialStatus>(`/api/v1/terminals/${terminalId}/qnb-credential/status`),
  // V14-QNB-007: attempts a real wsLogin against QNB's own live test server
  // with the saved credential; never throws for a failed login itself (the
  // backend always answers 200 with { success: false, message }) — this
  // rejects only on transport/auth-gate failure (no session, forbidden).
  testQnbConnection: (terminalId: string) =>
    request<QnbConnectionTestResult>(`/api/v1/terminals/${terminalId}/qnb-credential/test-connection`, {
      method: "POST",
    }),
  // V1-RMD-331 (independent 2026-09-26 audit, finding K10): the manager-only
  // /api/v1/management/security surface already exists server-side, gated by
  // the alkaros.manager cookie a login minting catalog.manage already leaves
  // in the browser — no separate management login is needed here. lookupUser
  // resolves a username to the userId the other two actually require.
  lookupUser: (username: string) =>
    request<UserLookupResult>(`/api/v1/management/security/users/lookup?username=${encodeURIComponent(username)}`),
  revokeAllSessions: (userId: string) =>
    request<{ userId: string; revokedSessions: number }>(
      `/api/v1/management/security/users/${userId}/revoke-sessions`,
      { method: "POST" },
    ),
  forceUnlockUser: (userId: string) =>
    request<{ userId: string; unlocked: boolean }>(
      `/api/v1/management/security/users/${userId}/force-unlock`,
      { method: "POST" },
    ),
  // V1-CUI-012: public/session-free, same endpoint the QR customer pages
  // use — reading it also self-registers business.name/business.accent_theme
  // (BusinessNameSetting/BusinessAccentThemeSetting) if this is the very
  // first time either has ever been read, which the two management
  // GETs below require to already exist.
  qrBranding: () => request<QrBrandingResponse>("/api/v1/qr/branding"),
  accentPalette: () => request<AccentPaletteResponse>("/api/v1/management/business-identity/accent-palette"),
  getSetting: (key: string) => request<SettingRecord>(`/api/v1/management/settings/${key}`),
  updateSetting: (key: string, newValue: string, expectedRowVersion: number, reason?: string) =>
    request<SettingRecord>(`/api/v1/management/settings/${key}`, {
      method: "PUT",
      body: JSON.stringify({ newValue, expectedRowVersion, reason: reason ?? null }),
    }),
  // Bypasses `request` like fetchIdleScreensaver does — raw image bytes, not
  // JSON; a missing logo (404) is the expected default, resolves to null.
  fetchBusinessLogo: async (): Promise<BusinessLogoPreview | null> => {
    let response: Response;
    try {
      response = await fetch("/api/v1/qr/logo", { credentials: "same-origin" });
    } catch {
      return null;
    }
    if (!response.ok) return null;
    const blob = await response.blob();
    return { url: URL.createObjectURL(blob) };
  },
  // Multipart body, so this bypasses `request` too — same reasoning as
  // uploadScreensaver.
  uploadBusinessLogo: async (file: File): Promise<void> => {
    const body = new FormData();
    body.append("file", file);
    let response: Response;
    try {
      response = await fetch("/api/v1/management/business-identity/logo", {
        method: "PUT",
        credentials: "same-origin",
        body,
      });
    } catch {
      throw new ApiError(0, "NETWORK_UNAVAILABLE", "Sunucuya ulaşılamadı. Bağlantıyı kontrol edip tekrar deneyin.");
    }
    if (!response.ok) {
      let errorBody: ApiErrorBody | undefined;
      try {
        errorBody = (await response.json()) as ApiErrorBody;
      } catch {
        errorBody = undefined;
      }
      if (response.status === 401) onSessionExpired?.();
      throw new ApiError(
        response.status,
        errorBody?.error?.code ?? "REQUEST_FAILED",
        errorBody?.error?.message ?? "İşlem tamamlanamadı.",
      );
    }
  },
  removeBusinessLogo: () =>
    request<void>("/api/v1/management/business-identity/logo", { method: "DELETE" }),
};
