import { describe, expect, it } from 'vitest';
import { createSingleFlight } from '@/lib/singleFlight';

describe('createSingleFlight', () => {
  it('ignores calls made while one is running, then allows the next', async () => {
    const flight = createSingleFlight();
    let runs = 0;
    let release = () => {};
    const task = () => {
      runs += 1;
      return new Promise<void>((resolve) => (release = resolve));
    };
    const first = flight(task);
    await flight(task);
    expect(runs).toBe(1);
    release();
    await first;
    void flight(task);
    expect(runs).toBe(2);
  });

  it('unlocks after a failure', async () => {
    const flight = createSingleFlight();
    await expect(flight(() => Promise.reject(new Error('x')))).rejects.toThrow('x');
    let ran = false;
    await flight(async () => void (ran = true));
    expect(ran).toBe(true);
  });
});
