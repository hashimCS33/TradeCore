import * as React from 'react';
import { X } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { AppDialog } from '@/components/ui/dialog';
import { Input } from '@/components/ui/input';
import { formatMoney } from '@/lib/format';
import { useStableIdempotencyKey } from '@/lib/idempotency';
import { canApproveCreditOverride } from '@/lib/rbac';
import { evaluateSalesInvoice, lookupBarcode, validateExchangeRate } from '@/lib/validation';
import type {
  Currency,
  Customer,
  Product,
  SalesInvoiceLineInput,
  Warehouse,
  WarehouseId,
} from '@/types/trade';

function getProductStock(product: Product, warehouseId: WarehouseId): number {
  return product.stockByWarehouse[warehouseId] ?? 0;
}

export interface QuickSalesDrawerProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  triggerRef?: React.RefObject<HTMLElement | null>;
  catalog: ReadonlyArray<Product>;
  customers: ReadonlyArray<Customer>;
  warehouses: ReadonlyArray<Warehouse>;
  userRole?: string;
  onSubmitSale: (params: {
    customerId: string;
    warehouseId: WarehouseId;
    currency: Currency;
    lines: ReadonlyArray<SalesInvoiceLineInput>;
    paidRaw: string;
    overrideApproved: boolean;
    invoiceExchangeRate: number;
    idempotencyKey: string;
  }) => Promise<boolean> | boolean;
}

