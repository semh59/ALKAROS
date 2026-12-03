// @vitest-environment jsdom

import { act, type ReactElement } from "react";
import { createRoot, type Root } from "react-dom/client";
import { afterEach, describe, expect, it, vi } from "vitest";
import { CatalogWorkspace, type CatalogData } from "./index";

(globalThis as typeof globalThis & { IS_REACT_ACT_ENVIRONMENT: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const product = (isAgeRestricted: boolean) => ({
  id: "product-1", sku: "RAK-01", name: "Rakı", productType: "MenuItem", stockMode: "Untracked", categoryId: "cat-1", taxProfileId: "tax-1",
  description: null, printerRoutePolicy: null, displayOrder: 1, currentPrice: 300, active: true, isAvailable: true, prepTimeMinutes: null,
  allowsHalfPortion: false, isAgeRestricted,
});
const data = (isAgeRestricted: boolean): CatalogData => ({
  categories: [{ id: "cat-1", code: "ALK", name: "Alkollü içecek", parentId: null, sortOrder: 1, active: true }],
  taxes: [{ id: "tax-1", code: "VAT10", name: "KDV %10", vatRate: 10, active: true }],
  modifierGroups: [], modifiers: [], prices: [], assignments: [], products: [product(isAgeRestricted)],
});

describe("18 yaş sınırlı checkbox of the product form", () => {
  let root: Root | null = null;
  async function render(element: ReactElement) {
    document.documentElement.lang = "tr";
    document.body.innerHTML = '<div id="root"></div>';
    root = createRoot(document.getElementById("root")!);
    await act(async () => root!.render(element));
  }
  const click = async (element: Element) => act(async () => (element as HTMLElement).click());
  const button = (scope: ParentNode, label: string) => [...scope.querySelectorAll("button")].find((b) => b.textContent?.includes(label))!;
  afterEach(async () => { if (root) await act(async () => root!.unmount()); root = null; });

  it("is not offered when creating a product, because the create path does not carry the flag", async () => {
    await render(<CatalogWorkspace state="ready" data={{ ...data(false), products: [] }} canManage onRefresh={vi.fn()} onCreate={vi.fn()} />);
    await click(button(document, "Ürün ekle"));
    const dialog = document.querySelector('[role="dialog"]')!;

    expect(dialog.textContent).not.toContain("18 yaş sınırlı");
  });

  it.each([
    { stored: true, toggled: false },
    { stored: false, toggled: true },
  ])("shows the stored flag ($stored) on edit and sends it toggled ($toggled) with the details", async ({ stored, toggled }) => {
    const onUpdateProduct = vi.fn().mockResolvedValue(undefined);
    await render(<CatalogWorkspace state="ready" data={data(stored)} canManage onRefresh={vi.fn()} onUpdateProduct={onUpdateProduct} />);
    await click(button(document.querySelector(".catalog-details")!, "Ürünü düzenle"));
    const dialog = document.querySelector('[role="dialog"]')!;
    const box = dialog.querySelector<HTMLInputElement>("#catalog-age-restricted")!;
    expect(box.checked).toBe(stored);
    expect(dialog.textContent).toContain("18 yaş sınırlı");
    await click(box);
    await click(button(dialog, "Kaydet"));

    expect(onUpdateProduct).toHaveBeenCalledWith("product-1", expect.objectContaining({ isAgeRestricted: toggled }));
  });
});
