import * as React from 'react';
import { Trash2 } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { parseNormalizedNumber } from '@/lib/digits';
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

interface BuilderPurchaseLine {
  uid: string;
  productId: string;
  qty: string;
  unitCost: string;
}

function nextUid(): string {
  if (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function') {
    return crypto.randomUUID();
  }
  return `pln-${Math.random().toString(36).slice(2, 10)}`;
}

export interface PurchaseInvoiceBuilderProps {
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
  onSuccessNavigate?: () => void;
}

export function PurchaseInvoiceBuilder({
  catalog,
  suppliers,
  warehouses,
  onSubmitPurchase,
  onSuccessNavigate,
}: PurchaseInvoiceBuilderProps) {
  const [supplierId, setSupplierId] = React.useState<string>(suppliers[0]?.id ?? '');
  const [warehouseId, setWarehouseId] = React.useState<WarehouseId>(warehouses[0]?.id ?? '');
  const [currency, setCurrency] = React.useState<Currency>('IQD');
  const [lines, setLines] = React.useState<BuilderPurchaseLine[]>(() => [
    {
      uid: nextUid(),
      productId: catalog[0]?.id ?? '',
      qty: '10',
      unitCost: String(catalog[0]?.iqdCost || 50000),
    },
  ]);
  const [paidRaw, setPaidRaw] = React.useState<string>('0');
  const [exchangeRateRaw, setExchangeRateRaw] = React.useState<string>('');
  const [submitAttempted, setSubmitAttempted] = React.useState<boolean>(false);
  const [submitting, setSubmitting] = React.useState<boolean>(false);
  const inFlightRef = React.useRef<boolean>(false);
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
    setLines((prev) => {
      if (prev.length === 0 && firstProd) {
        return [
          {
            uid: nextUid(),
            productId: firstProd.id,
            qty: '10',
            unitCost: String(firstProd.iqdCost || 50000),
          },
        ];
      }
      if (firstProd && prev[0] && !catalog.some((p) => p.id === prev[0]!.productId)) {
        return prev.map((item, idx) =>
          idx === 0
            ? {
                ...item,
                productId: firstProd.id,
                unitCost: String(currency === 'USD' ? firstProd.usdCost || 10 : firstProd.iqdCost || 50000),
              }
            : item,
        );
      }
      return prev;
    });
  }, [catalog, currency]);

  const supplier = suppliers.find((s) => s.id === supplierId);
  const evalLines: PurchaseLineInput[] = React.useMemo(
    () => lines.map((l) => ({ productId: l.productId, qty: l.qty, unitCost: l.unitCost })),
    [lines],
  );

  const evaluation = evaluatePurchaseInvoice({
    lines: evalLines,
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
        return {
          ...line,
          unitCost: String(nextCurr === 'USD' ? prod.usdCost || 10 : prod.iqdCost || 50000),
        };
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
        return prev.map((item, i) => {
          if (i !== idx) return item;
          const currQty = parseNormalizedNumber(item.qty);
          return { ...item, qty: String(Number.isFinite(currQty) ? currQty + 1 : 1) };
        });
      }
      return [
        ...prev,
        {
          uid: nextUid(),
          productId: prod.id,
          qty: '1',
          unitCost: String(currency === 'USD' ? prod.usdCost || 10 : prod.iqdCost || 50000),
        },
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
  const showExchangeRateErr = Boolean(
    exchangeRateError && (submitAttempted || exchangeRateRaw !== ''),
  );

  const payloadFingerprint = React.useMemo(
    () =>
      JSON.stringify({
        supplierId,
        warehouseId,
        currency,
        lines: evalLines,
        paidRaw,
        exchangeRateRaw: needsExchangeRate ? exchangeRateRaw : '1',
      }),
    [supplierId, warehouseId, currency, evalLines, paidRaw, needsExchangeRate, exchangeRateRaw],
  );
  const { getKey: getPurchaseIdempotencyKey, reset: resetPurchaseIdempotencyKey } =
    useStableIdempotencyKey(payloadFingerprint);

  const handleSubmit = async () => {
    setSubmitAttempted(true);
    if (inFlightRef.current || submitting) return;
    if (!evaluation.canSubmit || Boolean(exchangeRateError)) return;

    inFlightRef.current = true;
    setSubmitting(true);
    const invoiceExchangeRate = needsExchangeRate ? parseNormalizedNumber(exchangeRateRaw) : 1;
    const idempotencyKey = getPurchaseIdempotencyKey();

    try {
      const ok = await onSubmitPurchase({
        supplierId,
        warehouseId,
        currency,
        lines: evalLines,
        paidRaw,
        invoiceExchangeRate,
        idempotencyKey,
      });
      if (ok) {
        resetPurchaseIdempotencyKey();
        setSubmitAttempted(false);
        setPaidRaw('0');
        setExchangeRateRaw('');
        onSuccessNavigate?.();
      }
    } finally {
      inFlightRef.current = false;
      setSubmitting(false);
    }
  };

  return (
    <section
      id="purchaseInvoiceBuilder"
      aria-label="إنشاء فاتورة شراء جديدة"
      className="grid grid-cols-1 gap-5 lg:grid-cols-[minmax(0,1fr)_360px]"
    >
      <Card>
        <CardHeader>
          <div>
            <CardTitle className="text-[17px]">بيانات المورد وأصناف الشراء</CardTitle>
            <div className="mt-0.5 text-[12px] text-muted">
              يحدّث متوسط التكلفة المرجح والمخزون تلقائياً عند الترحيل
            </div>
          </div>
          <div
            className="inline-flex overflow-hidden rounded-[var(--radius-control)] border border-border-strong"
            role="group"
            aria-label="عملة فاتورة الشراء"
          >
            <button
              type="button"
              aria-pressed={currency === 'IQD'}
              onClick={() => handleCurrencyChange('IQD')}
              className={`cursor-pointer px-3 py-1.5 text-[12px] font-bold transition-colors ${
                currency === 'IQD'
                  ? 'bg-primary-fill text-primary-ink'
                  : 'bg-surface text-muted hover:text-ink'
              }`}
            >
              دينار عراقي (د.ع)
            </button>
            <button
              type="button"
              aria-pressed={currency === 'USD'}
              onClick={() => handleCurrencyChange('USD')}
              className={`cursor-pointer px-3 py-1.5 text-[12px] font-bold transition-colors ${
                currency === 'USD'
                  ? 'bg-primary-fill text-primary-ink'
                  : 'bg-surface text-muted hover:text-ink'
              }`}
            >
              دولار أمريكي ($)
            </button>
          </div>
        </CardHeader>

        <CardContent className="flex flex-col gap-4">
          <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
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
          </div>

          <div className="flex flex-col gap-1">
            <label htmlFor="purBarcodeInput" className="text-[12.5px] font-semibold text-ink-2">
              مسح الباركود السريع للاستلام (Enter)
            </label>
            <div className="flex gap-2">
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
                placeholder="امسح الباركود ثم اضغط Enter"
                aria-invalid={Boolean(barcodeError)}
              />
              <Button type="button" onClick={handleBarcodeScan}>
                إضافة
              </Button>
            </div>
            {barcodeError && (
              <span role="alert" className="text-[12px] font-semibold text-danger">
                {barcodeError}
              </span>
            )}
          </div>

          {needsExchangeRate && (
            <div className="flex flex-col gap-1 rounded-[var(--radius-control)] border border-warn/40 bg-warn-soft/40 p-3">
              <label htmlFor="purExchangeRate" className="text-[12.5px] font-semibold text-ink-2">
                سعر الصرف للفاتورة (د.ع مقابل 1 دولار — حتى 4 منازل عشرية)
              </label>
              <Input
                id="purExchangeRate"
                dir="ltr"
                type="text"
                inputMode="decimal"
                placeholder="مثال: 1480 أو ١٤٨٠"
                value={exchangeRateRaw}
                onChange={(e) => setExchangeRateRaw(e.target.value)}
                aria-invalid={showExchangeRateErr}
              />
              {showExchangeRateErr && (
                <span role="alert" className="text-[12px] font-semibold text-danger">
                  {exchangeRateError}
                </span>
              )}
            </div>
          )}

          <div className="flex items-center justify-between pt-1">
            <span className="text-[13px] font-bold text-ink">
              أصناف فاتورة الشراء ({currency === 'USD' ? '$' : 'د.ع'})
            </span>
            <Button
              id="addPurLineBtn"
              size="sm"
              onClick={() => {
                const p = catalog[1] ?? catalog[0];
                if (!p) return;
                setLines((prev) => [
                  ...prev,
                  {
                    uid: nextUid(),
                    productId: p.id,
                    qty: '10',
                    unitCost: String(currency === 'USD' ? p.usdCost || 10 : p.iqdCost || 50000),
                  },
                ]);
              }}
            >
              + إضافة صنف
            </Button>
          </div>

          <div id="purLinesContainer" className="flex flex-col gap-2.5">
            {lines.map((line, idx) => (
              <div
                key={line.uid}
                className="pur-line-row grid grid-cols-1 items-center gap-2 rounded-[var(--radius-control)] border border-border bg-surface-sub p-2.5 sm:grid-cols-[minmax(0,1fr)_88px_115px_100px_auto]"
              >
                <select
                  aria-label={`اختيار صنف الشراء ${idx + 1}`}
                  value={line.productId}
                  onChange={(e) => {
                    const val = e.target.value;
                    const prod = catalog.find((p) => p.id === val);
                    setLines((prev) =>
                      prev.map((item) =>
                        item.uid === line.uid
                          ? {
                              ...item,
                              productId: val,
                              unitCost: prod
                                ? String(currency === 'USD' ? prod.usdCost || 10 : prod.iqdCost || 50000)
                                : item.unitCost,
                            }
                          : item,
                      ),
                    );
                  }}
                  className="w-full rounded-[var(--radius-control)] border border-border-strong bg-surface px-2 py-1.5 text-[12.5px] text-ink"
                >
                  {catalog.map((p) => (
                    <option key={p.id} value={p.id}>
                      {p.name}
                    </option>
                  ))}
                </select>

                <Input
                  dir="ltr"
                  type="text"
                  inputMode="numeric"
                  aria-label={`كمية الشراء ${idx + 1}`}
                  value={line.qty}
                  onChange={(e) => {
                    const val = e.target.value;
                    setLines((prev) =>
                      prev.map((item) => (item.uid === line.uid ? { ...item, qty: val } : item)),
                    );
                  }}
                  className="text-center font-bold"
                />

                <Input
                  dir="ltr"
                  type="text"
                  inputMode={currency === 'USD' ? 'decimal' : 'numeric'}
                  aria-label={`تكلفة الوحدة ${idx + 1}`}
                  value={line.unitCost}
                  onChange={(e) => {
                    const val = e.target.value;
                    setLines((prev) =>
                      prev.map((item) =>
                        item.uid === line.uid ? { ...item, unitCost: val } : item,
                      ),
                    );
                  }}
                  className="text-center"
                />

                <div className="num text-left text-[13px] font-bold text-ink">
                  {formatMoney(evaluation.lineSubtotals[idx] ?? 0, currency)}
                </div>

                <Button
                  type="button"
                  size="sm"
                  variant="ghost"
                  aria-label="حذف سطر الشراء"
                  disabled={lines.length <= 1}
                  onClick={() =>
                    setLines((prev) =>
                      prev.length > 1 ? prev.filter((item) => item.uid !== line.uid) : prev,
                    )
                  }
                >
                  <Trash2 className="h-4 w-4 text-danger" aria-hidden="true" />
                </Button>
              </div>
            ))}
          </div>

          {evaluation.error && (
            <div
              role="alert"
              className="rounded-[var(--radius-control)] border border-danger/40 bg-danger-soft px-3 py-2 text-[12.5px] font-semibold text-danger"
            >
              {evaluation.error}
            </div>
          )}
        </CardContent>
      </Card>

      <div className="flex flex-col gap-4">
        <Card className="sticky top-[74px]">
          <CardHeader>
            <CardTitle className="text-[16px]">ملخص فاتورة الشراء</CardTitle>
          </CardHeader>
          <CardContent className="flex flex-col gap-3.5">
            <div className="flex items-center justify-between text-[13px]">
              <span className="text-muted">إجمالي الشراء</span>
              <strong className="num text-[17px] font-extrabold text-ink">
                {formatMoney(evaluation.total, currency)}
              </strong>
            </div>

            <div className="flex flex-col gap-1">
              <label htmlFor="purPaid" className="text-[12.5px] font-semibold text-ink-2">
                المدفوع للمورد ({currency === 'USD' ? '$' : 'د.ع'})
              </label>
              <Input
                id="purPaid"
                dir="ltr"
                type="text"
                inputMode={currency === 'USD' ? 'decimal' : 'numeric'}
                value={paidRaw}
                onChange={(e) => setPaidRaw(e.target.value)}
              />
            </div>

            <div className="flex items-center justify-between rounded-[var(--radius-control)] bg-surface-sub px-3 py-2 text-[13px]">
              <span className="text-muted">المتبقي للمورد</span>
              <strong className="num font-bold text-warn">
                {formatMoney(evaluation.remaining, currency)}
              </strong>
            </div>

            <Button
              id="submitPurchaseBtn"
              variant="primary"
              disabled={submitting || !evaluation.canSubmit || Boolean(exchangeRateError)}
              onClick={() => void handleSubmit()}
              className="w-full py-2.5 text-[14px]"
            >
              {submitting ? 'جارٍ الترحيل...' : 'ترحيل فاتورة الشراء'}
            </Button>
          </CardContent>
        </Card>
      </div>
    </section>
  );
}
