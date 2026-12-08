// @vitest-environment jsdom

import { act, type ReactElement } from "react";
import { createRoot, type Root } from "react-dom/client";
import { afterEach, describe, expect, it, vi } from "vitest";
import { createStockClient, type StockClient } from "./stockApi";
import { StockSection } from "./index";
import { ManagementApiError } from "../management/http";

(globalThis as typeof globalThis & { IS_REACT_ACT_ENVIRONMENT: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

function fakeClient(overrides: Partial<StockClient> = {}): StockClient {
  return {
    listItems: vi.fn().mockResolvedValue([
      { id: "i1", code: "UN-01", name: "Un", itemType: "RawMaterial", trackingUnitCode: "kg", defaultLocationId: "l1", isActive: true, reorderPoint: 5 },
    ]),
    listLocations: vi.fn().mockResolvedValue([{ id: "l1", code: "DEPO", name: "Ana depo", locationType: "ColdStorage", isActive: true }]),
    createItem: vi.fn().mockResolvedValue(undefined),
    createLocation: vi.fn().mockResolvedValue(undefined),
    setReorderPoint: vi.fn().mockResolvedValue(undefined),
    setDefaultLocation: vi.fn().mockResolvedValue(undefined),
    recordCount: vi.fn().mockResolvedValue(undefined),
    recordWaste: vi.fn().mockResolvedValue(undefined),
    getCriticalStock: vi.fn().mockResolvedValue({
      items: [{ stockItemId: "i1", stockItemName: "Un", trackingUnitCode: "kg", locationName: "Ana depo", onHandQuantity: 3, availableQuantity: 2, criticalThreshold: 5, isCritical: true }],
      totalCriticalItemsCount: 1,
    }),
    getVariance: vi.fn().mockResolvedValue({
      items: [{ stockItemId: "i1", stockItemName: "Un", trackingUnitCode: "kg", locationName: "Ana depo", actualUsage: 10, theoreticalUsage: 8, varianceQuantity: 2, variancePercentage: 0.25 }],
      excludedForMissingCountsCount: 4,
      excludedForAmbiguousLocationCount: 0,
    }),
    listTargets: vi.fn().mockImplementation(async (kind: string) => kind === "product"
      ? [{ id: "p1", name: "Mercimek çorbası" }] : [{ id: "m1", name: "Ekstra peynir" }]),
    listMappings: vi.fn().mockResolvedValue([{ stockItemId: "i1", stockItemName: "Un", quantityMultiplier: 0.25, notes: null, availableQuantity: 12 }]),
    assignMapping: vi.fn().mockResolvedValue(undefined),
    removeMapping: vi.fn().mockResolvedValue(undefined),
    listWaste: vi.fn().mockResolvedValue([
      { id: "w1", stockItemId: "i1", wasteSource: "Production", quantity: 2, unitCode: "kg", reason: "Yandı", recordedAt: "2026-09-30T10:00:00Z" },
    ]),
    listConfigurationGaps: vi.fn().mockResolvedValue([]),
    ...overrides,
  };
}

const manager = new Set(["reports.view", "inventory.manage"]);

describe("stock section", () => {
  let root: Root | null = null;
  async function render(element: ReactElement) {
    document.documentElement.lang = "tr";
    document.body.innerHTML = '<div id="root"></div>';
    root = createRoot(document.getElementById("root")!);
    await act(async () => root!.render(element));
  }
  const buttons = () => [...document.querySelectorAll("button")].map((button) => button.textContent);
  const press = async (text: string) => {
    const button = [...document.querySelectorAll("button")].find((candidate) => candidate.textContent === text)!;
    await act(async () => button.click());
  };
  const type = async (id: string, value: string) => {
    const input = document.getElementById(id) as HTMLInputElement | HTMLSelectElement;
    const proto = input instanceof HTMLSelectElement ? HTMLSelectElement.prototype : HTMLInputElement.prototype;
    await act(async () => {
      Object.getOwnPropertyDescriptor(proto, "value")!.set!.call(input, value);
      input.dispatchEvent(new Event(input instanceof HTMLSelectElement ? "change" : "input", { bubbles: true }));
    });
  };
  const submit = async (label: string) => {
    const form = document.querySelector(`form[aria-label="${label}"]`)!;
    await act(async () => { form.dispatchEvent(new Event("submit", { bubbles: true, cancelable: true })); });
  };
  afterEach(async () => { if (root) await act(async () => root!.unmount()); root = null; vi.restoreAllMocks(); });

  it("a view-only session sees the reports and never reads or changes stock items", async () => {
    const client = fakeClient();
    await render(<StockSection client={client} capabilities={new Set(["reports.view"])} />);
    expect(document.body.textContent).toContain("Kritik stok");
    expect(document.body.textContent).toContain("Gerçek ve teorik kullanım farkı");
    expect(document.body.textContent).not.toContain("Stok kalemleri");
    expect(client.listItems).not.toHaveBeenCalled();
    for (const forbidden of ["Sayım gir", "Fire kaydet", "Sipariş noktası", "Ekle"]) expect(buttons()).not.toContain(forbidden);
  });

  it("shows the variance percentage from a ratio as a percent", async () => {
    await render(<StockSection client={fakeClient()} capabilities={new Set(["reports.view"])} />);
    const cells = [...document.querySelectorAll("td")].map((cell) => cell.textContent);

    expect(cells).toContain("%25");
  });

  it("a manager sees the item and location tools", async () => {
    await render(<StockSection client={fakeClient()} capabilities={manager} />);
    expect(buttons()).toEqual(expect.arrayContaining(["Sayım gir", "Fire kaydet", "Sipariş noktası", "Ekle"]));
    expect(document.body.textContent).toContain("Açılış veya kapanış sayımı eksik olduğu için dışarıda kalan kalem sayısı: 4");
  });

  it("a manager sees the mappings whose stock item has no default location", async () => {
    const client = fakeClient({
      listConfigurationGaps: vi.fn().mockResolvedValue([{ kind: "product", mappedId: "p1", stockItemId: "i1", stockItemName: "Burger Ekmeği" }]),
    });
    await render(<StockSection client={client} capabilities={manager} />);
    expect(document.body.textContent).toContain("Varsayılan lokasyonu eksik stok kalemleri");
    expect(document.body.textContent).toContain("Burger Ekmeği");
    expect(document.body.textContent).toContain("Ürün eşlemesi");
  });

  it("tells the manager how many items were left out because their usage has no single location", async () => {
    const client = fakeClient({
      getVariance: vi.fn().mockResolvedValue({ items: [], excludedForMissingCountsCount: 0, excludedForAmbiguousLocationCount: 2 }),
    });
    await render(<StockSection client={client} capabilities={manager} />);
    expect(document.body.textContent).toContain("Teorik tüketimi tek bir konuma bağlanamayıp rapor dışı kalan kalem sayısı (varsayılan konumu yok ve tam bir konumda sayılmıyor, ya da varsayılan konumunda sayımı yok): 2");
  });

  it("shows Turkish labels and never a raw enum value", async () => {
    await render(<StockSection client={fakeClient()} capabilities={manager} />);
    const text = document.body.textContent ?? "";
    for (const raw of ["RawMaterial", "ColdStorage", "Spoilage"]) expect(text).not.toContain(raw);
    expect(text).toContain("Hammadde");
    expect(text).toContain("Soğuk hava deposu");
  });

  it("a count accepts a decimal comma and sends the chosen location", async () => {
    const client = fakeClient();
    await render(<StockSection client={client} capabilities={manager} />);
    await press("Sayım gir");
    await type("stock-quantity", "12,5");
    await submit("Un");
    expect(client.recordCount).toHaveBeenCalledWith("i1", "l1", 12.5, "");
  });

  it("waste uses the item's own unit and refuses a non-number without calling the server", async () => {
    const client = fakeClient();
    await render(<StockSection client={client} capabilities={manager} />);
    await press("Fire kaydet");
    await type("stock-quantity", "abc");
    await submit("Un");
    expect(document.querySelector('[role="alert"]')?.textContent).toBe("Geçerli bir sayı girin.");
    expect(client.recordWaste).not.toHaveBeenCalled();
    await type("stock-quantity", "2");
    await type("stock-source", "Spoilage");
    await type("stock-reason", "Küflenmiş");
    await submit("Un");
    expect(client.recordWaste).toHaveBeenCalledWith("i1", { stockLocationId: "l1", wasteSource: "Spoilage", quantity: 2, unitCode: "kg", reason: "Küflenmiş" });
  });

  it("an empty reorder point clears the threshold", async () => {
    const client = fakeClient();
    await render(<StockSection client={client} capabilities={manager} />);
    await press("Sipariş noktası");
    await type("stock-reorder", "");
    await submit("Un");
    expect(client.setReorderPoint).toHaveBeenCalledWith("i1", null);
  });

  it("changes the default location starting from the current one, and an empty choice clears it", async () => {
    const client = fakeClient({ listLocations: vi.fn().mockResolvedValue([
      { id: "l1", code: "DEPO", name: "Ana depo", locationType: "ColdStorage", isActive: true },
      { id: "l2", code: "MUTFAK", name: "Mutfak", locationType: "Warehouse", isActive: true },
    ]) });
    await render(<StockSection client={client} capabilities={manager} />);
    await press("Konumu değiştir");
    expect((document.getElementById("stock-location") as HTMLSelectElement).value).toBe("l1");
    expect(document.getElementById("stock-quantity")).toBeNull();

    await type("stock-location", "l2");
    await submit("Un");
    expect(client.setDefaultLocation).toHaveBeenLastCalledWith("i1", "l2");
    expect(document.body.textContent).toContain("Varsayılan konum kaydedildi.");

    await press("Konumu değiştir");
    await type("stock-location", "");
    await submit("Un");
    expect(client.setDefaultLocation).toHaveBeenLastCalledWith("i1", null);
  });

  it("the server's Turkish reason is shown as is", async () => {
    const client = fakeClient({ recordWaste: vi.fn().mockRejectedValue(new ManagementApiError(409, "INSUFFICIENT_STOCK", "Rafta bu kadar stok yok.")) });
    await render(<StockSection client={client} capabilities={manager} />);
    await press("Fire kaydet");
    await type("stock-quantity", "99");
    await submit("Un");
    expect(document.querySelector('[role="alert"]')?.textContent).toBe("Rafta bu kadar stok yok.");
  });

  it("shows the server's reason when the default location is locked by stock, and offers no location change without inventory.manage", async () => {
    const client = fakeClient({ setDefaultLocation: vi.fn().mockRejectedValue(new ManagementApiError(409, "STOCK_LOCATION_LOCKED", "Bu kalemin stoku var; varsayılan konumu değiştirilemez.")) });
    await render(<StockSection client={client} capabilities={manager} />);
    await press("Konumu değiştir");
    await submit("Un");
    expect(document.querySelector('[role="alert"]')?.textContent).toBe("Bu kalemin stoku var; varsayılan konumu değiştirilemez.");

    await render(<StockSection client={fakeClient()} capabilities={new Set(["reports.view"])} />);
    expect(buttons()).not.toContain("Konumu değiştir");
  });

  it("a new item is created with the chosen type and an optional default location", async () => {
    const client = fakeClient();
    await render(<StockSection client={client} capabilities={manager} />);
    await type("n-code", "SUT-01");
    await type("n-name", "Süt");
    await type("n-type", "Portion");
    await type("n-unit", "lt");
    await submit("Yeni stok kalemi");
    expect(client.createItem).toHaveBeenCalledWith({ code: "SUT-01", name: "Süt", itemType: "Portion", trackingUnitCode: "lt", defaultLocationId: null, reorderPoint: null });
  });
  it("a view-only session never reads mapping targets or waste history", async () => {
    const client = fakeClient();
    await render(<StockSection client={client} capabilities={new Set(["reports.view"])} />);
    expect(client.listTargets).not.toHaveBeenCalled();
    expect(document.body.textContent).not.toContain("Stok eşlemeleri");
    expect(document.body.textContent).not.toContain("Fire geçmişi");
  });

  it("lists a product's stock mappings, adds one with the default multiplier and removes one", async () => {
    const client = fakeClient();
    await render(<StockSection client={client} capabilities={manager} />);
    await type("map-target", "p1");
    expect(client.listMappings).toHaveBeenCalledWith("product", "p1");
    expect(document.body.textContent).toContain("0,25");
    await type("map-item", "i1");
    await submit("Eşleme ekle");
    expect(client.assignMapping).toHaveBeenCalledWith("product", "p1", { stockItemId: "i1", quantityMultiplier: 1, notes: null });
    await press("Eşlemeyi kaldır");
    expect(client.removeMapping).toHaveBeenCalledWith("product", "p1", "i1");
  });

  it("rejects a zero or non-numeric multiplier without calling the server", async () => {
    const client = fakeClient();
    await render(<StockSection client={client} capabilities={manager} />);
    await type("map-target", "p1");
    await type("map-item", "i1");
    await type("map-multiplier", "0");
    await submit("Eşleme ekle");
    expect(document.querySelector('[role="alert"]')?.textContent).toBe("Geçerli bir sayı girin.");
    await type("map-multiplier", "abc");
    await submit("Eşleme ekle");
    expect(client.assignMapping).not.toHaveBeenCalled();
  });

  it("switches to modifiers and maps through the modifier route", async () => {
    const client = fakeClient();
    await render(<StockSection client={client} capabilities={manager} />);
    await type("map-kind", "modifier");
    expect(client.listTargets).toHaveBeenCalledWith("modifier");
    await type("map-target", "m1");
    await type("map-item", "i1");
    await type("map-multiplier", "0,5");
    await submit("Eşleme ekle");
    expect(client.assignMapping).toHaveBeenCalledWith("modifier", "m1", { stockItemId: "i1", quantityMultiplier: 0.5, notes: null });
  });

  it("shows waste history for a valid source reference with Turkish labels and refuses a malformed one", async () => {
    const client = fakeClient();
    await render(<StockSection client={client} capabilities={manager} />);
    await type("w-reference", "not-a-guid");
    await submit("Fire kayıtlarını göster");
    expect(document.querySelector('[role="alert"]')?.textContent).toBe("Geçerli bir kaynak numarası girin.");
    expect(client.listWaste).not.toHaveBeenCalled();
    const reference = "3f2b8c1e-4a5d-4e6f-8a9b-0c1d2e3f4a5b";
    await type("w-reference", reference);
    await submit("Fire kayıtlarını göster");
    expect(client.listWaste).toHaveBeenCalledWith("Production", reference);
    expect(document.body.textContent).toContain("Yandı");
    expect(document.body.textContent).not.toContain("Bilinmiyor");
  });
  it("the client maps mappings and waste history to the server's routes", async () => {
    const fetcher = vi.fn((url: string, _init?: RequestInit) => Promise.resolve(new Response(url.includes("/catalog/") ? JSON.stringify({ items: [], nextCursor: null }) : "[]", { status: 200 })));
    const api = createStockClient(fetcher as unknown as typeof fetch);
    const seen = async (work: () => Promise<unknown>) => {
      await work();
      const [url, init] = fetcher.mock.calls.at(-1)!;
      return `${init?.method ?? "GET"} ${url}${init?.body ? ` ${init.body}` : ""}`;
    };
    const base = "/api/v1/management";
    expect(await seen(() => api.setDefaultLocation("i1", "l2"))).toBe(`PUT ${base}/inventory/stock-items/i1/default-location {"defaultLocationId":"l2"}`);
    expect(await seen(() => api.setDefaultLocation("i1", null))).toBe(`PUT ${base}/inventory/stock-items/i1/default-location {"defaultLocationId":null}`);
    expect(await seen(() => api.listMappings("product", "p1"))).toBe(`GET ${base}/inventory/products/p1/stock-mappings`);
    expect(await seen(() => api.listMappings("modifier", "m1"))).toBe(`GET ${base}/inventory/modifiers/m1/stock-mappings`);
    expect(await seen(() => api.assignMapping("modifier", "m1", { stockItemId: "i1", quantityMultiplier: 2, notes: null })))
      .toBe(`POST ${base}/inventory/modifiers/m1/stock-mappings {"stockItemId":"i1","quantityMultiplier":2,"notes":null}`);
    expect(await seen(() => api.removeMapping("product", "p1", "i1"))).toBe(`DELETE ${base}/inventory/products/p1/stock-mappings/i1`);
    expect(await seen(() => api.listTargets("modifier"))).toBe(`GET ${base}/catalog/modifiers?limit=100`);
    expect(await seen(() => api.listWaste("Production", "r1"))).toBe(`GET ${base}/inventory/waste?wasteSource=Production&sourceReferenceId=r1`);
  });
});
