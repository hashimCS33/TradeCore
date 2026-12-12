import { describe, expect, it } from 'vitest';
import { createLatestGuard } from '@/lib/latestOnly';
import { findStaleCounts, rebaseStocktakeDraft } from '@/lib/stocktakeDraft';
import type { Product } from '@/types/trade';

const product = (id: string, qty: number, version: string) =>
  ({ id, stockByWarehouse: { w1: qty }, stockVersionsByWarehouse: { w1: version } }) as unknown as Product;

describe('createLatestGuard', () => {
  it('rejects an older request and anything started before invalidation', () => {
    const guard = createLatestGuard();
    const first = guard.next();
    const second = guard.next();
    expect([first(), second()]).toEqual([false, true]);
    guard.invalidate();
    expect(second()).toBe(false);
  });
});

describe('rebaseStocktakeDraft', () => {
  const initial = rebaseStocktakeDraft(undefined, [product('a', 100, 'v1'), product('b', 50, 'v1')], 'w1');
  const typed = { ...initial, counts: { ...initial.counts, a: '97' }, edited: { a: true as const } };
  const fresh = [product('a', 90, 'v2'), product('b', 45, 'v2')];
  const rebased = rebaseStocktakeDraft(typed, fresh, 'w1');

  it('keeps a typed count with the version it was counted against', () => {
    expect(rebased.counts.a).toBe('97');
    expect(rebased.bookVersions?.a).toBe('v1');
    expect(findStaleCounts(rebased, fresh, 'w1').map((p) => p.id)).toEqual(['a']);
  });

  it('moves untouched products to the new stock and version', () => {
    expect(rebased.counts.b).toBe('45');
    expect(rebased.bookVersions?.b).toBe('v2');
  });

  it('drops a typed count when its product disappears', () => {
    expect(rebaseStocktakeDraft(typed, [fresh[1]!], 'w1').edited).toEqual({});
  });
});
