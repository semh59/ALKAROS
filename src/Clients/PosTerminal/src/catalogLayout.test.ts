import { readFileSync } from "node:fs";
import { describe, expect, it } from "vitest";

const css = readFileSync(new URL("./styles.css", import.meta.url), "utf8").replace(/\/\*[\s\S]*?\*\//g, "");
const bodyOf = (selector: string) => {
  const match = [...css.matchAll(/([^{}]+)\{([^{}]*)\}/g)].find((block) => block[1].replace(/\s+/g, " ").trim() === selector);
  expect(match, selector).toBeDefined();
  return match![2];
};

describe("catalog workspace layout (Not ekle field)", () => {
  it("stacks the toolbar, the note field and the grid by their own height instead of a fixed two-row grid", () => {
    const workspace = bodyOf(".pos-workspace .catalog-workspace");
    expect(workspace).toMatch(/display:\s*flex/);
    expect(workspace).toMatch(/flex-direction:\s*column/);
    expect(workspace).not.toMatch(/grid-template-rows/);
    expect(bodyOf(".pos-workspace .catalog-workspace > *")).toMatch(/flex:\s*none/);
  });

  it("gives the product grid the rest of the height and keeps it scrolling inside", () => {
    const grid = bodyOf(".pos-workspace .catalog-workspace > .product-grid");
    expect(grid).toMatch(/flex:\s*1 1 0/);
    expect(grid).toMatch(/min-height:\s*0/);
    expect(bodyOf(".product-grid")).toMatch(/overflow-y:\s*auto/);
  });
});

describe("catalog workspace layout on a phone", () => {
  it("lets the grid take its content height again, since the page scrolls there instead of the grid", () => {
    const rules = [...css.matchAll(/([^{}]+)\{([^{}]*)\}/g)].filter((block) => block[1].replace(/\s+/g, " ").trim() === ".pos-workspace .catalog-workspace > .product-grid");
    expect(rules).toHaveLength(2);
    expect(rules[1][2]).toMatch(/flex:\s*1 0 auto/);
    expect(css.indexOf(rules[1][0])).toBeGreaterThan(css.indexOf("@media (max-width: 900px)"));
  });
});
