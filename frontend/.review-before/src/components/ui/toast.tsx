export interface ToastProps {
  message: string | null;
}

export function Toast({ message }: ToastProps) {
  if (!message) return null;
  return (
    <div
      id="toastNotice"
      role="status"
      aria-live="polite"
      className="app-toast pointer-events-none fixed top-16 left-5 z-40 inline-flex max-w-[360px] items-center gap-2 rounded-[var(--radius-control)] border border-border-strong bg-toast-bg px-3.5 py-2.5 text-[12.5px] font-semibold text-toast-ink shadow-[var(--shadow-elevated)]"
    >
      {message}
    </div>
  );
}
