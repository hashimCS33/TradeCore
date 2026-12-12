import * as React from 'react';
import { apiClient } from '@/lib/apiClient';

/**
 * Stable per-attempt idempotency key store (NFR-IDEM-01).
 * - Retrying the same payload fingerprint reuses the exact same Idempotency-Key.
 * - Changing the payload fingerprint rotates to a fresh key.
 * - Calling reset() clears the key ONLY after a confirmed 2xx success or form close/reset.
 */
export class StableIdempotencyKeyStore {
  private fingerprint: string | null = null;
  private key: string | null = null;
  private readonly generator: () => string;

  constructor(generator: () => string = () => apiClient.generateIdempotencyKey()) {
    this.generator = generator;
  }

  public getKey(fingerprint: string): string {
    if (this.key !== null && this.fingerprint === fingerprint) {
      return this.key;
    }
    this.fingerprint = fingerprint;
    this.key = this.generator();
    return this.key;
  }

  public reset(): void {
    this.fingerprint = null;
    this.key = null;
  }
}

export function useStableIdempotencyKey(fingerprint: string): {
  getKey: () => string;
  reset: () => void;
} {
  const storeRef = React.useRef<StableIdempotencyKeyStore | null>(null);
  if (!storeRef.current) {
    storeRef.current = new StableIdempotencyKeyStore();
  }

  const getKey = React.useCallback(
    () => storeRef.current!.getKey(fingerprint),
    [fingerprint],
  );

  const reset = React.useCallback(() => {
    storeRef.current!.reset();
  }, []);

  return { getKey, reset };
}
