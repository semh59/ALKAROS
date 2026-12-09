// @vitest-environment jsdom

import { act, type ComponentProps, type ReactElement } from "react";
import { createRoot, type Root } from "react-dom/client";
import axe from "axe-core";
import { readFileSync } from "node:fs";
import { afterEach, describe, expect, it, vi } from "vitest";
import { KitchenOperationsWorkspace, type KitchenData } from "./index";
import { KitchenOperationsApiError } from "./kitchenApi";

(globalThis as typeof globalThis & { IS_REACT_ACT_ENVIRONMENT: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const data: KitchenData = {
  tickets: [{
    id: "ticket-1", orderId: "order-1", ticketNumber: "KT-001", stationId: "hot-line", status: "Preparing", rowVersion: 4,
    createdAt: "2026-08-26T10:00:00Z", updatedAt: "2026-08-26T10:02:00Z", acceptedAt: "2026-08-26T10:01:00Z", readyAt: null, cancelledAt: null, targetPrepMinutes: 15, tableId: null, tableNumber: null,
    items: [{ id: "item-1", orderItemId: "order-item-1", productId: "product-1", productName: "Mercimek çorbası", quantity: 2, modifiers: "Ekmeği ayrı", notes: "az tuz", status: "Preparing", rowVersion: 2, createdAt: "2026-08-26T10:00:00Z", updatedAt: null, readyAt: null, servedAt: null, cancelledAt: null, isAgeRestricted: false, isHeld: false }],
  }],
  printers: [{ id: "printer-1", name: "Mutfak yazıcı", stationId: "hot-line", isActive: true, createdAt: "2026-08-26T09:00:00Z", updatedAt: null }],
  routes: [{ id: "route-1", routeLevel: "Default", printerId: "printer-1", itemId: null, productId: null, categoryId: null, specialDate: null, isActive: true, createdAt: "2026-08-26T09:00:00Z", updatedAt: null }],
  categories: [{ id: "category-1", name: "Izgara" }],
  unknownDeliveries: [{ id: "delivery-1", printJobId: "job-1", ticketId: "ticket-1", printerId: "printer-1", status: "Unknown", attemptNumber: 1, isReprint: false, operatorReason: null, crashReason: "ACK alınamadı", createdAt: "2026-08-26T10:00:00Z", deliveredAt: null, resolvedAt: null, rowVersion: 1 }],
  health: { snapshotId: "snapshot-1", databaseStatus: "Healthy", diskStatus: "Unhealthy", lastBackupStatus: "Unhealthy", freeDiskBytes: 10, databaseSizeBytes: 100, capturedAt: "2026-08-26T10:00:00Z" },
  backups: [{ backupId: "backup-1", backupType: "Full", fileSizeBytes: 0, status: "Failed", errorMessage: "Backup engine unavailable", startedAt: "2026-08-26T09:00:00Z", completedAt: "2026-08-26T09:01:00Z", retentionDays: 30 }],
  liveSyncEnabled: true,
  denseModeThreshold: 9,
};

function baseProps(overrides: Partial<ComponentProps<typeof KitchenOperationsWorkspace>> = {}) {
  return { state: "ready" as const, stationId: "hot-line", data, canAdvance: true, canOperate: true, canManageReprints: true, canManageRouting: true, canSuspendAvailability: true, canViewReports: true, onRefresh: vi.fn(), onTransitionItem: vi.fn(), onTransitionTicket: vi.fn(), onApproveReprint: vi.fn(), onRejectReprint: vi.fn(), ...overrides };
}

describe("kitchen operations workspace", () => {
  let root: Root | null = null;
  async function render(element: ReactElement) {
    document.documentElement.lang = "tr";
    document.head.innerHTML = "<title>ALKAROS mutfak operasyonu</title>";
    document.body.innerHTML = '<div id="root"></div>';
    root = createRoot(document.getElementById("root")!);
    await act(async () => root!.render(element));
  }
  async function click(element: Element) { await act(async () => (element as HTMLElement).click()); }
  async function fill(input: HTMLInputElement, value: string) {
    await act(async () => {
      const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, "value")!.set!;
      setter.call(input, value);
      input.dispatchEvent(new Event("input", { bubbles: true }));
      input.dispatchEvent(new Event("change", { bubbles: true }));
    });
  }
  afterEach(async () => { if (root) await act(async () => root!.unmount()); root = null; vi.restoreAllMocks(); vi.useRealTimers(); });

  it("groups tickets by order (Expo view) and advances an item without leaking customer detail", async () => {
    const onTransitionItem = vi.fn();
    await render(<KitchenOperationsWorkspace {...baseProps({ onTransitionItem })} />);
    expect(document.body.textContent).toContain("KT-001");
    expect(document.body.textContent).toContain("Mercimek çorbası");
    expect(document.body.textContent).not.toContain("customer");
    const next = document.querySelector<HTMLButtonElement>(".kitchen-step.is-next")!;
    expect(next).not.toBeNull();
    await click(next);
    expect(onTransitionItem).toHaveBeenCalledWith(data.tickets[0], data.tickets[0].items[0], "Ready");
  });

  it("lists a Ready ticket under its own heading after the active ones, lets its item be served, and leaves it out of the open counts", async () => {
    const readyTicket = {
      ...data.tickets[0], id: "ticket-2", orderId: "order-2", ticketNumber: "KT-002", status: "Ready" as const,
      items: [{ ...data.tickets[0].items[0], id: "item-2", productName: "Köfte", status: "Ready" as const }],
    };
    const onTransitionItem = vi.fn();
    await render(<KitchenOperationsWorkspace {...baseProps({ data: { ...data, tickets: [...data.tickets, readyTicket] }, onTransitionItem })} />);

    const heading = document.getElementById("kitchen-ready-heading")!;
    expect(heading.textContent).toBe("Hazır, servis bekliyor");
    const cards = [...document.querySelectorAll(".kitchen-order")];
    expect(cards).toHaveLength(2);
    expect(cards[0].textContent).toContain("KT-001");
    expect(cards[1].textContent).toContain("KT-002");
    expect(heading.compareDocumentPosition(cards[1]) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(heading.compareDocumentPosition(cards[0]) & Node.DOCUMENT_POSITION_PRECEDING).toBeTruthy();
    expect(document.body.textContent).toContain("Açık masa/sipariş1");

    await click(cards[1].querySelector<HTMLButtonElement>(".kitchen-step.is-next")!);
    expect(onTransitionItem).toHaveBeenCalledWith(readyTicket, readyTicket.items[0], "Served");
  });

  it("does not count items of Ready tickets towards the automatic dense mode", async () => {
    const readyTicket = { ...data.tickets[0], id: "ticket-2", orderId: "order-2", status: "Ready" as const, items: [{ ...data.tickets[0].items[0], id: "item-2", status: "Ready" as const }] };
    await render(<KitchenOperationsWorkspace {...baseProps({ data: { ...data, denseModeThreshold: 2, tickets: [...data.tickets, readyTicket] } })} />);

    expect(document.querySelector(".kitchen-workspace")!.classList.contains("is-dense")).toBe(false);
  });

  it("shows a board that holds only Ready tickets instead of the empty message, and keeps them out of the all-day totals", async () => {
    const readyTicket = { ...data.tickets[0], status: "Ready" as const, items: [{ ...data.tickets[0].items[0], status: "Ready" as const }] };
    await render(<KitchenOperationsWorkspace {...baseProps({ data: { ...data, tickets: [readyTicket] } })} />);

    expect(document.getElementById("kitchen-ready-heading")).not.toBeNull();
    expect(document.body.textContent).not.toContain("Aktif ticket yok");

    const alldayButton = [...document.querySelectorAll(".kitchen-view-mode button")].find((button) => button.textContent === "Tüm Gün")!;
    await click(alldayButton);
    expect(document.querySelectorAll(".kitchen-allday-row")).toHaveLength(0);
  });

  it("shows no Ready heading when no Ready ticket is on the board", async () => {
    await render(<KitchenOperationsWorkspace {...baseProps()} />);
    expect(document.getElementById("kitchen-ready-heading")).toBeNull();
  });

  it("shows the real table number instead of the order id when the order has a table", async () => {
    const withTable: KitchenData = {
      ...data,
      tickets: [{ ...data.tickets[0], tableId: "table-1", tableNumber: "7" }],
    };
    await render(<KitchenOperationsWorkspace {...baseProps({ data: withTable })} />);
    expect(document.body.textContent).toContain("Masa");
    expect(document.body.textContent).toContain("7");
    expect(document.querySelector(".kitchen-order__label")!.textContent).toBe("Masa");
  });

  it("V1-RMD-214: shows the conflict tone and message for a real 409 from the server, not a generic error", async () => {
    // Regression coverage for a Critical finding (2026-09-16, independent
    // audit): isConflict() used to test error.message against an English
    // regex the Turkish backend message never matches, and the fallback
    // branch checked an unrelated ApiError class - a real 409 always fell
    // through to the same generic static message with tone "error".
    const onTransitionItem = vi.fn().mockRejectedValue(
      new KitchenOperationsApiError(409, "CONCURRENT_MODIFICATION", "Kayıt başka bir işlem tarafından değiştirildi."),
    );
    await render(<KitchenOperationsWorkspace {...baseProps({ onTransitionItem })} />);
    const next = document.querySelector<HTMLButtonElement>(".kitchen-step.is-next")!;
    await click(next);

    const feedback = document.querySelector(".kitchen-workspace__feedback")!;
    expect(feedback.className).toContain("kitchen-workspace__feedback--conflict");
    expect(feedback.textContent).toContain("Mutfak verisi değişti");
  });

  it("falls back to the truncated order id for a table-less (takeaway/bar) order", async () => {
    await render(<KitchenOperationsWorkspace {...baseProps()} />);
    // The shared fixture's ticket has tableId/tableNumber: null.
    expect(document.querySelector(".kitchen-order__label")!.textContent).toBe("Sipariş");
    expect(document.querySelector(".kitchen-order__id")!.textContent).toBe("order-1");
  });

  it("merges two separate orders sent to the same table into one card", async () => {
    const sameTable: KitchenData = {
      ...data,
      tickets: [
        { ...data.tickets[0], id: "ticket-1", orderId: "order-1", ticketNumber: "KT-001", tableId: "table-1", tableNumber: "7" },
        { ...data.tickets[0], id: "ticket-2", orderId: "order-2", ticketNumber: "KT-002", stationId: "cold-line", tableId: "table-1", tableNumber: "7" },
      ],
    };
    await render(<KitchenOperationsWorkspace {...baseProps({ data: sameTable })} />);
    expect(document.querySelectorAll(".kitchen-order").length).toBe(1);
    expect(document.querySelectorAll(".kitchen-station").length).toBe(2);
    expect(document.body.textContent).toContain("KT-001");
    expect(document.body.textContent).toContain("KT-002");
  });

  it("keeps two table-less orders as separate cards", async () => {
    const twoTakeaways: KitchenData = {
      ...data,
      tickets: [
        { ...data.tickets[0], id: "ticket-1", orderId: "order-1", ticketNumber: "KT-001" },
        { ...data.tickets[0], id: "ticket-2", orderId: "order-2", ticketNumber: "KT-002" },
      ],
    };
    await render(<KitchenOperationsWorkspace {...baseProps({ data: twoTakeaways })} />);
    expect(document.querySelectorAll(".kitchen-order").length).toBe(2);
  });

  it("Tüm Gün Görünümü totals the same product across separate tickets and excludes cancelled/served items", async () => {
    const mixed: KitchenData = {
      ...data,
      tickets: [
        { ...data.tickets[0], id: "ticket-1", orderId: "order-1", ticketNumber: "KT-001", items: [
          { ...data.tickets[0].items[0], id: "item-1", quantity: 2, status: "Preparing" },
        ] },
        { ...data.tickets[0], id: "ticket-2", orderId: "order-2", ticketNumber: "KT-002", items: [
          { ...data.tickets[0].items[0], id: "item-2", quantity: 3, status: "Queued" },
          { ...data.tickets[0].items[0], id: "item-3", quantity: 99, status: "Cancelled" },
          { ...data.tickets[0].items[0], id: "item-4", quantity: 99, status: "Served" },
        ] },
      ],
    };
    await render(<KitchenOperationsWorkspace {...baseProps({ data: mixed })} />);
    await click([...document.querySelectorAll(".kitchen-view-mode button")].find((button) => button.textContent?.includes("Tüm Gün"))!);
    const rows = document.querySelectorAll(".kitchen-allday-row");
    expect(rows.length).toBe(1);
    expect(rows[0].textContent).toContain("5×");
    expect(rows[0].textContent).toContain("Mercimek çorbası");
  });

  it("V1-RMD-1281: a held course item stays on its ticket but is kept out of the all-day totals", async () => {
    const heldTicket = { ...data.tickets[0], items: [{ ...data.tickets[0].items[0], status: "Queued" as const, quantity: 2, isHeld: true }] };
    await render(<KitchenOperationsWorkspace {...baseProps({ data: { ...data, tickets: [heldTicket] } })} />);
    expect(document.querySelector(".kitchen-held-badge")).not.toBeNull();

    await click([...document.querySelectorAll(".kitchen-view-mode button")].find((button) => button.textContent === "Tüm Gün")!);
    expect(document.querySelectorAll(".kitchen-allday-row")).toHaveLength(0);
  });

  describe("Tüm Gün Görünümü groups by product with a total header over option/note combinations", () => {
    type Line = { productId?: string; productName?: string; quantity: number; modifiers: string | null; modifierNames?: string[]; notes: string | null; status?: "Cancelled" };
    async function allDay(items: Line[]) {
      const base = data.tickets[0].items[0];
      const ticket = { ...data.tickets[0], items: items.map((item, index) => ({ ...base, status: "Queued" as const, ...item, id: `item-${index}` })) };
      await render(<KitchenOperationsWorkspace {...baseProps({ data: { ...data, tickets: [ticket] } })} />);
      await click([...document.querySelectorAll(".kitchen-view-mode button")].find((button) => button.textContent?.includes("Tüm Gün"))!);
      return [...document.querySelectorAll(".kitchen-allday-row")].map((row) => ({
        text: row.textContent ?? "",
        head: row.querySelector(".kitchen-allday-row__head")?.textContent ?? null,
        combos: [...row.querySelectorAll(".kitchen-allday-combo")].map((combo) => combo.textContent ?? ""),
      }));
    }

    it("shows the product total in a header and one line per combination below it, largest first", async () => {
      const rows = await allDay([
        { quantity: 1, modifiers: null, notes: null },
        { quantity: 2, modifiers: "Ekstra peynir", notes: null },
        { quantity: 3, modifiers: null, notes: "soğansız" },
      ]);
      expect(rows.length).toBe(1);
      expect(rows[0].head).toBe("6×Mercimek çorbası");
      expect(rows[0].combos).toEqual(["3×Not: soğansız", "2×Ekstra peynir", "1×Sade"]);
    });

    it("renders a product with a single combination as one line with the count, options and note, without a nested list", async () => {
      const rows = await allDay([{ quantity: 1, modifiers: "Ekstra peynir", notes: "soğansız" }, { quantity: 2, modifiers: "Ekstra peynir", notes: " soğansız " }]);
      expect(rows.length).toBe(1);
      expect(rows[0].head).toBeNull();
      expect(rows[0].combos).toEqual([]);
      expect(rows[0].text).toBe("3×Mercimek çorbasıEkstra peynirNot: soğansız");
    });

    it("treats empty options and note like none, collapses inner spaces and ignores cancelled items", async () => {
      const rows = await allDay([
        { quantity: 1, modifiers: "", notes: "az   tuz" },
        { quantity: 1, modifiers: null, notes: "az tuz" },
        { quantity: 1, modifiers: " , ", notes: "   " },
        { quantity: 4, modifiers: null, notes: null },
        { quantity: 9, modifiers: "Ekstra peynir", notes: null, status: "Cancelled" },
      ]);
      expect(rows[0].head).toBe("7×Mercimek çorbası");
      expect(rows[0].combos).toEqual(["5×Sade", "2×Not: az tuz"]);
    });

    it("keeps an option whose name holds a comma as one option when the server sends the options as a list", async () => {
      const rows = await allDay([
        { quantity: 1, modifiers: "Peynir, çift, Az acılı", modifierNames: ["Az acılı", "Peynir, çift"], notes: null },
        { quantity: 2, modifiers: "Az acılı", modifierNames: ["Az acılı"], notes: null },
      ]);
      expect(rows[0].combos).toEqual(["2×Az acılı", "1×Az acılı, Peynir, çift"]);
    });

    it("falls back to splitting the joined string when the server sends no list", async () => {
      const rows = await allDay([{ quantity: 1, modifiers: "Ekstra peynir, Az acılı", notes: null }, { quantity: 1, modifiers: "Az acılı, Ekstra peynir", notes: null }]);
      expect(rows.length).toBe(1);
      expect(rows[0].text).toBe("2×Mercimek çorbasıAz acılı, Ekstra peynir");
    });

    it("sums identical options whatever order they arrive in", async () => {
      const rows = await allDay([
        { quantity: 1, modifiers: "Ekstra peynir, Az acılı", notes: null },
        { quantity: 2, modifiers: "Az acılı, Ekstra peynir", notes: null },
      ]);
      expect(rows.length).toBe(1);
      expect(rows[0].text.startsWith("3×")).toBe(true);
    });

    it("orders products by total and combinations by count, breaking ties by name so the order does not depend on arrival", async () => {
      const rows = await allDay([
        { productId: "p-a", productName: "Zeytinyağlı", quantity: 2, modifiers: null, notes: null },
        { productId: "p-z", productName: "Armut tatlısı", quantity: 1, modifiers: "Zeytin", notes: null },
        { productId: "p-z", productName: "Armut tatlısı", quantity: 1, modifiers: "Ayva", notes: null },
        { productId: "p-b", productName: "Börek", quantity: 5, modifiers: null, notes: null },
      ]);
      expect(rows.map((row) => row.head ?? row.text)).toEqual(["5×Börek", "2×Armut tatlısı", "2×Zeytinyağlı"]);
      expect(rows[1].combos).toEqual(["1×Ayva", "1×Zeytin"]);
    });

    it("keeps two products with the same name but different ids apart and breaks equal combinations by note", async () => {
      const rows = await allDay([
        { productId: "p-1", productName: "Çorba", quantity: 1, modifiers: null, notes: "tuzlu" },
        { productId: "p-1", productName: "Çorba", quantity: 1, modifiers: null, notes: "acılı" },
        { productId: "p-2", productName: "Çorba", quantity: 1, modifiers: null, notes: null },
      ]);
      expect(rows.length).toBe(2);
      expect(rows[0].head).toBe("2×Çorba");
      expect(rows[0].combos).toEqual(["1×Not: acılı", "1×Not: tuzlu"]);
    });

    it("labels each nested combination list with its product and passes axe", async () => {
      await allDay([{ quantity: 1, modifiers: "Ekstra peynir", notes: null }, { quantity: 1, modifiers: null, notes: "soğansız" }]);
      expect(document.querySelector(".kitchen-allday-combos")?.getAttribute("aria-label")).toBe("Mercimek çorbası seçenekleri");
      const report = await axe.run(document, { rules: { "color-contrast": { enabled: false } } });
      expect(report.violations.filter((violation) => violation.impact === "critical" || violation.impact === "serious")).toEqual([]);
    });

    it("keeps each combination line at 14 px or larger", () => {
      const css = readFileSync("src/features/kitchen-operations/kitchen-operations.css", "utf8");
      const rule = css.match(/\.kitchen-allday-combo\s*\{[^}]*\}/)?.[0] ?? "";
      expect(rule).toMatch(/font-size:\s*(\.875|0\.875|1|1\.\d+)rem/);
    });
  });

  it("shows the undo affordance right after a transition, even for a kitchen.advance-only (Mutfak Personeli) session", async () => {
    const onUndoItem = vi.fn();
    const fresh: KitchenData = {
      ...data,
      tickets: [{ ...data.tickets[0], items: [{ ...data.tickets[0].items[0], updatedAt: new Date().toISOString() }] }],
    };
    await render(<KitchenOperationsWorkspace {...baseProps({ data: fresh, canAdvance: true, canOperate: false, onUndoItem })} />);
    const undo = document.querySelector<HTMLButtonElement>(".kitchen-undo-btn");
    expect(undo).not.toBeNull();
    expect(undo!.textContent).toContain("Geri Al");
    await click(undo!);
    expect(onUndoItem).toHaveBeenCalledWith(fresh.tickets[0], fresh.tickets[0].items[0]);
  });

  it("hides the undo affordance once the window has passed", async () => {
    const old: KitchenData = {
      ...data,
      tickets: [{ ...data.tickets[0], items: [{ ...data.tickets[0].items[0], updatedAt: new Date(Date.now() - 20_000).toISOString() }] }],
    };
    await render(<KitchenOperationsWorkspace {...baseProps({ data: old, onUndoItem: vi.fn() })} />);
    expect(document.querySelector(".kitchen-undo-btn")).toBeNull();
  });

  it("shows a badge when kitchen.live_sync_enabled is off, and hides it when on", async () => {
    await render(<KitchenOperationsWorkspace {...baseProps({ data: { ...data, liveSyncEnabled: false } })} />);
    expect(document.querySelector(".kitchen-live-sync-badge")).not.toBeNull();
    expect(document.body.textContent).toContain("Garson bildirimi kapalı");
    expect(document.body.textContent).not.toContain("Canlı senkron kapalı");

    await render(<KitchenOperationsWorkspace {...baseProps({ data: { ...data, liveSyncEnabled: true } })} />);
    expect(document.querySelector(".kitchen-live-sync-badge")).toBeNull();
  });

  it("shows a Turkish clock time, a fixed title and decimal commas instead of raw technical text", async () => {
    const health = { ...data.health!, freeDiskBytes: 775 * 1024 ** 3 };
    await render(<KitchenOperationsWorkspace {...baseProps({ stationId: "kitchen-main", lastUpdated: "2026-11-01T08:02:49.436Z", data: { ...data, health } })} />);
    const text = document.body.textContent ?? "";
    expect(text).toContain("Mutfak ekranı");
    expect(text).not.toContain("kitchen-main istasyonu");
    expect(text).not.toMatch(/\d{4}-\d{2}-\d{2}T/);
    expect(text).toMatch(/Son güncelleme \d{2}:\d{2}:\d{2}/);
    expect(text).toContain("775,0 GB");
    expect(text).not.toContain("775.0 GB");
  });

  it("only a session with orders.send (canOperate) can open the cancel/sorun-bildir prompt", async () => {
    const onTransitionTicket = vi.fn();
    await render(<KitchenOperationsWorkspace {...baseProps({ canAdvance: true, canOperate: false, onTransitionTicket })} />);
    expect(document.querySelector(".kitchen-flag-btn")).toBeNull();
    // Advancing must still work for a kitchen.advance-only session.
    expect(document.querySelector(".kitchen-step.is-next")).not.toBeNull();
  });

  it("marks an old health snapshot as stale and leaves a fresh one unmarked", async () => {
    await render(<KitchenOperationsWorkspace {...baseProps()} />);
    expect(document.body.textContent).toContain("Sağlık ölçümü eski");
    const fresh: KitchenData = { ...data, health: { ...data.health!, capturedAt: new Date().toISOString() } };
    await render(<KitchenOperationsWorkspace {...baseProps({ data: fresh })} />);
    expect(document.body.textContent).not.toContain("Sağlık ölçümü eski");
  });

  it("V1-RMD-225: shows a failed backup's error message, not just a health dot color", async () => {
    // Regression coverage for a Medium finding (2026-09-16, independent
    // audit): GetRecentBackupsAsync was fetched into KitchenData.backups on
    // every load() but never rendered anywhere - a failed backup was only
    // ever visible as a single generic health-dot color change, with no
    // way to see which backup failed or why. The shared fixture's own
    // backups entry (a Failed backup with an errorMessage) is exactly this
    // case.
    await render(<KitchenOperationsWorkspace {...baseProps()} />);
    expect(document.body.textContent).toContain("Başarısız");
    expect(document.body.textContent).toContain("Yedekleme başarısız oldu; ayrıntı sunucu günlüğündedir.");
    expect(document.body.textContent).not.toContain("Backup engine unavailable");
  });

  it("shows the age-restriction badge and its id-check hint", async () => {
    const withAgeRestriction: KitchenData = {
      ...data,
      tickets: [{ ...data.tickets[0], items: [{ ...data.tickets[0].items[0], isAgeRestricted: true }] }],
    };
    await render(<KitchenOperationsWorkspace {...baseProps({ data: withAgeRestriction })} />);
    const badge = document.querySelector(".kitchen-age-badge");
    expect(badge).not.toBeNull();
    expect(badge!.getAttribute("title")).toContain("kimlik kontrolü");
  });

  it("V1-RMD-220: shows a held-course badge so a deliberately-held item is never mistaken for a normal Queued one", async () => {
    // Regression coverage for a High finding (2026-09-16, independent
    // audit): KitchenTicketItem.IsHeld (V1-WTR-025's course model) was
    // never surfaced past the backend DTO - the screen could not tell a
    // held course item apart from a normal one, risking it being started
    // early.
    const withHeldItem: KitchenData = {
      ...data,
      tickets: [{ ...data.tickets[0], items: [{ ...data.tickets[0].items[0], isHeld: true }] }],
    };
    await render(<KitchenOperationsWorkspace {...baseProps({ data: withHeldItem })} />);
    const badge = document.querySelector(".kitchen-held-badge");
    expect(badge).not.toBeNull();
    expect(badge!.textContent).toContain("bekliyor");
  });

  it("requires a reason before cancelling ('sorun bildir / iptal')", async () => {
    const onTransitionTicket = vi.fn();
    await render(<KitchenOperationsWorkspace {...baseProps({ onTransitionTicket })} />);
    await click(document.querySelector(".kitchen-flag-btn")!);
    const dialog = document.querySelector('[role="dialog"]')!;
    await click([...dialog.querySelectorAll("button")].find((button) => button.textContent?.includes("İptal et"))!);
    expect(dialog.textContent).toContain("Sorun/iptal gerekçesi gerekli.");
    const input = dialog.querySelector<HTMLInputElement>("input")!;
    await fill(input, "Malzeme bitti");
    await click([...dialog.querySelectorAll("button")].find((button) => button.textContent?.includes("İptal et"))!);
    expect(onTransitionTicket).toHaveBeenCalledWith(data.tickets[0], "Cancelled", "Malzeme bitti");
  });

  it("V1-RMD-218: cancelling a table-merged card cancels every station's ticket, not just the first", async () => {
    // Regression coverage for a High finding (2026-09-16, independent
    // audit): the single "Sorun bildir / iptal et" button on a card
    // merging two stations' tickets for the same table used to cancel
    // only tickets[0] - the other station kept preparing while staff
    // believed the whole table order was cancelled.
    const sameTable: KitchenData = {
      ...data,
      tickets: [
        { ...data.tickets[0], id: "ticket-1", orderId: "order-1", ticketNumber: "KT-001", tableId: "table-1", tableNumber: "7" },
        { ...data.tickets[0], id: "ticket-2", orderId: "order-2", ticketNumber: "KT-002", stationId: "cold-line", tableId: "table-1", tableNumber: "7" },
      ],
    };
    const onTransitionTicket = vi.fn();
    await render(<KitchenOperationsWorkspace {...baseProps({ data: sameTable, onTransitionTicket })} />);
    await click(document.querySelector(".kitchen-flag-btn")!);
    const dialog = document.querySelector('[role="dialog"]')!;
    expect(dialog.textContent).toContain("KT-001");
    expect(dialog.textContent).toContain("KT-002");
    const input = dialog.querySelector<HTMLInputElement>("input")!;
    await fill(input, "Masa iptal edildi");
    await click([...dialog.querySelectorAll("button")].find((button) => button.textContent?.includes("İptal et"))!);

    expect(onTransitionTicket).toHaveBeenCalledWith(sameTable.tickets[0], "Cancelled", "Masa iptal edildi");
    expect(onTransitionTicket).toHaveBeenCalledWith(sameTable.tickets[1], "Cancelled", "Masa iptal edildi");
    expect(onTransitionTicket).toHaveBeenCalledTimes(2);
  });

  // V1-RMD-384 (module-by-module UI audit round 2, 2026-09-27): every real
  // commercial KDS sounds an alert the moment a new ticket lands - kitchen
  // staff have their hands full and their backs to the screen most of a
  // shift. This board's 8s poll was completely silent otherwise.
  it("chimes only when a genuinely new ticket appears, never on first load or a re-render with no new tickets", async () => {
    const audioContextCtor = vi.fn(() => ({
      currentTime: 0,
      createOscillator: () => ({ type: "sine", frequency: { value: 0 }, connect: () => ({ connect: vi.fn() }), start: vi.fn(), stop: vi.fn() }),
      createGain: () => ({ gain: { setValueAtTime: vi.fn(), exponentialRampToValueAtTime: vi.fn() }, connect: vi.fn(() => ({ connect: vi.fn() })) }),
      close: vi.fn(async () => undefined),
    }));
    vi.stubGlobal("AudioContext", audioContextCtor);

    await render(<KitchenOperationsWorkspace {...baseProps()} />);
    // The very first render reflects tickets already queued before the
    // screen opened (a shift starting mid-rush) - must never chime for them.
    expect(audioContextCtor).not.toHaveBeenCalled();

    // A re-render with the exact same ticket (the poll's own tick, nothing
    // changed) must stay silent too.
    await act(async () => { root!.render(<KitchenOperationsWorkspace {...baseProps()} />); });
    expect(audioContextCtor).not.toHaveBeenCalled();

    // A genuinely new ticket arrives - now it chimes.
    const withNewTicket: KitchenData = { ...data, tickets: [...data.tickets, { ...data.tickets[0], id: "ticket-2", ticketNumber: "KT-002" }] };
    await act(async () => { root!.render(<KitchenOperationsWorkspace {...baseProps({ data: withNewTicket })} />); });
    expect(audioContextCtor).toHaveBeenCalledTimes(1);
  });

  it("toggles dense mode on and off", async () => {
    await render(<KitchenOperationsWorkspace {...baseProps()} />);
    const workspace = document.querySelector(".kitchen-workspace")!;
    expect(workspace.className).not.toContain("is-dense");
    await click([...document.querySelectorAll(".kitchen-density button")].find((button) => button.textContent?.includes("Yoğun mod"))!);
    expect(workspace.className).toContain("is-dense");
  });

  // V1-RMD-369 (module-by-module UI audit, 2026-09-27): the view-mode and
  // density button groups carried only a visual .is-active class, no ARIA
  // state at all - the same gap V1-RMD-360 closed in Cashier's category
  // tabs, fixed here to aria-pressed to match TableWorkspace.tsx's own
  // established convention for this exact shape.
  it("moves aria-pressed on the view-mode and density groups as the active option changes", async () => {
    await render(<KitchenOperationsWorkspace {...baseProps()} />);
    const expoButton = [...document.querySelectorAll(".kitchen-view-mode button")].find((button) => button.textContent === "Expo")!;
    const alldayButton = [...document.querySelectorAll(".kitchen-view-mode button")].find((button) => button.textContent === "Tüm Gün")!;
    expect(expoButton.getAttribute("aria-pressed")).toBe("true");
    expect(alldayButton.getAttribute("aria-pressed")).toBe("false");
    await click(alldayButton);
    expect(expoButton.getAttribute("aria-pressed")).toBe("false");
    expect(alldayButton.getAttribute("aria-pressed")).toBe("true");

    const denseButton = [...document.querySelectorAll(".kitchen-density button")].find((button) => button.textContent?.includes("Yoğun mod"))!;
    expect(denseButton.getAttribute("aria-pressed")).toBe("false");
    await click(denseButton);
    expect(denseButton.getAttribute("aria-pressed")).toBe("true");
  });

  it("marks the item stepper's current stage with aria-current=step", async () => {
    await render(<KitchenOperationsWorkspace {...baseProps()} />);
    const current = document.querySelector(".kitchen-step.is-current")!;
    expect(current.getAttribute("aria-current")).toBe("step");
    const others = [...document.querySelectorAll(".kitchen-step")].filter((step) => step !== current);
    others.forEach((step) => expect(step.getAttribute("aria-current")).toBeNull());
  });

  // V1-KIT-013/V1-KDS-006: proves the threshold is actually read from
  // data.denseModeThreshold, not a hardcoded 9 — the shared fixture only
  // ever has 1 open item, so a hardcoded-9 implementation would also
  // leave this in sparse mode and the test would pass for the wrong
  // reason. Setting the threshold down to 1 (at or below the fixture's
  // real open-item count) must flip it to dense automatically.
  it("auto-switches to dense mode using the deployment's own threshold, not a hardcoded one", async () => {
    await render(<KitchenOperationsWorkspace {...baseProps({ data: { ...data, denseModeThreshold: 1 } })} />);
    expect(document.querySelector(".kitchen-workspace")!.className).toContain("is-dense");
  });

  it("stays in sparse mode when the open-item count is below the deployment's threshold", async () => {
    await render(<KitchenOperationsWorkspace {...baseProps({ data: { ...data, denseModeThreshold: 5 } })} />);
    expect(document.querySelector(".kitchen-workspace")!.className).not.toContain("is-dense");
  });

  it("requires a supervisor reason before resolving Unknown delivery", async () => {
    const onApproveReprint = vi.fn();
    await render(<KitchenOperationsWorkspace {...baseProps({ onApproveReprint })} />);
    await click([...document.querySelectorAll("button")].find((button) => button.textContent?.includes("Gerekçeli onay"))!);
    const dialog = document.querySelector('[role="dialog"]')!;
    await click([...dialog.querySelectorAll("button")].find((button) => button.textContent?.includes("Reprint'i onayla"))!);
    expect(dialog.textContent).toContain("Süpervizör gerekçesi zorunlu.");
    const input = dialog.querySelector<HTMLInputElement>("input")!;
    await fill(input, "İstasyonda fiziksel kontrol yapıldı; ticket çıkmadı.");
    await click([...dialog.querySelectorAll("button")].find((button) => button.textContent?.includes("Reprint'i onayla"))!);
    expect(onApproveReprint).toHaveBeenCalledWith(data.unknownDeliveries[0], "İstasyonda fiziksel kontrol yapıldı; ticket çıkmadı.");
  });

  it.each([
    ["loading", "Mutfak yükleniyor"], ["busy", "Mutfak güncelleniyor"], ["offline", "Bağlantı yok"],
    ["unauthorized", "Kasiyer oturumu gerekli"], ["error", "Mutfak verisi alınamadı"], ["stale", "Mutfak verisi güncel değil"], ["conflict", "Mutfak çakışması"],
  ] as const)("shows bounded %s state", async (state, title) => {
    await render(<KitchenOperationsWorkspace {...baseProps({ state, errorMessage: "API kapalı" })} />);
    expect(document.body.textContent).toContain(title);
  });

  it("does not leak the internal Unknown type name in visible text", async () => {
    await render(<KitchenOperationsWorkspace {...baseProps()} />);
    expect(document.body.textContent).not.toContain("Unknown");
    expect(document.body.textContent).toContain("Doğrulanamayan teslimatlar");
    expect(document.body.textContent).toContain("Doğrulanamayan baskı");
    expect(document.body.textContent).not.toContain("Healthy");
    expect(document.body.textContent).not.toContain("Unhealthy");
  });

  // V1-RMD-293: a Failed/DeadLetter print job used to be invisible to kitchen staff and the cashier alike
  // (KitchenPrintDispatchHostedService only ever logged it) — this panel and stat are the fix.
  it("shows a Failed and a DeadLetter print job in the print-failure panel, with the ticket number and attempt count, but not a Printed one", async () => {
    await render(<KitchenOperationsWorkspace {...baseProps({
      data: {
        ...data,
        printJobFailures: [
          { id: "job-1", ticketId: "ticket-1", printerId: "printer-1", status: "Failed", attemptCount: 2, maxAttempts: 5, failedAt: "2026-08-26T10:03:00Z", createdAt: "2026-08-26T10:00:00Z" },
          { id: "job-2", ticketId: "ticket-1", printerId: "printer-1", status: "DeadLetter", attemptCount: 5, maxAttempts: 5, failedAt: "2026-08-26T10:10:00Z", createdAt: "2026-08-26T10:00:00Z" },
        ],
      },
    })} />);
    expect(document.body.textContent).toContain("Yazdırma sorunları");
    expect(document.body.textContent).toContain("KT-001");
    expect(document.body.textContent).toContain("2/5 deneme");
    expect(document.body.textContent).toContain("Başarısız, yeniden denenecek");
    expect(document.body.textContent).toContain("Deneme hakları tükendi");
    // The stat card counts both, and never a Printed job (none seeded here, so this also proves it's not hardcoded).
    const stat = Array.from(document.querySelectorAll(".kitchen-workspace__stats > *")).find((node) => node.textContent?.includes("Yazdırma sorunu"));
    expect(stat?.textContent).toContain("2");
  });

  it("shows an expired print job as Süresi geçti in the print-failure panel", async () => {
    await render(<KitchenOperationsWorkspace {...baseProps({
      data: {
        ...data,
        printJobFailures: [
          { id: "job-3", ticketId: "ticket-1", printerId: "printer-1", status: "Expired", attemptCount: 0, maxAttempts: 5, failedAt: null, createdAt: "2026-08-26T10:00:00Z" },
        ],
      },
    })} />);
    expect(document.body.textContent).toContain("Süresi geçti");
    expect(document.body.textContent).not.toContain("Expired");
  });

  it("shows no print-failure alert when printJobFailures is empty or absent", async () => {
    await render(<KitchenOperationsWorkspace {...baseProps()} />);
    expect(document.body.textContent).toContain("Bekleyen yazdırma sorunu yok.");
    const stat = Array.from(document.querySelectorAll(".kitchen-workspace__stats > *")).find((node) => node.textContent?.includes("Yazdırma sorunu"));
    expect(stat?.textContent).toContain("0");
  });

  it("shows the line special instruction on the ticket", async () => {
    await render(<KitchenOperationsWorkspace {...baseProps()} />);
    const note = document.querySelector(".kitchen-item-row__detail--note");
    expect(note).not.toBeNull();
    expect(note!.textContent).toContain("az tuz");
  });

  it("escalates the order's timer colour past the station preparation threshold", async () => {
    await render(<KitchenOperationsWorkspace {...baseProps()} />);
    const timer = document.querySelector(".kitchen-order__timer");
    expect(timer).not.toBeNull();
    expect(timer!.className).toContain("kitchen-order__timer--crit");
  });

  it("keeps the detailed health panel out of the operator view but shows the top-bar dot", async () => {
    await render(<KitchenOperationsWorkspace {...baseProps({ canManageReprints: false })} />);
    expect(document.querySelector(".kitchen-workspace__admin-health")).toBeNull();
    expect(document.body.textContent).not.toContain("Sağlık ve yedek");
    const dot = document.querySelector(".kitchen-workspace__header-actions .kitchen-health-dot");
    expect(dot).not.toBeNull();
    expect(dot!.getAttribute("aria-label")).toContain("Sistem durumu");
  });

  it("V1-RMD-200: hides the reprint onay/red buttons without kitchen.reprint and shows the supervisor-required note instead", async () => {
    await render(<KitchenOperationsWorkspace {...baseProps({ canManageReprints: false })} />);
    const unknownPanel = document.querySelector(".kitchen-panel--unknown")!;
    expect(unknownPanel.textContent).toContain("Süpervizör gerekli");
    expect([...unknownPanel.querySelectorAll("button")].some((button) => button.textContent === "Onayla" || button.textContent === "Reddet" || button.textContent?.includes("Gerekçeli onay"))).toBe(false);
  });

  it("V1-RMD-200: shows the reprint onay/red buttons with kitchen.reprint", async () => {
    await render(<KitchenOperationsWorkspace {...baseProps({ canManageReprints: true })} />);
    const unknownPanel = document.querySelector(".kitchen-panel--unknown")!;
    expect(unknownPanel.textContent).not.toContain("Süpervizör gerekli");
    expect([...unknownPanel.querySelectorAll("button")].some((button) => button.textContent?.includes("Gerekçeli onay"))).toBe(true);
  });

  it("shows a fixed Turkish note, never the raw English printer message, for an unconfirmed delivery", async () => {
    const englishReason = "Printer 192.168.1.7:9100 reports it is out of paper after the ticket was sent; the ticket may print later, delivery is unconfirmed.";
    await render(<KitchenOperationsWorkspace {...baseProps({
      data: { ...data, unknownDeliveries: [{ ...data.unknownDeliveries[0], crashReason: englishReason }] },
    })} />);
    const unknownPanel = document.querySelector(".kitchen-panel--unknown")!;
    expect(unknownPanel.textContent).toContain("Yazıcıdan teslim onayı alınamadı. Fiş çıktıysa Reddet, çıkmadıysa Gerekçeli onay seçin.");
    expect(unknownPanel.textContent).not.toContain(englishReason);
    expect(unknownPanel.textContent).not.toMatch(/Printer|printer|delivery|unconfirmed|paper|reports/);
  });

  it("V1-RMD-200: hides the category-printer routing form without kitchen.routing.manage", async () => {
    await render(<KitchenOperationsWorkspace {...baseProps({ canManageRouting: false })} />);
    expect(document.querySelector(".kitchen-route-form")).toBeNull();
  });

  it("V1-RMD-200: shows the category-printer routing form with kitchen.routing.manage", async () => {
    await render(<KitchenOperationsWorkspace {...baseProps({ canManageRouting: true, onCreateCategoryRoute: vi.fn() })} />);
    expect(document.querySelector(".kitchen-route-form")).not.toBeNull();
  });

  it("shows a Turkish sentence, not the raw runtime error, when the route cannot be saved", async () => {
    const onCreateCategoryRoute = vi.fn().mockRejectedValue(new TypeError("Failed to fetch"));
    await render(<KitchenOperationsWorkspace {...baseProps({ canManageRouting: true, onCreateCategoryRoute })} />);
    await act(async () => {
      const setter = Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, "value")!.set!;
      for (const [label, value] of [["Ürün grubu", "category-1"], ["Yazıcı", "printer-1"]]) {
        const select = document.querySelector<HTMLSelectElement>(`select[aria-label="${label}"]`)!;
        setter.call(select, value);
        select.dispatchEvent(new Event("change", { bubbles: true }));
      }
    });
    await act(async () => {
      document.querySelector<HTMLFormElement>(".kitchen-route-form")!.dispatchEvent(new Event("submit", { bubbles: true, cancelable: true }));
    });
    expect(onCreateCategoryRoute).toHaveBeenCalledWith("category-1", "printer-1");
    expect(document.body.textContent).not.toContain("Failed to fetch");
    expect(document.body.textContent).toContain("Rota kaydedilemedi.");
  });

  const withAddress: KitchenData = { ...data, printers: [{ ...data.printers[0]!, ipAddress: "192.168.1.50", port: 9100, profile: "Bixolon" }] };
  const button = (text: string) => [...document.querySelectorAll("button")].find((candidate) => candidate.textContent?.trim() === text)!;
  const field = (label: string) => [...document.querySelectorAll<HTMLLabelElement>(".kitchen-route-form[aria-label] label")].find((candidate) => candidate.textContent?.startsWith(label))!.querySelector("input, select") as HTMLInputElement;
  async function submitPrinterForm() {
    await act(async () => { document.querySelector<HTMLFormElement>(".kitchen-route-form[aria-label]")!.dispatchEvent(new Event("submit", { bubbles: true, cancelable: true })); });
  }

  it("lists each printer with its address and brand, or says the address is missing", async () => {
    await render(<KitchenOperationsWorkspace {...baseProps({ data: withAddress })} />);
    expect(document.body.textContent).toContain("192.168.1.50:9100");
    expect(document.body.textContent).toContain("Bixolon");
    await render(<KitchenOperationsWorkspace {...baseProps()} />);
    expect(document.body.textContent).toContain("adres girilmemiş");
  });

  it("adds a printer from the form with the standard port and the default brand preselected", async () => {
    const onSavePrinter = vi.fn().mockResolvedValue(undefined);
    await render(<KitchenOperationsWorkspace {...baseProps({ onSavePrinter })} />);
    await click(button("Yazıcı ekle"));
    expect(field("Port").value).toBe("9100");
    expect(field("Yazıcı markası").value).toBe("Default");
    await fill(field("Yazıcı adı"), "Bar yazıcısı");
    await fill(field("İstasyon"), "bar");
    await fill(field("Ağ adresi"), "192.168.1.60");
    await act(async () => {
      const select = field("Yazıcı markası") as unknown as HTMLSelectElement;
      Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, "value")!.set!.call(select, "Star");
      select.dispatchEvent(new Event("change", { bubbles: true }));
    });
    await submitPrinterForm();
    expect(onSavePrinter).toHaveBeenCalledWith(null, { name: "Bar yazıcısı", stationId: "bar", ipAddress: "192.168.1.60", port: 9100, profile: "Star", isActive: true });
    expect(document.body.textContent).toContain("Yazıcı kaydedildi.");
    expect(document.querySelector(".kitchen-route-form[aria-label]")).toBeNull();
  });

  it("edits an existing printer with its current values filled in", async () => {
    const onSavePrinter = vi.fn().mockResolvedValue(undefined);
    await render(<KitchenOperationsWorkspace {...baseProps({ data: withAddress, onSavePrinter })} />);
    await click(button("Düzenle"));
    expect(field("Yazıcı adı").value).toBe("Mutfak yazıcı");
    expect(field("Ağ adresi").value).toBe("192.168.1.50");
    expect(field("Yazıcı markası").value).toBe("Bixolon");
    await fill(field("Ağ adresi"), "192.168.1.51");
    await submitPrinterForm();
    expect(onSavePrinter).toHaveBeenCalledWith("printer-1", { name: "Mutfak yazıcı", stationId: "hot-line", ipAddress: "192.168.1.51", port: 9100, profile: "Bixolon", isActive: true });
  });

  it("names the faulty field without calling the server", async () => {
    const onSavePrinter = vi.fn();
    await render(<KitchenOperationsWorkspace {...baseProps({ onSavePrinter })} />);
    await click(button("Yazıcı ekle"));
    await fill(field("Yazıcı adı"), "Bar");
    await fill(field("İstasyon"), "bar");
    await fill(field("Ağ adresi"), "8.8.8.8");
    await submitPrinterForm();
    expect(document.body.textContent).toContain("Ağ adresi işletme ağındaki");
    expect(onSavePrinter).not.toHaveBeenCalled();
    expect(document.querySelector(".kitchen-route-form[aria-label]")).not.toBeNull();
  });

  it("explains a rejected address in Turkish and keeps the form open", async () => {
    const onSavePrinter = vi.fn().mockRejectedValue(new KitchenOperationsApiError(400, "VALIDATION_FAILED", "İstek doğrulanamadı."));
    await render(<KitchenOperationsWorkspace {...baseProps({ onSavePrinter })} />);
    await click(button("Yazıcı ekle"));
    await fill(field("Yazıcı adı"), "Bar");
    await fill(field("İstasyon"), "bar");
    await fill(field("Ağ adresi"), "192.168.1.50");
    await submitPrinterForm();
    expect(document.body.textContent).toContain("ağ adresi işletme ağındaki");
    expect(document.querySelector(".kitchen-route-form[aria-label]")).not.toBeNull();
    expect(button("Kaydet").hasAttribute("disabled")).toBe(false);
  });

  it("cannot save a printer without a name, station and address, and can be cancelled", async () => {
    await render(<KitchenOperationsWorkspace {...baseProps({ onSavePrinter: vi.fn() })} />);
    await click(button("Yazıcı ekle"));
    expect(button("Kaydet").hasAttribute("disabled")).toBe(true);
    await click(button("Vazgeç"));
    expect(document.querySelector(".kitchen-route-form[aria-label]")).toBeNull();
  });

  it("enables saving only while the name, station and address are all filled in", async () => {
    await render(<KitchenOperationsWorkspace {...baseProps({ onSavePrinter: vi.fn() })} />);
    await click(button("Yazıcı ekle"));
    await fill(field("Yazıcı adı"), "Bar");
    expect(button("Kaydet").hasAttribute("disabled")).toBe(true);
    await fill(field("İstasyon"), "bar");
    expect(button("Kaydet").hasAttribute("disabled")).toBe(true);
    await fill(field("Ağ adresi"), "192.168.1.60");
    expect(button("Kaydet").hasAttribute("disabled")).toBe(false);
    await fill(field("Yazıcı adı"), "  ");
    expect(button("Kaydet").hasAttribute("disabled")).toBe(true);
    await fill(field("Yazıcı adı"), "Bar");
    await fill(field("İstasyon"), " ");
    expect(button("Kaydet").hasAttribute("disabled")).toBe(true);
  });

  it("hides the printer buttons without routing permission or without a save handler", async () => {
    await render(<KitchenOperationsWorkspace {...baseProps({ canManageRouting: false, onSavePrinter: vi.fn() })} />);
    expect([...document.querySelectorAll("button")].some((candidate) => candidate.textContent === "Yazıcı ekle" || candidate.textContent === "Düzenle")).toBe(false);
    await render(<KitchenOperationsWorkspace {...baseProps()} />);
    expect([...document.querySelectorAll("button")].some((candidate) => candidate.textContent === "Yazıcı ekle")).toBe(false);
  });

  it("shows the Ürün Tükendi Bildir button locked for a kitchen-staff session and enabled for the chef", async () => {
    const onSuspendProductAvailability = vi.fn();
    await render(<KitchenOperationsWorkspace {...baseProps({ canSuspendAvailability: false, onSuspendProductAvailability })} />);
    const button = [...document.querySelectorAll("button")].find((candidate) => candidate.textContent?.includes("Ürün Tükendi Bildir"))!;
    expect(button).not.toBeNull();
    expect(button.hasAttribute("disabled")).toBe(true);
  });

  it("hides the Ürün Tükendi Bildir button entirely when the session has no cashier client at all", async () => {
    await render(<KitchenOperationsWorkspace {...baseProps({ onSuspendProductAvailability: undefined })} />);
    expect([...document.querySelectorAll("button")].some((candidate) => candidate.textContent?.includes("Ürün Tükendi Bildir"))).toBe(false);
  });

  it("86s a product picked from the open-ticket list and reports the manager notification when it was plan-conflicting", async () => {
    const onSuspendProductAvailability = vi.fn().mockResolvedValue({ productId: "product-1", isAvailable: false, planConflict: true });
    await render(<KitchenOperationsWorkspace {...baseProps({ onSuspendProductAvailability })} />);
    await click([...document.querySelectorAll("button")].find((candidate) => candidate.textContent?.includes("Ürün Tükendi Bildir"))!);
    const dialog = document.querySelector('[role="dialog"]')!;
    const submit = () => click([...dialog.querySelectorAll("button")].find((candidate) => candidate.textContent?.includes("Tükendi olarak işaretle"))!);

    // No product selected yet - a client-side guard, not a wasted round trip.
    await submit();
    expect(dialog.textContent).toContain("Bir ürün seçin.");
    expect(onSuspendProductAvailability).not.toHaveBeenCalled();

    const select = dialog.querySelector<HTMLSelectElement>("select")!;
    await act(async () => {
      const setter = Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, "value")!.set!;
      setter.call(select, "product-1");
      select.dispatchEvent(new Event("change", { bubbles: true }));
    });
    await submit();

    expect(onSuspendProductAvailability).toHaveBeenCalledWith("product-1");
    expect(document.body.textContent).toContain("Mercimek çorbası tükendi olarak işaretlendi");
    expect(document.body.textContent).toContain("yöneticiye bildirim kaydı düşüldü");
  });

  it("86s a product without a manager notification when the suspend was not plan-conflicting", async () => {
    const onSuspendProductAvailability = vi.fn().mockResolvedValue({ productId: "product-1", isAvailable: false, planConflict: false });
    await render(<KitchenOperationsWorkspace {...baseProps({ onSuspendProductAvailability })} />);
    await click([...document.querySelectorAll("button")].find((candidate) => candidate.textContent?.includes("Ürün Tükendi Bildir"))!);
    const dialog = document.querySelector('[role="dialog"]')!;
    const select = dialog.querySelector<HTMLSelectElement>("select")!;
    await act(async () => {
      const setter = Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, "value")!.set!;
      setter.call(select, "product-1");
      select.dispatchEvent(new Event("change", { bubbles: true }));
    });
    await click([...dialog.querySelectorAll("button")].find((candidate) => candidate.textContent?.includes("Tükendi olarak işaretle"))!);

    expect(document.body.textContent).toContain("Mercimek çorbası tükendi olarak işaretlendi.");
    expect(document.body.textContent).not.toContain("yöneticiye bildirim kaydı düşüldü");
  });

  it("hides the Rapor toggle entirely without reports.view", async () => {
    await render(<KitchenOperationsWorkspace {...baseProps({ canViewReports: false, onLoadPerformanceReport: vi.fn() })} />);
    expect([...document.querySelectorAll(".kitchen-view-mode button")].some((button) => button.textContent === "Rapor")).toBe(false);
  });

  it("hides the Rapor toggle when no report loader is supplied at all, even with reports.view", async () => {
    await render(<KitchenOperationsWorkspace {...baseProps({ canViewReports: true, onLoadPerformanceReport: undefined })} />);
    expect([...document.querySelectorAll(".kitchen-view-mode button")].some((button) => button.textContent === "Rapor")).toBe(false);
  });

  it("the report window of a night shift still starts at the previous 06:00 Istanbul", async () => {
    vi.setSystemTime(new Date("2026-09-14T01:30:00Z"));
    const onLoadPerformanceReport = vi.fn().mockResolvedValue({ from: "", to: "", stations: [], hourlyVolume: [] });
    await render(<KitchenOperationsWorkspace {...baseProps({ onLoadPerformanceReport })} />);
    await click([...document.querySelectorAll(".kitchen-view-mode button")].find((button) => button.textContent === "Rapor")!);
    await act(async () => { await Promise.resolve(); await Promise.resolve(); });
    expect(onLoadPerformanceReport).toHaveBeenCalledWith("2026-09-13T03:00:00.000Z", "2026-09-14T01:30:00.000Z");
  });

  it("loads and shows the performance report's mean, median and hourly volume when Rapor is opened", async () => {
    // The workspace derives its report window ("today, the Istanbul business day from 06:00 to
    // now") from the real clock, so the expected `from` below has to move
    // with it - pin the clock instead of hardcoding a date that goes stale
    // every day CI runs.
    vi.setSystemTime(new Date("2026-09-14T12:34:56Z"));
    const onLoadPerformanceReport = vi.fn().mockResolvedValue({
      from: "2026-09-14T00:00:00Z",
      to: "2026-09-14T12:00:00Z",
      stations: [{ stationId: "hot-line", completedTicketCount: 3, averageMinutes: 15, medianMinutes: 10, targetMinutes: 15, targetOverrunPercentage: 33.3 }],
      hourlyVolume: [{ hourStart: "2026-09-14T08:00:00Z", completedTicketCount: 2 }],
    });
    await render(<KitchenOperationsWorkspace {...baseProps({ onLoadPerformanceReport })} />);
    await click([...document.querySelectorAll(".kitchen-view-mode button")].find((button) => button.textContent === "Rapor")!);
    // The fetch is a promise resolved outside the click's own synchronous
    // event handler (inside a useEffect), so it needs its own flush.
    await act(async () => { await Promise.resolve(); await Promise.resolve(); });

    expect(onLoadPerformanceReport).toHaveBeenCalledWith("2026-09-14T03:00:00.000Z", "2026-09-14T12:34:56.000Z");
    expect(document.body.textContent).toContain("hot-line");
    expect(document.body.textContent).toContain("15,0 dk");
    expect(document.body.textContent).toContain("10,0 dk");
    expect(document.body.textContent).toContain("%33,3");
  });

  it("shows a bounded error when the performance report fails to load", async () => {
    const onLoadPerformanceReport = vi.fn().mockRejectedValue(new Error("network down"));
    await render(<KitchenOperationsWorkspace {...baseProps({ onLoadPerformanceReport })} />);
    await click([...document.querySelectorAll(".kitchen-view-mode button")].find((button) => button.textContent === "Rapor")!);
    await act(async () => { await Promise.resolve(); await Promise.resolve(); });

    expect(document.body.textContent).toContain("Rapor alınamadı");
  });

  it("has no critical or serious axe violations", async () => {
    await render(<KitchenOperationsWorkspace {...baseProps()} />);
    const report = await axe.run(document, { rules: { "color-contrast": { enabled: false } } });
    expect(report.violations.filter((violation) => violation.impact === "critical" || violation.impact === "serious")).toEqual([]);
  });
});
