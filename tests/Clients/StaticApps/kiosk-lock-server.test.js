// @vitest-environment jsdom

import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { fileURLToPath } from "node:url";
import { dirname, resolve } from "node:path";

const here = dirname(fileURLToPath(import.meta.url));
const repoRoot = resolve(here, "..", "..", "..");
const wwwroot = resolve(repoRoot, "src/Clients/WaiterPwa/wwwroot");

document.body.innerHTML = [
  '<div id="toasts"></div>',
  '<div id="lockOverlay" hidden></div>',
  '<div id="lockSub"></div>',
  '<div id="pinDots"></div>',
  '<div id="pinKeys"></div>',
  '<div id="loginOverlay" hidden></div>',
  '<input id="loginUsername" />',
].join("");

const { api } = await import(resolve(wwwroot, "js/api.js"));
const { state } = await import(resolve(wwwroot, "js/state.js"));
const { presentLock, lockScreen, submitPin } = await import(resolve(wwwroot, "js/kiosk-lock.js"));

const answer = (status, body) =>
  new Response(body === undefined ? null : JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });

describe("server-held kiosk lock on the client", () => {
  afterEach(() => {
    vi.unstubAllGlobals();
    state.locked = false;
  });

  it("announces the lock when any call is answered 423 SESSION_LOCKED", async () => {
    vi.stubGlobal("fetch", vi.fn(() => Promise.resolve(answer(423, {
      error: { code: "SESSION_LOCKED", message: "Ekran kilitli. Devam etmek için PIN girin." },
    }))));
    const seen = vi.fn();
    window.addEventListener("alkaros:session-locked", seen);

    const result = await api("/api/v1/auth/session?terminalId=t");

    expect(result.status).toBe(423);
    expect(seen).toHaveBeenCalledTimes(1);
    window.removeEventListener("alkaros:session-locked", seen);
  });

  it("does not treat a wrong-PIN 423 (PIN_LOCKED) as the server lock", async () => {
    vi.stubGlobal("fetch", vi.fn(() => Promise.resolve(answer(423, {
      error: { code: "PIN_LOCKED", message: "PIN kilitlendi." },
    }))));
    const seen = vi.fn();
    window.addEventListener("alkaros:session-locked", seen);

    await api("/api/v1/auth/unlock?terminalId=t", { method: "POST", body: { pin: "0000" } });

    expect(seen).not.toHaveBeenCalled();
    window.removeEventListener("alkaros:session-locked", seen);
  });

  it("opens the lock overlay and tells the hub to stop only once the lock is presented", () => {
    const stopped = vi.fn();
    window.addEventListener("alkaros:locked", stopped);

    presentLock(null);

    expect(state.locked).toBe(true);
    expect(document.getElementById("lockOverlay").hidden).toBe(false);
    expect(stopped).toHaveBeenCalledTimes(1);
    window.removeEventListener("alkaros:locked", stopped);
  });
});

describe("browser lock mark survives a reload", () => {
  const lockKey = "alkaros_waiter_locked";
  const overlay = () => document.getElementById("lockOverlay");

  // A reload is simulated by fresh module instances (state.js reads localStorage on load) and a hidden overlay.
  async function reload(sessionState) {
    vi.resetModules();
    overlay().hidden = true;
    const kiosk = await import(resolve(wwwroot, "js/kiosk-lock.js"));
    return kiosk.resumeLock(sessionState, null);
  }

  beforeEach(() => {
    vi.resetModules();
    localStorage.removeItem(lockKey);
    overlay().hidden = true;
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    localStorage.removeItem(lockKey);
  });

  it("keeps the screen locked after a reload when the server could not take the lock", async () => {
    localStorage.setItem("alkaros_waiter_pin_armed", "1");
    const kiosk = await import(resolve(wwwroot, "js/kiosk-lock.js"));
    vi.stubGlobal("fetch", vi.fn(() => Promise.reject(new TypeError("Failed to fetch"))));

    await kiosk.lockScreen();

    expect(overlay().hidden).toBe(false);
    expect(localStorage.getItem(lockKey)).toBe("1");
    expect(await reload("offline")).toBe(true);
    expect(overlay().hidden).toBe(false);
  });

  it("opens the screen after a reload when the mark was cleared by a PIN unlock", async () => {
    localStorage.setItem("alkaros_waiter_pin_armed", "1");
    const kiosk = await import(resolve(wwwroot, "js/kiosk-lock.js"));
    kiosk.presentLock(null);
    expect(localStorage.getItem(lockKey)).toBe("1");
    vi.stubGlobal("fetch", vi.fn(() => Promise.resolve(answer(200, { ok: true }))));
    const { state: live } = await import(resolve(wwwroot, "js/state.js"));
    live.pinBuffer = "1234";

    await kiosk.submitPin();

    expect(localStorage.getItem(lockKey)).toBeNull();
    expect(await reload("yes")).toBe(false);
  });

  it("stays unlocked on a plain reload when no lock was ever shown", async () => {
    localStorage.setItem("alkaros_waiter_pin_armed", "1");
    expect(await reload("yes")).toBe(false);
  });

  it("locks on a reload when the server reports the session locked, with no mark", async () => {
    expect(await reload("locked")).toBe(true);
  });

  it("keeps the mark when the sign-out itself fails, so a reload stays locked", async () => {
    const kiosk = await import(resolve(wwwroot, "js/kiosk-lock.js"));
    kiosk.presentLock(null);
    vi.stubGlobal("fetch", vi.fn(() => Promise.resolve(answer(500, { error: { code: "X", message: "x" } }))));

    await kiosk.signInWithPassword();

    expect(localStorage.getItem(lockKey)).toBe("1");
  });

  it("clears the mark once the sign-out succeeds", async () => {
    const kiosk = await import(resolve(wwwroot, "js/kiosk-lock.js"));
    kiosk.presentLock(null);
    vi.stubGlobal("fetch", vi.fn(() => Promise.resolve(answer(204, undefined))));

    await kiosk.signInWithPassword();

    expect(localStorage.getItem(lockKey)).toBeNull();
  });
});
