import { readFileSync } from "node:fs";
import { describe, expect, it } from "vitest";

const css = readFileSync(new URL("./kitchen-operations.css", import.meta.url), "utf8").replace(/\/\*[\s\S]*?\*\//g, "");
const bodyOf = (selector: string) => {
  const match = [...css.matchAll(/([^{}]+)\{([^{}]*)\}/g)].find((block) => block[1].replace(/\s+/g, " ").trim() === selector);
  expect(match, selector).toBeDefined();
  return match![2];
};

describe("kitchen board option line (docs/CASHIER_UI_RULES.md 2)", () => {
  it.each([".kitchen-item-row__detail", ".kitchen-allday-row__detail"])("reads %s at 16px, weight 600, in the main ink colour", (selector) => {
    const detail = bodyOf(selector);
    expect(detail).toMatch(/font-size:\s*1rem/);
    expect(detail).toMatch(/font-weight:\s*600/);
    expect(detail).toMatch(/color:\s*var\(--ds-color-ink\)/);
  });

  it.each([".kitchen-item-row__detail--note", ".kitchen-allday-row__detail--note"])("keeps the note line %s in the warning colour at weight 700", (selector) => {
    const note = bodyOf(selector);
    expect(note).toMatch(/color:\s*var\(--ds-color-warning\)/);
    expect(note).toMatch(/font-weight:\s*700/);
  });
});