export function QuickSalesDrawer({
  open,
  onOpenChange,
  triggerRef,
  catalog,
  customers,
  warehouses,
  userRole = 'Owner',
  onSubmitSale,
}: QuickSalesDrawerProps) {
  const [customerId, setCustomerId] = React.useState<string>(customers[0]?.id ?? '');
  const [warehouseId, setWarehouseId] = React.useState<WarehouseId>(warehouses[0]?.id ?? '');
  const [currency, setCurrency] = React.useState<Currency>('IQD');
  const [lines, setLines] = React.useState<SalesInvoiceLineInput[]>([
    { productId: catalog[0]?.id ?? '', qty: 2 },
  ]);
  const [paidRaw, setPaidRaw] = React.useState<string>('0');
  const [exchangeRateRaw, setExchangeRateRaw] = React.useState<string>('');
  const [overrideApproved, setOverrideApproved] = React.useState<boolean>(false);
  const [submitAttempted, setSubmitAttempted] = React.useState<boolean>(false);
  const [submitting, setSubmitting] = React.useState<boolean>(false);
  const [barcodeInput, setBarcodeInput] = React.useState<string>('');
  const [barcodeError, setBarcodeError] = React.useState<string>('');

  React.useEffect(() => {
    const first = customers[0];
    if (first && !customers.some((c) => c.id === customerId)) {
      setCustomerId(first.id);
    }
  }, [customers, customerId]);

  React.useEffect(() => {
    const first = warehouses[0];
    if (first && !warehouses.some((w) => w.id === warehouseId)) {
      setWarehouseId(first.id);
    }
  }, [warehouses, warehouseId]);

  React.useEffect(() => {
    const firstProd = catalog[0];
    const firstLine = lines[0];
    if (firstProd && firstLine && !catalog.some((p) => p.id === firstLine.productId)) {
      setLines([{ productId: firstProd.id, qty: 2 }]);
    }
  }, [catalog, lines]);

  const customer = customers.find((c) => c.id === customerId);
  const evaluation = evaluateSalesInvoice({
    lines,
    catalog,
    customer,
    warehouseId,
    currency,
    paidRaw,
    overrideApproved,
    validWarehouseIds: new Set(warehouses.map((w) => w.id)),
  });

  const needsExchangeRate = React.useMemo(
    () =>
      lines.some((l) => {
        const prod = catalog.find((p) => p.id === l.productId);
        return Boolean(prod?.costCurrencyCode && prod.costCurrencyCode !== currency);
      }),
    [lines, catalog, currency],
  );

  const exchangeRateError = validateExchangeRate(exchangeRateRaw, needsExchangeRate);
  const showExchangeRateErr = Boolean(exchangeRateError && (submitAttempted || exchangeRateRaw !== ''));

  const payloadFingerprint = React.useMemo(
    () =>
      JSON.stringify({
        customerId,
        warehouseId,
        currency,
        lines,
        paidRaw,
        overrideApproved,
        exchangeRateRaw: needsExchangeRate ? exchangeRateRaw : '1',
      }),
    [customerId, warehouseId, currency, lines, paidRaw, overrideApproved, needsExchangeRate, exchangeRateRaw],
  );
  const { getKey: getSaleIdempotencyKey, reset: resetSaleIdempotencyKey } =
    useStableIdempotencyKey(payloadFingerprint);

  React.useEffect(() => {
    if (!open) {
      resetSaleIdempotencyKey();
    }
  }, [open, resetSaleIdempotencyKey]);

  const resetOverride = () => {
    setOverrideApproved(false);
    setSubmitAttempted(false);
  };

  const handleBarcodeScan = () => {
    const prod = lookupBarcode(catalog, barcodeInput);
    if (!prod) {
      setBarcodeError(`الباركود (${barcodeInput.trim() || 'فارغ'}) غير مسجل في دليل أصناف الشركة.`);
      return;
    }
    setBarcodeError('');
    setLines((prev) => {
      const idx = prev.findIndex((l) => l.productId === prod.id);
      if (idx >= 0) {
        return prev.map((item, i) =>
          i === idx ? { ...item, qty: Number(item.qty || 0) + 1 } : item,
        );
      }
      return [...prev, { productId: prod.id, qty: 1 }];
    });
    setBarcodeInput('');
  };

  const handleSubmit = async () => {
    setSubmitAttempted(true);
    if (!evaluation.canSubmit || Boolean(exchangeRateError) || submitting) return;

    const invoiceExchangeRate = needsExchangeRate ? Number(exchangeRateRaw) : 1;
    const idempotencyKey = getSaleIdempotencyKey();

    setSubmitting(true);
    try {
      const ok = await onSubmitSale({
        customerId,
        warehouseId,
        currency,
        lines,
        paidRaw,
        overrideApproved,
        invoiceExchangeRate,
        idempotencyKey,
      });
      if (ok) {
        resetSaleIdempotencyKey();
        resetOverride();
        onOpenChange(false);
      }
    } finally {
      setSubmitting(false);
    }
  };

  const showCreditErr = Boolean(evaluation.creditError && submitAttempted);

  return (
    <AppDialog
      open={open}
      onOpenChange={onOpenChange}
      title="إنشاء فاتورة بيع بالجملة"
      mode="sheet"
      triggerRef={triggerRef}
      contentId="salesDrawer"
      footer={
        <>
          <span className="text-[11.5px] text-muted">حماية تلقائية من تكرار العملية</span>
          <div className="flex gap-2">
            <Button onClick={() => onOpenChange(false)}>إلغاء</Button>
            <Button variant="primary" onClick={handleSubmit}>
              ترحيل الفاتورة
            </Button>
          </div>
        </>
      }
    >
      <div className="flex flex-col gap-1">
        <label htmlFor="invCustomer" className="text-[12.5px] font-semibold text-ink-2">
          العميل
        </label>
        <select
          id="invCustomer"
          value={customerId}
          onChange={(e) => {
            setCustomerId(e.target.value);
            resetOverride();
          }}
          className="w-full rounded-[var(--radius-control)] border border-border-strong bg-surface px-2.5 py-2 text-[13px] text-ink"
        >
          {customers.map((c) => (
            <option key={c.id} value={c.id}>
              {c.name}
            </option>
          ))}
        </select>
      </div>

      <div className="grid grid-cols-1 gap-2.5 sm:grid-cols-2">
        <div className="flex flex-col gap-1">
          <label htmlFor="invWh" className="text-[12.5px] font-semibold text-ink-2">
            المخزن
          </label>
          <select
            id="invWh"
            value={warehouseId}
            onChange={(e) => setWarehouseId(e.target.value as WarehouseId)}
            className="w-full rounded-[var(--radius-control)] border border-border-strong bg-surface px-2.5 py-2 text-[13px] text-ink"
          >
            {warehouses.map((w) => (
              <option key={w.id} value={w.id}>
                {w.name}
              </option>
            ))}
          </select>
        </div>
        <div className="flex flex-col gap-1">
          <label htmlFor="invCurr" className="text-[12.5px] font-semibold text-ink-2">
            عملة الفاتورة
          </label>
          <select
            id="invCurr"
            value={currency}
            onChange={(e) => {
              setCurrency(e.target.value as Currency);
              resetOverride();
            }}
            className="w-full rounded-[var(--radius-control)] border border-border-strong bg-surface px-2.5 py-2 text-[13px] text-ink"
          >
            <option value="IQD">دينار عراقي (د.ع)</option>
            <option value="USD">دولار أمريكي ($)</option>
          </select>
        </div>
      </div>

      {needsExchangeRate && (
        <div className="flex flex-col gap-1">
          <label htmlFor="invExchangeRate" className="text-[12.5px] font-semibold text-ink-2">
            سعر الصرف للفاتورة (د.ع مقابل 1 دولار — حتى 4 منازل عشرية)
          </label>
          <Input
            id="invExchangeRate"
            dir="ltr"
            type="number"
            min={0.0001}
            step="0.0001"
            placeholder="أدخل سعر الصرف الفعلي (مثال: 1480)"
            value={exchangeRateRaw}
            onChange={(e) => setExchangeRateRaw(e.target.value)}
            aria-invalid={showExchangeRateErr}
            aria-describedby={showExchangeRateErr ? 'invExchangeRateErr' : undefined}
          />
          {showExchangeRateErr && (
            <span id="invExchangeRateErr" role="alert" className="text-[12px] font-semibold text-danger">
              {exchangeRateError}
            </span>
          )}
        </div>
      )}

      <div className="flex flex-col gap-1">
        <label htmlFor="invBarcodeInput" className="text-[12.5px] font-semibold text-ink-2">
          مسح الباركود السريع (قارئ باركود USB / Enter)
        </label>
        <Input
          id="invBarcodeInput"
          type="text"
          value={barcodeInput}
          onChange={(e) => setBarcodeInput(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === 'Enter') {
              e.preventDefault();
              handleBarcodeScan();
            }
          }}
          placeholder="امسح الباركود مثل 6281003000127 ثم اضغط Enter"
          aria-invalid={Boolean(barcodeError)}
          aria-describedby={barcodeError ? 'invBarcodeErr' : undefined}
        />
        {barcodeError && (
          <span id="invBarcodeErr" role="alert" className="text-[12px] font-semibold text-danger">
            {barcodeError}
          </span>
        )}
      </div>

      <div className="flex items-center justify-between">
        <span className="text-[12.5px] font-bold text-ink-2">أصناف الفاتورة</span>
        <Button
          id="addLineBtn"
          size="sm"
          onClick={() => setLines((prev) => [...prev, { productId: catalog[0]?.id ?? '', qty: 2 }])}
        >
          + إضافة صنف
        </Button>
      </div>

      <div id="invLinesContainer" className="flex flex-col gap-2">
        {lines.map((line, idx) => (
          <div
            key={`${idx}-${line.productId}`}
            className="line-row grid grid-cols-[1fr_76px_auto] items-center gap-1.5 rounded-[var(--radius-control)] border border-border p-1.5"
          >
            <select
              aria-label={`اختيار الصنف ${idx + 1}`}
              value={line.productId}
              onChange={(e) =>
                setLines((prev) =>
                  prev.map((item, i) => (i === idx ? { ...item, productId: e.target.value } : item)),
                )
              }
              className="w-full min-w-0 rounded-[var(--radius-control)] border border-border-strong bg-surface px-2 py-1.5 text-[12.5px] text-ink"
            >
              {catalog.map((p) => (
                <option key={p.id} value={p.id}>
                  {p.name} (متوفر: {getProductStock(p, warehouseId)})
                </option>
              ))}
            </select>
            <Input
              dir="ltr"
              className="line-qty py-1.5 text-center"
              type="number"
              min={1}
              step={1}
              value={line.qty}
              aria-label={`كمية الصنف ${idx + 1}`}
              onChange={(e) => {
                const raw = e.target.value;
                setLines((prev) =>
                  prev.map((item, i) =>
                    i === idx ? { ...item, qty: raw === '' ? '' : Number(raw) } : item,
                  ),
                );
              }}
            />
            <div className="flex items-center gap-1.5">
              <span id={`lineSub-${idx}`} className="num text-[12px] font-bold text-ink">
                {formatMoney(evaluation.lineSubtotals[idx] ?? 0, currency)}
              </span>
              {lines.length > 1 && (
                <Button
                  size="sm"
                  aria-label={`حذف الصنف ${idx + 1}`}
                  onClick={() => setLines((prev) => prev.filter((_, i) => i !== idx))}
                >
                  <X className="h-3 w-3" aria-hidden="true" />
                </Button>
              )}
            </div>
          </div>
        ))}
      </div>

      {evaluation.linesError && (
        <span id="invLinesErr" role="alert" className="text-[12px] font-semibold text-danger">
          {evaluation.linesError}
        </span>
      )}

      <div className="flex flex-col gap-1">
        <label htmlFor="invPaid" id="invPaidLabel" className="text-[12.5px] font-semibold text-ink-2">
          {currency === 'USD' ? 'المدفوع نقداً الآن ($)' : 'المدفوع نقداً الآن (د.ع)'}
        </label>
        <Input
          id="invPaid"
          dir="ltr"
          type="number"
          min={0}
          step={currency === 'USD' ? '0.01' : '1'}
          value={paidRaw}
          onChange={(e) => setPaidRaw(e.target.value)}
          aria-invalid={Boolean(evaluation.paidError)}
          aria-describedby={evaluation.paidError ? 'invPaidErr' : undefined}
        />
        {evaluation.paidError && (
          <span id="invPaidErr" role="alert" className="text-[12px] font-semibold text-danger">
            {evaluation.paidError}
          </span>
        )}
      </div>

      {evaluation.overLimit && (
        <div
          id="invCreditAlert"
          role="alert"
          className="flex flex-col items-start gap-2 rounded-[var(--radius-panel)] border border-danger bg-danger-soft px-3.5 py-3 text-[13px] font-semibold text-danger"
        >
          <span id="invCreditAlertText">
            تنبيه: هذه الفاتورة الآجلة ترفع ذمة العميل إلى{' '}
            {formatMoney(evaluation.projectedBalance, currency)} وتتجاوز سقف الائتمان (
            {formatMoney(evaluation.creditLimit, currency)}). يتطلب اعتماد المالك للمتابعة.
          </span>
          {canApproveCreditOverride(userRole) ? (
            <label
              htmlFor="invCreditOverride"
              className="flex cursor-pointer items-center gap-2 text-[12.5px] font-bold text-ink"
            >
              <input
                id="invCreditOverride"
                type="checkbox"
                checked={overrideApproved}
                onChange={(e) => setOverrideApproved(e.target.checked)}
                aria-invalid={showCreditErr}
                aria-describedby={showCreditErr ? 'invCreditErr' : undefined}
              />
              <span>اعتماد المالك لتجاوز سقف الائتمان (يُسجّل في سجل التدقيق)</span>
            </label>
          ) : (
            <span className="text-[12px] font-bold text-danger">
              ليس لديك صلاحية اعتماد تجاوز سقف الائتمان (محصور بصلاحية المالك فقط).
            </span>
          )}
          {showCreditErr && (
            <span id="invCreditErr" role="alert" className="text-[12px] font-semibold text-danger">
              {evaluation.creditError}
            </span>
          )}
        </div>
      )}

      <div className="flex flex-col gap-1.5 rounded-[var(--radius-control)] border border-border bg-surface-sub px-3 py-2.5 text-[12.5px]">
        <div className="flex justify-between">
          <span>الإجمالي:</span>
          <strong id="invTotalDisplay" className="num">
            {formatMoney(evaluation.total, currency)}
          </strong>
        </div>
        <div className="flex justify-between">
          <span>المتبقي (آجل على العميل):</span>
          <strong id="invRemDisplay" className="num">
            {formatMoney(evaluation.remaining, currency)}
          </strong>
        </div>
        <div className="flex justify-between text-muted">
          <span>هامش الربح التقديري (متوسط التكلفة المرجح):</span>
          <strong id="invMarginDisplay" className="text-ok">
            +{evaluation.marginPct}%
          </strong>
        </div>
      </div>
    </AppDialog>
  );
}
