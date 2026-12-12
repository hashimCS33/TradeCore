import * as React from 'react';
import { Trash2 } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { parseNormalizedNumber } from '@/lib/digits';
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

interface BuilderLine {
  uid: string;
  productId: string;
  qty: string;
}

function nextUid(): string {
  if (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function') {
    return crypto.randomUUID();
  }
  return `ln-${Math.random().toString(36).slice(2, 10)}`;
}

function getProductStock(product: Product, warehouseId: WarehouseId): number {
  return product.stockByWarehouse[warehouseId] ?? 0;
}

export interface SalesInvoiceBuilderProps {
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
  onSuccessNavigate?: () => void;
}

export function SalesInvoiceBuilder({
  catalog,
  customers,
  warehouses,
  userRole = 'Owner',
  onSubmitSale,
  onSuccessNavigate,
}: SalesInvoiceBuilderProps) {
  const [customerId, setCustomerId] = React.useState<string>(customers[0]?.id ?? '');
  const [warehouseId, setWarehouseId] = React.useState<WarehouseId>(warehouses[0]?.id ?? '');
  const [currency, setCurrency] = React.useState<Currency>('IQD');
  const [lines, setLines] = React.useState<BuilderLine[]>(() => [
    { uid: nextUid(), productId: catalog[0]?.id ?? '', qty: '2' },
  ]);
  const [paidRaw, setPaidRaw] = React.useState<string>('0');
  const [exchangeRateRaw, setExchangeRateRaw] = React.useState<string>('');
  const [overrideApproved, setOverrideApproved] = React.useState<boolean>(false);
  const [submitAttempted, setSubmitAttempted] = React.useState<boolean>(false);
  const [submitting, setSubmitting] = React.useState<boolean>(false);
  const inFlightRef = React.useRef<boolean>(false);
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
    setLines((prev) => {
      if (prev.length === 0 && firstProd) {
        return [{ uid: nextUid(), productId: firstProd.id, qty: '2' }];
      }
      if (firstProd && prev[0] && !catalog.some((p) => p.id === prev[0]!.productId)) {
        return prev.map((item, idx) =>
          idx === 0 ? { ...item, productId: firstProd.id } : item,
        );
      }
      return prev;
    });
  }, [catalog]);

  const customer = customers.find((c) => c.id === customerId);
  const evalLines: SalesInvoiceLineInput[] = React.useMemo(
    () => lines.map((l) => ({ productId: l.productId, qty: l.qty })),
    [lines],
  );

  const evaluation = evaluateSalesInvoice({
    lines: evalLines,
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
  const showExchangeRateErr = Boolean(
    exchangeRateError && (submitAttempted || exchangeRateRaw !== ''),
  );

  const payloadFingerprint = React.useMemo(
    () =>
      JSON.stringify({
        customerId,
        warehouseId,
        currency,
        lines: evalLines,
        paidRaw,
        overrideApproved,
        exchangeRateRaw: needsExchangeRate ? exchangeRateRaw : '1',
      }),
    [
      customerId,
      warehouseId,
      currency,
      evalLines,
      paidRaw,
      overrideApproved,
      needsExchangeRate,
      exchangeRateRaw,
    ],
  );
  const { getKey: getSaleIdempotencyKey, reset: resetSaleIdempotencyKey } =
    useStableIdempotencyKey(payloadFingerprint);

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
        return prev.map((item, i) => {
          if (i !== idx) return item;
          const currentQty = parseNormalizedNumber(item.qty);
          const nextQty = Number.isFinite(currentQty) ? currentQty + 1 : 1;
          return { ...item, qty: String(nextQty) };
        });
      }
      return [...prev, { uid: nextUid(), productId: prod.id, qty: '1' }];
    });
    setBarcodeInput('');
  };

  const handleSubmit = async () => {
    setSubmitAttempted(true);
    if (inFlightRef.current || submitting) return;
    if (!evaluation.canSubmit || Boolean(exchangeRateError)) return;

    inFlightRef.current = true;
    setSubmitting(true);
    const invoiceExchangeRate = needsExchangeRate ? parseNormalizedNumber(exchangeRateRaw) : 1;
    const idempotencyKey = getSaleIdempotencyKey();

    try {
      const ok = await onSubmitSale({
        customerId,
        warehouseId,
        currency,
        lines: evalLines,
        paidRaw,
        overrideApproved,
        invoiceExchangeRate,
        idempotencyKey,
      });
      if (ok) {
        resetSaleIdempotencyKey();
        resetOverride();
        setPaidRaw('0');
        setExchangeRateRaw('');
        if (catalog[0]) {
          setLines([{ uid: nextUid(), productId: catalog[0].id, qty: '2' }]);
        }
        onSuccessNavigate?.();
      }
    } finally {
      inFlightRef.current = false;
      setSubmitting(false);
    }
  };

  const showCreditErr = Boolean(evaluation.creditError && submitAttempted);
  const creditRatio =
    evaluation.creditLimit > 0
      ? Math.min(100, Math.round((evaluation.projectedBalance / evaluation.creditLimit) * 100))
      : evaluation.projectedBalance > 0
        ? 100
        : 0;

  return (
    <section
      id="salesInvoiceBuilder"
      aria-label="إنشاء فاتورة بيع جديدة"
      className="grid grid-cols-1 gap-5 lg:grid-cols-[minmax(0,1fr)_360px]"
    >
      {/* Left / Primary 70% Canvas: Customer, Warehouse, Barcode & Product Lines */}
      <Card>
        <CardHeader>
          <div>
            <CardTitle className="text-[17px]">بيانات الفاتورة والأصناف</CardTitle>
            <div className="mt-0.5 text-[12px] text-muted">
              يقبل الإدخال بالأرقام العربية (٠-٩) والإنجليزية (0-9) مع تحقق فوري من رصيد المخزن
            </div>
          </div>
          <div
            className="inline-flex overflow-hidden rounded-[var(--radius-control)] border border-border-strong"
            role="group"
            aria-label="عملة الفاتورة"
          >
            <button
              type="button"
              aria-pressed={currency === 'IQD'}
              onClick={() => {
                setCurrency('IQD');
                setPaidRaw('0');
                resetOverride();
              }}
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
              onClick={() => {
                setCurrency('USD');
                setPaidRaw('0');
                resetOverride();
              }}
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
              <label htmlFor="invCustomer" className="text-[12.5px] font-semibold text-ink-2">
                العميل / التاجر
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
                    {c.name} ({c.city})
                  </option>
                ))}
              </select>
            </div>

            <div className="flex flex-col gap-1">
              <label htmlFor="invWh" className="text-[12.5px] font-semibold text-ink-2">
                المخزن المجهز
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
          </div>

          <div className="flex flex-col gap-1">
            <label htmlFor="invBarcodeInput" className="text-[12.5px] font-semibold text-ink-2">
              مسح الباركود السريع (Enter)
            </label>
            <div className="flex gap-2">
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
                placeholder="امسح الباركود أو اكتبه ثم اضغط Enter"
                aria-invalid={Boolean(barcodeError)}
                aria-describedby={barcodeError ? 'invBarcodeErr' : undefined}
              />
              <Button type="button" onClick={handleBarcodeScan}>
                إضافة
              </Button>
            </div>
            {barcodeError && (
              <span id="invBarcodeErr" role="alert" className="text-[12px] font-semibold text-danger">
                {barcodeError}
              </span>
            )}
          </div>

          {needsExchangeRate && (
            <div className="flex flex-col gap-1 rounded-[var(--radius-control)] border border-warn/40 bg-warn-soft/40 p-3">
              <label htmlFor="invExchangeRate" className="text-[12.5px] font-semibold text-ink-2">
                سعر الصرف للفاتورة (د.ع مقابل 1 دولار — حتى 4 منازل عشرية)
              </label>
              <Input
                id="invExchangeRate"
                dir="ltr"
                type="text"
                inputMode="decimal"
                placeholder="مثال: 1480 أو ١٤٨٠"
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

          <div className="flex items-center justify-between pt-1">
            <span className="text-[13px] font-bold text-ink">أصناف الفاتورة ({lines.length})</span>
            <Button
              id="addInvLineBtn"
              size="sm"
              onClick={() => {
                const p = catalog[1] ?? catalog[0];
                if (!p) return;
                setLines((prev) => [...prev, { uid: nextUid(), productId: p.id, qty: '1' }]);
              }}
            >
              + إضافة سطر صنف
            </Button>
          </div>

          <div id="invLinesContainer" className="flex flex-col gap-2.5">
            {lines.map((line, idx) => {
              const prod = catalog.find((p) => p.id === line.productId);
              const stock = prod ? getProductStock(prod, warehouseId) : 0;
              const unitPrice = prod ? (currency === 'USD' ? prod.usdPrice : prod.iqdPrice) : 0;
              const sub = evaluation.lineSubtotals[idx] ?? 0;
              return (
                <div
                  key={line.uid}
                  className="inv-line-row grid grid-cols-1 items-center gap-2 rounded-[var(--radius-control)] border border-border bg-surface-sub p-2.5 sm:grid-cols-[minmax(0,1fr)_100px_110px_auto]"
                >
                  <div className="flex flex-col gap-1">
                    <select
                      aria-label={`اختيار الصنف ${idx + 1}`}
                      value={line.productId}
                      onChange={(e) => {
                        const val = e.target.value;
                        setLines((prev) =>
                          prev.map((item) =>
                            item.uid === line.uid ? { ...item, productId: val } : item,
                          ),
                        );
                      }}
                      className="w-full rounded-[var(--radius-control)] border border-border-strong bg-surface px-2 py-1.5 text-[12.5px] text-ink"
                    >
                      {catalog.map((p) => (
                        <option key={p.id} value={p.id}>
                          {p.name} — متاح: {getProductStock(p, warehouseId)}
                        </option>
                      ))}
                    </select>
                    <div className="flex flex-wrap items-center gap-2 text-[11px] text-muted">
                      <span>
                        السعر: <strong className="num text-ink">{formatMoney(unitPrice, currency)}</strong>
                      </span>
                      <span>·</span>
                      <span>
                        المتاح بالمخزن:{' '}
                        <strong className={`num ${stock <= 0 ? 'text-danger' : 'text-ok'}`}>
                          {stock}
                        </strong>
                      </span>
                    </div>
                  </div>

                  <div className="flex flex-col gap-0.5">
                    <label
                      htmlFor={`saleQty-${line.uid}`}
                      className="text-[11px] font-semibold text-muted sm:sr-only"
                    >
                      الكمية
                    </label>
                    <Input
                      id={`saleQty-${line.uid}`}
                      dir="ltr"
                      type="text"
                      inputMode="numeric"
                      aria-label={`كمية الصنف ${idx + 1}`}
                      value={line.qty}
                      onChange={(e) => {
                        const val = e.target.value;
                        setLines((prev) =>
                          prev.map((item) =>
                            item.uid === line.uid ? { ...item, qty: val } : item,
                          ),
                        );
                      }}
                      className="text-center font-bold"
                    />
                  </div>

                  <div className="num text-left text-[13px] font-bold text-ink">
                    {formatMoney(sub, currency)}
                  </div>

                  <Button
                    type="button"
                    size="sm"
                    variant="ghost"
                    aria-label="حذف السطر"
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
              );
            })}
          </div>

          {evaluation.linesError && (
            <div
              id="invLinesErr"
              role="alert"
              className="rounded-[var(--radius-control)] border border-danger/40 bg-danger-soft px-3 py-2 text-[12.5px] font-semibold text-danger"
            >
              {evaluation.linesError}
            </div>
          )}
        </CardContent>
      </Card>

      {/* Right / Summary 30% Sticky Rail: Totals, Payment, Credit Limit & Submit */}
      <div className="flex flex-col gap-4">
        <Card className="sticky top-[74px]">
          <CardHeader>
            <CardTitle className="text-[16px]">ملخص الفاتورة والتحصيل</CardTitle>
          </CardHeader>
          <CardContent className="flex flex-col gap-3.5">
            <div className="flex items-center justify-between text-[13px]">
              <span className="text-muted">إجمالي الفاتورة</span>
              <strong id="invTotalDisplay" className="num text-[17px] font-extrabold text-ink">
                {formatMoney(evaluation.total, currency)}
              </strong>
            </div>

            <div className="flex flex-col gap-1">
              <label htmlFor="invPaid" className="text-[12.5px] font-semibold text-ink-2">
                المبلغ المدفوع مقدماً ({currency === 'USD' ? '$' : 'د.ع'})
              </label>
              <Input
                id="invPaid"
                dir="ltr"
                type="text"
                inputMode={currency === 'USD' ? 'decimal' : 'numeric'}
                value={paidRaw}
                onChange={(e) => {
                  setPaidRaw(e.target.value);
                  resetOverride();
                }}
                aria-invalid={Boolean(evaluation.paidError)}
                aria-describedby={evaluation.paidError ? 'invPaidErr' : undefined}
              />
              {evaluation.paidError && (
                <span id="invPaidErr" role="alert" className="text-[12px] font-semibold text-danger">
                  {evaluation.paidError}
                </span>
              )}
            </div>

            <div className="flex items-center justify-between rounded-[var(--radius-control)] bg-surface-sub px-3 py-2 text-[13px]">
              <span className="text-muted">المتبقي بالذمة</span>
              <strong id="invRemainingDisplay" className="num font-bold text-warn">
                {formatMoney(evaluation.remaining, currency)}
              </strong>
            </div>

            {/* Customer Credit Limit Bar */}
            <div className="flex flex-col gap-1.5 rounded-[var(--radius-control)] border border-border bg-surface-sub p-3 text-[12px]">
              <div className="flex items-center justify-between">
                <span className="text-muted">الذمة المتوقعة</span>
                <span className="num font-bold text-ink">
                  {formatMoney(evaluation.projectedBalance, currency)} /{' '}
                  {formatMoney(evaluation.creditLimit, currency)}
                </span>
              </div>
              <div className="h-2 overflow-hidden rounded-full bg-border">
                <div
                  className={`h-full transition-all ${
                    evaluation.overLimit ? 'bg-danger' : 'bg-primary'
                  }`}
                  style={{ width: `${creditRatio}%` }}
                />
              </div>
              {evaluation.overLimit && (
                <div className="mt-1 flex flex-col gap-1.5">
                  <span className="font-semibold text-danger">
                    تنبيه: الفاتورة تتجاوز سقف الائتمان المسموح للعميل.
                  </span>
                  {canApproveCreditOverride(userRole) && (
                    <label className="flex cursor-pointer items-center gap-2 font-semibold text-ink">
                      <input
                        id="invOverrideCheck"
                        type="checkbox"
                        checked={overrideApproved}
                        onChange={(e) => setOverrideApproved(e.target.checked)}
                        className="h-4 w-4 accent-[var(--color-primary)]"
                      />
                      <span>اعتماد المالك لتجاوز سقف الائتمان</span>
                    </label>
                  )}
                </div>
              )}
              {showCreditErr && (
                <span id="invCreditErr" role="alert" className="font-semibold text-danger">
                  {evaluation.creditError}
                </span>
              )}
            </div>

            <Button
              id="submitSaleBtn"
              variant="primary"
              disabled={submitting || !evaluation.canSubmit || Boolean(exchangeRateError)}
              onClick={() => void handleSubmit()}
              className="w-full py-2.5 text-[14px]"
            >
              {submitting ? 'جارٍ الترحيل...' : 'ترحيل الفاتورة'}
            </Button>

            <p className="m-0 text-center text-[11px] text-muted">
              حماية فورية ضد الإرسال المكرر والرصيد السالب
            </p>
          </CardContent>
        </Card>
      </div>
    </section>
  );
}
