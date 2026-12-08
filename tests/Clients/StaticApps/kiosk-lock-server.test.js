// @vitest-environment jsdom

import { afterEach, describe, expect, it, vi } from "vitest";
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
].join("");

const { api } = await import(resolve(wwwroot, "js/api.js"));
const { state } = await import(resolve(wwwroot, "js/state.js"));
const { presentLock } = await import(resolve(wwwroot, "js/kiosk-lock.js"));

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
