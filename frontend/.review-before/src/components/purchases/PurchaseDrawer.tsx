import * as React from 'react';
import { X } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { AppDialog } from '@/components/ui/dialog';
import { Input } from '@/components/ui/input';
import { formatMoney } from '@/lib/format';
import { useStableIdempotencyKey } from '@/lib/idempotency';
import { evaluatePurchaseInvoice, lookupBarcode, validateExchangeRate } from '@/lib/validation';
import type {
  Currency,
  Product,
  PurchaseLineInput,
  Supplier,
  Warehouse,
  WarehouseId,
} from '@/types/trade';

export interface PurchaseDrawerProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  catalog: ReadonlyArray<Product>;
  suppliers: ReadonlyArray<Supplier>;
  warehouses: ReadonlyArray<Warehouse>;
  onSubmitPurchase: (params: {
    supplierId: string;
    warehouseId: WarehouseId;
    currency: Currency;
    lines: ReadonlyArray<PurchaseLineInput>;
    paidRaw: string;
    invoiceExchangeRate: number;
    idempotencyKey: string;
  }) => Promise<boolean> | boolean;
}

export function PurchaseDrawer({
  open,
  onOpenChange,
  catalog,
  suppliers,
  warehouses,
  onSubmitPurchase,
}: PurchaseDrawerProps) {
  const [supplierId, setSupplierId] = React.useState<string>(suppliers[0]?.id ?? '');
  const [warehouseId, setWarehouseId] = React.useState<WarehouseId>(warehouses[0]?.id ?? '');
  const [currency, setCurrency] = React.useState<Currency>('IQD');
  const [lines, setLines] = React.useState<PurchaseLineInput[]>([
    { productId: catalog[0]?.id ?? '', qty: 10, unitCost: catalog[0]?.iqdCost ?? 50000 },
  ]);
  const [paidRaw, setPaidRaw] = React.useState<string>('0');
  const [exchangeRateRaw, setExchangeRateRaw] = React.useState<string>('');
  const [submitAttempted, setSubmitAttempted] = React.useState<boolean>(false);
  const [submitting, setSubmitting] = React.useState<boolean>(false);
  const [barcodeInput, setBarcodeInput] = React.useState<string>('');
  const [barcodeError, setBarcodeError] = React.useState<string>('');

  React.useEffect(() => {
    const first = suppliers[0];
    if (first && !suppliers.some((s) => s.id === supplierId)) {
      setSupplierId(first.id);
    }
  }, [suppliers, supplierId]);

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
      setLines([{ productId: firstProd.id, qty: 10, unitCost: firstProd.iqdCost || 50000 }]);
    }
  }, [catalog, lines]);

  const supplier = suppliers.find((s) => s.id === supplierId);
  const evaluation = evaluatePurchaseInvoice({
    lines,
    catalog,
    supplier,
    warehouseId,
    currency,
    paidRaw,
    validWarehouseIds: new Set(warehouses.map((w) => w.id)),
  });

  const handleCurrencyChange = (nextCurr: Currency) => {
    setCurrency(nextCurr);
    setLines((prev) =>
      prev.map((line) => {
        const prod = catalog.find((p) => p.id === line.productId);
        if (!prod) return line;
        return { ...line, unitCost: nextCurr === 'USD' ? prod.usdCost : prod.iqdCost };
      }),
    );
    setPaidRaw('0');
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
      return [
        ...prev,
        { productId: prod.id, qty: 1, unitCost: currency === 'USD' ? prod.usdCost : prod.iqdCost },
      ];
    });
    setBarcodeInput('');
  };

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
        supplierId,
        warehouseId,
        currency,
        lines,
        paidRaw,
        exchangeRateRaw: needsExchangeRate ? exchangeRateRaw : '1',
      }),
    [supplierId, warehouseId, currency, lines, paidRaw, needsExchangeRate, exchangeRateRaw],
  );
  const { getKey: getPurchaseIdempotencyKey, reset: resetPurchaseIdempotencyKey } =
    useStableIdempotencyKey(payloadFingerprint);

  React.useEffect(() => {
    if (!open) {
      resetPurchaseIdempotencyKey();
      setSubmitAttempted(false);
    }
  }, [open, resetPurchaseIdempotencyKey]);

  const handleSubmit = async () => {
    setSubmitAttempted(true);
    if (!evaluation.canSubmit || Boolean(exchangeRateError) || submitting) return;
    const invoiceExchangeRate = needsExchangeRate ? Number(exchangeRateRaw) : 1;
    const idempotencyKey = getPurchaseIdempotencyKey();
    setSubmitting(true);
    try {
      const ok = await onSubmitPurchase({
        supplierId,
        warehouseId,
        currency,
        lines,
        paidRaw,
        invoiceExchangeRate,
        idempotencyKey,
      });
      if (ok) {
        resetPurchaseIdempotencyKey();
        setSubmitAttempted(false);
        onOpenChange(false);
      }
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <AppDialog
      open={open}
      onOpenChange={onOpenChange}
      title="إنشاء فاتورة شراء من مورد"
      mode="sheet"
      widthClassName="max-w-[520px]"
      contentId="purchaseDrawer"
      footer={
        <>
          <span className="text-[11.5px] text-muted">يحدّث متوسط التكلفة المرجح تلقائياً</span>
          <div className="flex gap-2">
            <Button onClick={() => onOpenChange(false)}>إلغاء</Button>
            <Button variant="primary" onClick={handleSubmit}>
              ترحيل فاتورة الشراء
            </Button>
          </div>
        </>
      }
    >
      <div className="flex flex-col gap-1">
        <label htmlFor="purSup" className="text-[12.5px] font-semibold text-ink-2">
          المورد
        </label>
        <select
          id="purSup"
          value={supplierId}
          onChange={(e) => setSupplierId(e.target.value)}
          className="w-full rounded-[var(--radius-control)] border border-border-strong bg-surface px-2.5 py-2 text-[13px] text-ink"
        >
          {suppliers.map((s) => (
            <option key={s.id} value={s.id}>
              {s.name}
            </option>
          ))}
        </select>
      </div>

      <div className="grid grid-cols-1 gap-2.5 sm:grid-cols-2">
        <div className="flex flex-col gap-1">
          <label htmlFor="purWh" className="text-[12.5px] font-semibold text-ink-2">
            المخزن المستلم
          </label>
          <select
            id="purWh"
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
          <label htmlFor="purCurr" className="text-[12.5px] font-semibold text-ink-2">
            عملة الشراء
          </label>
          <select
            id="purCurr"
            value={currency}
            onChange={(e) => handleCurrencyChange(e.target.value as Currency)}
            className="w-full rounded-[var(--radius-control)] border border-border-strong bg-surface px-2.5 py-2 text-[13px] text-ink"
          >
            <option value="IQD">دينار عراقي (د.ع)</option>
            <option value="USD">دولار أمريكي ($)</option>
          </select>
        </div>
      </div>

      {needsExchangeRate && (
        <div className="flex flex-col gap-1">
          <label htmlFor="purExchangeRate" className="text-[12.5px] font-semibold text-ink-2">
            سعر الصرف للفاتورة (د.ع مقابل 1 دولار — حتى 4 منازل عشرية)
          </label>
          <Input
            id="purExchangeRate"
            dir="ltr"
            type="number"
            min={0.0001}
            step="0.0001"
            placeholder="أدخل سعر الصرف الفعلي (مثال: 1480)"
            value={exchangeRateRaw}
            onChange={(e) => setExchangeRateRaw(e.target.value)}
            aria-invalid={showExchangeRateErr}
            aria-describedby={showExchangeRateErr ? 'purExchangeRateErr' : undefined}
          />
          {showExchangeRateErr && (
            <span id="purExchangeRateErr" role="alert" className="text-[12px] font-semibold text-danger">
              {exchangeRateError}
            </span>
          )}
        </div>
      )}

      <div className="flex flex-col gap-1">
        <label htmlFor="purBarcodeInput" className="text-[12.5px] font-semibold text-ink-2">
          مسح الباركود السريع للاستلام (Enter)
        </label>
        <Input
          id="purBarcodeInput"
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
          aria-describedby={barcodeError ? 'purBarcodeErr' : undefined}
        />
        {barcodeError && (
          <span id="purBarcodeErr" role="alert" className="text-[12px] font-semibold text-danger">
            {barcodeError}
          </span>
        )}
      </div>

      <div className="flex items-center justify-between">
        <span id="purCostColHint" className="text-[12.5px] font-bold text-ink-2">
          {currency === 'USD'
            ? 'أصناف فاتورة الشراء (الكمية · تكلفة الوحدة $)'
            : 'أصناف فاتورة الشراء (الكمية · تكلفة الوحدة د.ع)'}
        </span>
        <Button
          id="addPurLineBtn"
          size="sm"
          onClick={() => {
            const p = catalog[1] ?? catalog[0]!;
            setLines((prev) => [
              ...prev,
              { productId: p.id, qty: 10, unitCost: currency === 'USD' ? p.usdCost : p.iqdCost },
            ]);
          }}
        >
          + إضافة صنف
        </Button>
      </div>

      <div id="purLinesContainer" className="flex flex-col gap-2">
        {lines.map((line, idx) => (
          <div
            key={`${idx}-${line.productId}`}
            className="pur-line-row grid grid-cols-[1fr_64px_86px_auto] items-center gap-1.5 rounded-[var(--radius-control)] border border-border p-1.5"
          >
            <select
              aria-label={`اختيار صنف الشراء ${idx + 1}`}
              value={line.productId}
              onChange={(e) => {
                const prod = catalog.find((p) => p.id === e.target.value);
                setLines((prev) =>
                  prev.map((item, i) =>
                    i === idx
                      ? {
                          ...item,
                          productId: e.target.value,
                          unitCost: prod
                            ? currency === 'USD'
                              ? prod.usdCost
                              : prod.iqdCost
                            : item.unitCost,
                        }
                      : item,
                  ),
                );
              }}
              className="w-full min-w-0 rounded-[var(--radius-control)] border border-border-strong bg-surface px-2 py-1.5 text-[12px] text-ink"
            >
              {catalog.map((p) => (
                <option key={p.id} value={p.id}>
                  {p.name}
                </option>
              ))}
            </select>
            <Input
              dir="ltr"
              className="pur-line-qty py-1.5 text-center"
              type="number"
              min={1}
              step={1}
              value={line.qty}
              aria-label={`كمية صنف الشراء ${idx + 1}`}
              aria-invalid={Boolean(evaluation.lineErrors[idx]?.qty)}
              onChange={(e) => {
                const raw = e.target.value;
                setLines((prev) =>
                  prev.map((item, i) =>
                    i === idx ? { ...item, qty: raw === '' ? '' : Number(raw) } : item,
                  ),
                );
              }}
            />
            <Input
              dir="ltr"
              className="pur-line-cost py-1.5 text-center"
              type="number"
              min={currency === 'USD' ? 0.01 : 1}
              step={currency === 'USD' ? '0.01' : '1'}
              value={line.unitCost}
              aria-label={`تكلفة وحدة الصنف ${idx + 1}`}
              aria-invalid={Boolean(evaluation.lineErrors[idx]?.cost)}
              onChange={(e) => {
                const raw = e.target.value;
                setLines((prev) =>
                  prev.map((item, i) =>
                    i === idx ? { ...item, unitCost: raw === '' ? '' : Number(raw) } : item,
                  ),
                );
              }}
            />
            <div className="flex items-center gap-1">
              <span id={`purLineSub-${idx}`} className="num text-[11.5px] font-bold">
                {formatMoney(evaluation.lineSubtotals[idx] ?? 0, currency)}
              </span>
              {lines.length > 1 && (
                <Button
                  size="sm"
                  aria-label={`حذف صنف الشراء ${idx + 1}`}
                  onClick={() => setLines((prev) => prev.filter((_, i) => i !== idx))}
                >
                  <X className="h-3 w-3" aria-hidden="true" />
                </Button>
              )}
            </div>
          </div>
        ))}
      </div>

      <div className="flex flex-col gap-1">
        <label htmlFor="purPaid" id="purPaidLbl" className="text-[12.5px] font-semibold text-ink-2">
          {currency === 'USD' ? 'المدفوع للمورد الآن ($)' : 'المدفوع للمورد الآن (د.ع)'}
        </label>
        <Input
          id="purPaid"
          dir="ltr"
          type="number"
          min={0}
          step={currency === 'USD' ? '0.01' : '1'}
          value={paidRaw}
          onChange={(e) => setPaidRaw(e.target.value)}
          aria-invalid={evaluation.paidInvalid}
          aria-describedby={evaluation.error ? 'purErr' : undefined}
        />
      </div>

      {evaluation.error && (
        <span id="purErr" role="alert" className="text-[12px] font-semibold text-danger">
          {evaluation.error}
        </span>
      )}

      <div className="flex flex-wrap justify-between gap-2 rounded-[var(--radius-control)] border border-border bg-surface-sub px-3 py-2.5 text-[12.5px]">
        <span>
          الإجمالي: <strong id="purTotalDisp" className="num">{formatMoney(evaluation.total, currency)}</strong>
        </span>
        <span>
          المتبقي للمورد:{' '}
          <strong id="purRemDisp" className="num">{formatMoney(evaluation.remaining, currency)}</strong>
        </span>
      </div>
    </AppDialog>
  );
}
