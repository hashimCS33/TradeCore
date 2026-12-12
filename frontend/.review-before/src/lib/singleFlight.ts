import * as React from 'react';

/**
 * Runs one task at a time; calls made meanwhile are ignored. The lock is taken synchronously,
 * so it holds even before a disabled button has re-rendered.
 */
export function createSingleFlight(onBusyChange: (busy: boolean) => void = () => {}) {
  let running = false;
  return async function run(task: () => Promise<void>): Promise<void> {
    if (running) return;
    running = true;
    onBusyChange(true);
    try {
      await task();
    } finally {
      running = false;
      onBusyChange(false);
    }
  };
}

export function useSingleFlight() {
  const [busy, setBusy] = React.useState(false);
  const [run] = React.useState(() => createSingleFlight(setBusy));
  return { busy, run };
}
