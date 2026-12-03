export type CatalogWorkspaceState =
  | "loading"
  | "ready"
  | "empty"
  | "busy"
  | "error"
  | "offline"
  | "stale"
  | "unauthorized"
  | "conflict";

export type CatalogEntityKind = "categories" | "taxes" | "products" | "modifierGroups" | "modifiers" | "prices";

export interface CatalogCategory {
  id: string;
  code: string;
  name: string;
  parentId: string | null;
  sortOrder: number;
  active: boolean;
}

export interface CatalogTaxProfile {
  id: string;
  code: string;
  name: string;
  vatRate: number;
  active: boolean;
}

export interface CatalogProduct {
  id: string;
  sku: string;
  name: string;
  productType: string;
  stockMode: string;
  categoryId: string | null;
  taxProfileId: string | null;
  description: string | null;
  printerRoutePolicy: string | null;
  displayOrder: number;
  currentPrice: number | null;
  active: boolean;
  isAvailable: boolean;
  // V1-WTR-017: manager-entered estimated kitchen prep time in minutes
  // (1-180), null when never set. Lets the Garson client warn before
  // sending a round whose items' prep times are far apart.
  prepTimeMinutes: number | null;
  /** Whether the waiter app may offer half portions (0.5 steps) for this product. */
  allowsHalfPortion: boolean;
  /** Whether the product is 18+ only; the kitchen ticket shows a warning for it. */
  isAgeRestricted: boolean;
}

export interface CatalogModifierGroup {
  id: string;
  code: string;
  name: string;
  selectionType: string;
  minSelections: number;
  maxSelections: number;
  active: boolean;
}

export interface CatalogModifier {
  id: string;
  modifierGroupId: string;
  code: string;
  name: string;
  priceDelta: number;
  productId: string | null;
  active: boolean;
}

export interface CatalogPrice {
  id: string;
  productId: string;
  priceType: string;
  price: number;
  currencyCode: string;
  effectiveFrom: string;
  effectiveTo: string | null;
}

export interface CatalogData {
  categories: readonly CatalogCategory[];
  taxes: readonly CatalogTaxProfile[];
  products: readonly CatalogProduct[];
  modifierGroups: readonly CatalogModifierGroup[];
  modifiers: readonly CatalogModifier[];
  prices: readonly CatalogPrice[];
  assignments: readonly CatalogAssignment[];
}

export const isCatalogEmpty = (data: CatalogData) => Object.values(data).every((items) => items.length === 0);

export interface CatalogAssignment {
  id: string;
  productId: string;
  modifierGroupId: string;
}

export type CatalogCreateInput =
  | { kind: "categories"; value: Omit<CatalogCategory, "active" | "parentId"> & { parentId?: string | null; active?: boolean } }
  | { kind: "taxes"; value: Omit<CatalogTaxProfile, "active"> & { active?: boolean } }
  | { kind: "products"; value: Omit<CatalogProduct, "active" | "isAvailable" | "prepTimeMinutes" | "allowsHalfPortion" | "isAgeRestricted"> & { active?: boolean; isAvailable?: boolean; prepTimeMinutes?: number | null; allowsHalfPortion?: boolean } }
  | { kind: "modifierGroups"; value: Omit<CatalogModifierGroup, "active"> & { active?: boolean } }
  | { kind: "modifiers"; value: Omit<CatalogModifier, "active"> & { active?: boolean } }
  | { kind: "assignments"; value: CatalogAssignment }
  | { kind: "prices"; value: Omit<CatalogPrice, "effectiveTo"> & { effectiveTo?: string | null } };

export interface CatalogProductDetailsInput {
  sku: string;
  name: string;
  categoryId: string | null;
  taxProfileId: string | null;
  description: string | null;
  displayOrder: number;
  allowsHalfPortion?: boolean;
  isAgeRestricted?: boolean;
}

export interface CatalogWorkspaceProps {
  state: CatalogWorkspaceState;
  data: CatalogData;
  canManage: boolean;
  onRefresh: () => void | Promise<void>;
  onCreate?: (input: CatalogCreateInput) => void | Promise<void>;
  onUpdateProduct?: (productId: string, details: CatalogProductDetailsInput) => void | Promise<void>;
  onSetAvailability?: (productId: string, isAvailable: boolean) => void | Promise<void>;
  onSetPrepTime?: (productId: string, prepTimeMinutes: number | null) => void | Promise<void>;
  errorMessage?: string;
  lastUpdated?: string;
}

// Enum label maps live in the central catalog (finding F-7).
export { catalogAddLabels, catalogEntityLabels, priceTypeLabels, productTypeLabels, selectableStockModes, selectionTypeLabels, stockModeHint, stockModeLabels } from "../../strings";
