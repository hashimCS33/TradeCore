import * as React from 'react';
import { Button } from '@/components/ui/button';
import { AppDialog } from '@/components/ui/dialog';
import { Input } from '@/components/ui/input';
import { formatMoney } from '@/lib/format';
import { useStableIdempotencyKey } from '@/lib/idempotency';
import { validateReceiptAmount } from '@/lib/validation';
import type { Currency, Customer } from '@/types/trade';

export interface QuickReceiptModalProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  triggerRef?: React.RefObject<HTMLElement | null>;
  customers: ReadonlyArray<Customer>;
  onSubmitReceipt: (params: {
    customerId: string;
    currency: Currency;
    amountRaw: string;
    idempotencyKey: string;
  }) => Promise<boolean> | boolean;
}

export function QuickReceiptModal({
  open,
  onOpenChange,
  triggerRef,
  customers,
  onSubmitReceipt,
}: QuickReceiptModalProps) {
  const [customerId, setCustomerId] = React.useState<string>(customers[0]?.id ?? '');
  const [currency, setCurrency] = React.useState<Currency>('IQD');
  const [amountRaw, setAmountRaw] = React.useState<string>('100000');
  const [submitAttempted, setSubmitAttempted] = React.useState<boolean>(false);
  const [submitting, setSubmitting] = React.useState<boolean>(false);
  const inFlightRef = React.useRef<boolean>(false);

  React.useEffect(() => {
    const first = customers[0];
    if (first && !customers.some((c) => c.id === customerId)) {
      setCustomerId(first.id);
    }
  }, [customers, customerId]);

  const error = validateReceiptAmount(amountRaw, currency);
  const showError = Boolean(error && (submitAttempted || amountRaw !== '100000'));

  const payloadFingerprint = React.useMemo(
    () => JSON.stringify({ customerId, currency, amountRaw }),
    [customerId, currency, amountRaw],
  );
  const { getKey: getReceiptIdempotencyKey, reset: resetReceiptIdempotencyKey } =
    useStableIdempotencyKey(payloadFingerprint);

  React.useEffect(() => {
    if (!open) {
      resetReceiptIdempotencyKey();
    }
  }, [open, resetReceiptIdempotencyKey]);

  const handleSubmit = async () => {
    setSubmitAttempted(true);
    if (error || submitting || inFlightRef.current) return;

    inFlightRef.current = true;
    const idempotencyKey = getReceiptIdempotencyKey();
    setSubmitting(true);
    try {
      const ok = await onSubmitReceipt({ customerId, currency, amountRaw, idempotencyKey });
      if (ok) {
        resetReceiptIdempotencyKey();
        setSubmitAttempted(false);
        onOpenChange(false);
      }
    } finally {
      inFlightRef.current = false;
      setSubmitting(false);
    }
  };

  return (
    <AppDialog
      open={open}
      onOpenChange={onOpenChange}
      title="تسجيل سند قبض من عميل"
      mode="modal"
      triggerRef={triggerRef}
      contentId="paymentModal"
      footer={
        <>
          <span className="text-[11.5px] text-muted">حماية تلقائية من تكرار السند</span>
          <div className="flex gap-2">
            <Button onClick={() => onOpenChange(false)}>إلغاء</Button>
            <Button variant="primary" disabled={submitting} onClick={handleSubmit}>
              {submitting ? 'جارٍ الحفظ...' : 'حفظ السند'}
            </Button>
          </div>
        </>
      }
    >
      <div className="flex flex-col gap-1">
        <label htmlFor="payCust" className="text-[12.5px] font-semibold text-ink-2">
          العميل
        </label>
        <select
          id="payCust"
          value={customerId}
          onChange={(e) => setCustomerId(e.target.value)}
          className="w-full rounded-[var(--radius-control)] border border-border-strong bg-surface px-2.5 py-2 text-[13px] text-ink"
        >
          {customers.map((c) => (
            <option key={c.id} value={c.id}>
              {c.name} ({formatMoney(c.iqdBal, 'IQD')} · {formatMoney(c.usdBal, 'USD')})
            </option>
          ))}
        </select>
      </div>

      <div className="grid grid-cols-1 gap-2.5 sm:grid-cols-2">
        <div className="flex flex-col gap-1">
          <label htmlFor="payCurr" className="text-[12.5px] font-semibold text-ink-2">
            عملة السند
          </label>
          <select
            id="payCurr"
            value={currency}
            onChange={(e) => setCurrency(e.target.value as Currency)}
            className="w-full rounded-[var(--radius-control)] border border-border-strong bg-surface px-2.5 py-2 text-[13px] text-ink"
          >
            <option value="IQD">دينار عراقي (د.ع)</option>
            <option value="USD">دولار أمريكي ($)</option>
          </select>
        </div>
        <div className="flex flex-col gap-1">
          <label htmlFor="payAmt" className="text-[12.5px] font-semibold text-ink-2">
            المبلغ المستلم ({currency === 'USD' ? '$' : 'د.ع'})
          </label>
          <Input
            id="payAmt"
            dir="ltr"
            type="text"
            inputMode={currency === 'USD' ? 'decimal' : 'numeric'}
            value={amountRaw}
            onChange={(e) => setAmountRaw(e.target.value)}
            aria-invalid={showError}
            aria-describedby={showError ? 'payAmtErr' : undefined}
          />
          {showError && (
            <span id="payAmtErr" role="alert" className="text-[12px] font-semibold text-danger">
              {error}
            </span>
          )}
        </div>
      </div>
    </AppDialog>
  );
}
