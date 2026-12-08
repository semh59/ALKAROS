import { describe, expect, it, vi } from "vitest";
import { createStockClient } from "./stockApi";

describe("stock client variance window", () => {
  it("sends the business-day window from 06:00 Istanbul on the first day to 06:00 Istanbul after the last day", async () => {
    const fetcher = vi.fn<typeof fetch>(async () => new Response(JSON.stringify({ items: [] }), {
      status: 200,
      headers: { "Content-Type": "application/json" },
    }));

    await createStockClient(fetcher).getVariance("2026-12-01", "2026-12-03");

    const url = new URL(String(fetcher.mock.calls[0][0]), "http://localhost");
    expect(url.searchParams.get("from")).toBe("2026-12-01T03:00:00.000Z");
    expect(url.searchParams.get("to")).toBe("2026-12-04T03:00:00.000Z");
  });

  it("rejects instead of throwing synchronously when a date is missing", async () => {
    const fetcher = vi.fn<typeof fetch>();

    await expect(createStockClient(fetcher).getVariance("", "2026-12-03")).rejects.toThrow(RangeError);
    expect(fetcher).not.toHaveBeenCalled();
  });

  it.each([["product", "products"], ["modifier", "modifiers"]] as const)("follows the catalog cursor for %s targets", async (kind, path) => {
    const first = Array.from({ length: 100 }, (_, index) => ({ id: `t${index}`, name: `Hedef ${index}` }));
    const fetcher = vi.fn<typeof fetch>(async (input) => new Response(JSON.stringify(String(input).includes("cursor=")
      ? { items: [{ id: "t100", name: "Hedef 100" }], nextCursor: null }
      : { items: first, nextCursor: "c2" }), { status: 200 }));

    const targets = await createStockClient(fetcher).listTargets(kind);

    expect(fetcher.mock.calls.map(([url]) => url)).toEqual([
      `/api/v1/management/catalog/${path}?limit=100`,
      `/api/v1/management/catalog/${path}?limit=100&cursor=c2`,
    ]);
    expect(targets).toHaveLength(101);
    expect(targets.at(-1)).toEqual({ id: "t100", name: "Hedef 100" });
  });
});
