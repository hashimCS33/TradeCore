/** Only the most recently started request may apply its result. */
export function createLatestGuard() {
  let current = 0;
  return {
    /** Call when a request starts; the returned check is false once a newer one starts or the guard is invalidated. */
    next(): () => boolean {
      const ticket = ++current;
      return () => ticket === current;
    },
    invalidate(): void {
      current += 1;
    },
  };
}
