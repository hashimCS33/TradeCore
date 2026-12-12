import type { Product, WarehouseId } from '@/types/trade';

export interface StocktakeDraft {
  counts: Record<string, string>;
  bookVersions?: Record<string, string>;
  /** Products whose count the user typed and has not yet posted. */
  edited: Record<string, true>;
}

/** Unsaved drafts per warehouse. Owned by the signed-in session; discard on sign-out. */
export type StocktakeDrafts = Partial<Record<WarehouseId, StocktakeDraft>>;

/**
 * Apply fresh stock to a draft. A typed count keeps the book version it was counted
 * against, so the server's concurrency check still rejects it if stock has moved.
 */
export function rebaseStocktakeDraft(
  draft: StocktakeDraft | undefined,
  products: ReadonlyArray<Product>,
  warehouseId: WarehouseId,
): StocktakeDraft {
  const counts: Record<string, string> = {};
  const versions: Record<string, string> = {};
  const edited: Record<string, true> = {};
  for (const product of products) {
    const keep = draft?.edited[product.id] === true;
    if (keep) edited[product.id] = true;
    counts[product.id] = keep
      ? (draft.counts[product.id] ?? '')
      : String(product.stockByWarehouse[warehouseId] ?? 0);
    versions[product.id] = keep
      ? (draft.bookVersions?.[product.id] ?? '')
      : (product.stockVersionsByWarehouse?.[warehouseId] ?? '');
  }
  const complete = products.every((p) => p.stockVersionsByWarehouse !== undefined);
  return { counts, bookVersions: complete ? versions : undefined, edited };
}

/** Typed counts whose stock changed after they were counted. */
export function findStaleCounts(
  draft: StocktakeDraft | undefined,
  products: ReadonlyArray<Product>,
  warehouseId: WarehouseId,
): Product[] {
  if (!draft?.bookVersions) return [];
  return products.filter(
    (p) =>
      draft.edited[p.id] === true &&
      draft.bookVersions?.[p.id] !== (p.stockVersionsByWarehouse?.[warehouseId] ?? ''),
  );
}
