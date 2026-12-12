import * as React from 'react';
import { useSingleFlight } from '@/lib/singleFlight';
import {
  findStaleCounts,
  rebaseStocktakeDraft,
  type StocktakeDraft,
  type StocktakeDrafts,
} from '@/lib/stocktakeDraft';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { ConfirmDialog } from '@/components/ui/confirm-dialog';
import { AppDialog } from '@/components/ui/dialog';
import { Input } from '@/components/ui/input';
import { parseNormalizedNumber } from '@/lib/digits';
import { formatMoney } from '@/lib/format';
import { useStableIdempotencyKey } from '@/lib/idempotency';
import { canManageCatalog } from '@/lib/rbac';
import {
  validateNewProduct,
  validateStocktakeCounts,
  validateTransfer,
} from '@/lib/validation';
import type { Product, Warehouse, WarehouseId } from '@/types/trade';

function getProductStock(product: Product, warehouseId: WarehouseId): number {
  return product.stockByWarehouse[warehouseId] ?? 0;
}

export interface InventoryStocktakingViewProps {
  products: ReadonlyArray<Product>;
  warehouses: ReadonlyArray<Warehouse>;
  userRole?: string;
  drafts: StocktakeDrafts;
  onAddProduct: (params: {
    idempotencyKey: string;
    name: string;
    sku: string;
    barcode: string;
    priceRaw: string;
    usdPriceRaw: string;
    uom: string;
  }) => Promise<boolean> | boolean;
  onUpdateProduct?: (params: {
    id: string;
    name: string;
    sku: string;
    barcode: string;
    priceRaw: string;
    usdPriceRaw: string;
    uom: string;
    reorderLevel: number;
    rowVersion: string;
  }) => Promise<boolean> | boolean;
  onArchiveProduct?: (productId: string) => Promise<boolean> | boolean;
  onTransfer: (params: {
    fromWh: WarehouseId;
    toWh: WarehouseId;
    productId: string;
    qtyRaw: string;
    idempotencyKey: string;
  }) => Promise<boolean> | boolean;
  onApproveStocktake: (
    warehouseId: WarehouseId,
    counts: Readonly<Record<string, string>>,
    bookVersions: Readonly<Record<string, string>>,
    idempotencyKey: string,
  ) => Promise<boolean> | boolean;
}

export function InventoryStocktakingView({
  products,
  warehouses,
  userRole = 'Owner',
  drafts,
  onAddProduct,
  onUpdateProduct,
  onArchiveProduct,
  onTransfer,
  onApproveStocktake,
}: InventoryStocktakingViewProps) {
  const allowCatalogWrite = canManageCatalog(userRole);
  const [prodModalOpen, setProdModalOpen] = React.useState(false);
  const [editingProduct, setEditingProduct] = React.useState<Product | null>(null);
  const [archiveTarget, setArchiveTarget] = React.useState<Product | null>(null);
  const [transferOpen, setTransferOpen] = React.useState(false);
  const [reviewOpen, setReviewOpen] = React.useState(false);
  const approvingStocktake = React.useRef(false);

  const primaryWhId = warehouses[0]?.id ?? '';
  const secondaryWhId = warehouses[1]?.id ?? primaryWhId;
  const defaultStocktakeWh =
    warehouses.find((w) => w.name.includes('جميلة'))?.id ?? primaryWhId;
  const [stocktakeWhId, setStocktakeWhId] = React.useState<WarehouseId>(defaultStocktakeWh);

  // Add / Edit product form
  const [npName, setNpName] = React.useState('رز بسمتي هندي 10 كغم');
  const [npSku, setNpSku] = React.useState('RIC-10KG');
  const [npBar, setNpBar] = React.useState('6281004000105');
  const [npPrice, setNpPrice] = React.useState('28000');
  const [npUsdPrice, setNpUsdPrice] = React.useState('18.50');
  const [npUom, setNpUom] = React.useState('كيس (10 كغم)');
  const [prodAttempted, setProdAttempted] = React.useState(false);

  // Transfer form
  const [trProd, setTrProd] = React.useState(products[0]?.id ?? '');
  const [trFrom, setTrFrom] = React.useState<WarehouseId>(primaryWhId);
  const [trTo, setTrTo] = React.useState<WarehouseId>(secondaryWhId);
  const [trQty, setTrQty] = React.useState('5');
  const [trAttempted, setTrAttempted] = React.useState(false);

  React.useEffect(() => {
    const first = products[0];
    if (first && !products.some((p) => p.id === trProd)) setTrProd(first.id);
  }, [products, trProd]);

  React.useEffect(() => {
    const first = warehouses[0];
    const second = warehouses[1];
    if (first && !warehouses.some((w) => w.id === trFrom)) setTrFrom(first.id);
    if (second && !warehouses.some((w) => w.id === trTo)) setTrTo(second.id);
  }, [warehouses, trFrom, trTo]);

  React.useEffect(() => {
    if (!warehouses.some((w) => w.id === stocktakeWhId)) {
      setStocktakeWhId(defaultStocktakeWh);
    }
  }, [warehouses, stocktakeWhId, defaultStocktakeWh]);

  // Counts for the selected warehouse. Typed counts survive reloads, warehouse switches and leaving the section.
  const [stocktakeDraft, setStocktakeDraft] = React.useState<StocktakeDraft & { warehouseId: WarehouseId }>(
    { warehouseId: '', counts: {}, edited: {} },
  );
  const { counts: stocktakeCounts, bookVersions } = stocktakeDraft;
  const hasStocktakeSnapshot = stocktakeDraft.warehouseId === stocktakeWhId && bookVersions !== undefined;
  const staleCounts = hasStocktakeSnapshot ? findStaleCounts(stocktakeDraft, products, stocktakeWhId) : [];
  const [stAttempted, setStAttempted] = React.useState(false);

  React.useEffect(() => {
    setStocktakeDraft({
      warehouseId: stocktakeWhId,
      ...rebaseStocktakeDraft(drafts[stocktakeWhId], products, stocktakeWhId),
    });
    setReviewOpen(false);
  }, [products, stocktakeWhId, drafts]);

  const updateDraft = (next: StocktakeDraft) => {
    drafts[stocktakeWhId] = next;
    setStocktakeDraft({ warehouseId: stocktakeWhId, ...next });
  };

  const recountStale = () => {
    const edited = { ...stocktakeDraft.edited };
    for (const p of staleCounts) delete edited[p.id];
    updateDraft(rebaseStocktakeDraft({ ...stocktakeDraft, edited }, products, stocktakeWhId));
  };

  const prodVal = validateNewProduct({
    name: npName,
    sku: npSku,
    barcode: npBar,
    priceRaw: npPrice,
    usdPriceRaw: npUsdPrice,
    excludeProductId: editingProduct?.id,
    catalog: products,
  });
  const showProdErr = Boolean(prodVal.error && prodAttempted);

  // One create per distinct payload until it succeeds, so a retry cannot add a second record.
  const createKey = useStableIdempotencyKey(JSON.stringify([npName, npSku, npBar, npPrice, npUsdPrice, npUom]));
  const saving = useSingleFlight();

  const transferFingerprint = React.useMemo(
    () => JSON.stringify({ trFrom, trTo, trProd, trQty }),
    [trFrom, trTo, trProd, trQty],
  );
  const { getKey: getTransferKey, reset: resetTransferKey } =
    useStableIdempotencyKey(transferFingerprint);

  React.useEffect(() => {
    if (!transferOpen) resetTransferKey();
  }, [transferOpen, resetTransferKey]);

  const openAddProductModal = () => {
    setEditingProduct(null);
    setNpName('رز بسمتي هندي 10 كغم');
    setNpSku('RIC-10KG');
    setNpBar('6281004000105');
    setNpPrice('28000');
    setNpUsdPrice('18.50');
    setNpUom('كيس (10 كغم)');
    setProdAttempted(false);
    setProdModalOpen(true);
  };

  const openEditProductModal = (p: Product) => {
    setEditingProduct(p);
    setNpName(p.name);
    setNpSku(p.sku);
    setNpBar(p.barcode);
    setNpPrice(String(p.iqdPrice));
    setNpUsdPrice(String(p.usdPrice));
    setNpUom(p.uom);
    setProdAttempted(false);
    setProdModalOpen(true);
  };

  const trVal = validateTransfer({
    fromWh: trFrom,
    toWh: trTo,
    productId: trProd,
    qtyRaw: trQty,
    catalog: products,
    validWarehouseIds: new Set(warehouses.map((w) => w.id)),
  });
  const showTrQtyErr = Boolean(trVal.qtyError && (trAttempted || trQty !== '10'));

  const stocktakeFingerprint = React.useMemo(
    () => JSON.stringify({ stocktakeWhId, stocktakeCounts, bookVersions }),
    [stocktakeWhId, stocktakeCounts, bookVersions],
  );
  const { getKey: getStocktakeKey, reset: resetStocktakeKey } =
    useStableIdempotencyKey(stocktakeFingerprint);

  const stEval = validateStocktakeCounts({
    counts: stocktakeCounts,
    catalog: products,
    warehouseId: stocktakeWhId,
  });
  const showStErr = Boolean(
    !stEval.valid &&
      (stAttempted || Object.values(stocktakeCounts).some((v) => Number(v) < 0)),
  );
  const selectedStocktakeWhName =
    warehouses.find((w) => w.id === stocktakeWhId)?.name ?? 'المخزن المحدد';

  return (
    <section
      id="view-inventory"
      aria-label="المخازن والأصناف والجرد والتحويلات"
      className="flex flex-col gap-5"
    >
      <div className="flex flex-wrap items-end justify-between gap-3">
        <div>
          <h1 className="m-0 text-[22px] font-extrabold tracking-[-0.015em] text-ink">
            المخازن والأصناف والجرد والتحويلات
          </h1>
          <p className="m-0 mt-0.5 text-[13px] text-muted">
            دعم الباركود القياسي · تحويل آمن بين المخازن · جرد مخزني بمراجعة واعتماد قبل ترحيل
            الفروقات
          </p>
        </div>
        {allowCatalogWrite && (
          <div className="print-hide flex flex-wrap gap-2">
            <Button onClick={openAddProductModal}>+ إضافة صنف</Button>
            <Button variant="primary" onClick={() => setTransferOpen(true)}>
              + تحويل بين المخازن
            </Button>
          </div>
        )}
      </div>

      {!allowCatalogWrite && (
        <div
          role="note"
          className="rounded-[var(--radius-panel)] border border-border bg-surface-sub px-3.5 py-2.5 text-[12.5px] font-semibold text-muted"
        >
          صلاحية العرض فقط: إدارة الأصناف والتحويلات المخزنية واعتماد الجرد متاحة للمالك ومدير المخزن فقط.
        </div>
      )}

      {/* Product Catalog */}
      <Card>
        <CardHeader>
          <CardTitle>دليل الأصناف والأرصدة (مع الباركود)</CardTitle>
        </CardHeader>
        <div
          className="w-full overflow-x-auto"
          tabIndex={0}
          role="region"
          aria-label="جدول الأصناف والأرصدة"
        >
          <table className="w-full border-collapse text-[13px]">
            <thead>
              <tr>
                <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-right text-[11.5px] font-bold text-muted">
                  رمز الصنف
                </th>
                <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-right text-[11.5px] font-bold text-muted">
                  الباركود
                </th>
                <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-right text-[11.5px] font-bold text-muted">
                  اسم الصنف
                </th>
                <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-right text-[11.5px] font-bold text-muted">
                  التعبئة
                </th>
                {warehouses.map((w) => (
                  <th
                    key={w.id}
                    className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-left text-[11.5px] font-bold text-muted"
                  >
                    رصيد {w.name}
                  </th>
                ))}
                <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-left text-[11.5px] font-bold text-muted">
                  الإجمالي
                </th>
                <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-left text-[11.5px] font-bold text-muted">
                  سعر البيع
                </th>
                <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-right text-[11.5px] font-bold text-muted">
                  الحالة
                </th>
                <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-right text-[11.5px] font-bold text-muted">
                  إجراء
                </th>
              </tr>
            </thead>
            <tbody id="inventoryTableBody">
              {products.map((p) => {
                const whSum = warehouses.reduce((s, w) => s + getProductStock(p, w.id), 0);
                const authoritativeTotal = p.totalStock ?? whSum;
                const reorderThreshold = p.reorderLevel ?? 10;
                const low = authoritativeTotal <= reorderThreshold;
                return (
                  <tr
                    key={p.id}
                    className="border-b border-border last:border-b-0 hover:bg-surface-sub"
                  >
                    <td className="whitespace-nowrap px-3.5 py-2.5 align-middle">
                      <span className="num">{p.sku}</span>
                    </td>
                    <td className="whitespace-nowrap px-3.5 py-2.5 align-middle">
                      <span className="num">{p.barcode || '—'}</span>
                    </td>
                    <td className="whitespace-nowrap px-3.5 py-2.5 align-middle">
                      <strong>{p.name}</strong>
                    </td>
                    <td className="whitespace-nowrap px-3.5 py-2.5 align-middle">{p.uom}</td>
                    {warehouses.map((w) => {
                      const qty = getProductStock(p, w.id);
                      return (
                        <td
                          key={w.id}
                          className="whitespace-nowrap px-3.5 py-2.5 text-left align-middle"
                        >
                          <span className={qty <= 0 ? 'num text-muted' : 'num'}>
                            {qty.toFixed(3)}
                          </span>
                        </td>
                      );
                    })}
                    <td className="whitespace-nowrap px-3.5 py-2.5 text-left align-middle">
                      <span className={low ? 'num font-bold text-danger' : 'num font-bold'}>
                        {authoritativeTotal.toFixed(3)}
                      </span>
                    </td>
                    <td className="whitespace-nowrap px-3.5 py-2.5 text-left align-middle">
                      <span className="num">{formatMoney(p.iqdPrice, 'IQD')}</span>
                    </td>
                    <td className="whitespace-nowrap px-3.5 py-2.5 align-middle">
                      {low ? <Badge tone="danger">دون حد الطلب</Badge> : <Badge tone="ok">متوفر</Badge>}
                    </td>
                    <td className="whitespace-nowrap px-3.5 py-2.5 align-middle">
                      {allowCatalogWrite ? (
                        <div className="flex gap-1.5">
                          {onUpdateProduct && (
                            <Button size="sm" data-edit-prod={p.id} onClick={() => openEditProductModal(p)}>
                              تعديل
                            </Button>
                          )}
                          {onArchiveProduct && (
                            <Button size="sm" data-archive-prod={p.id} onClick={() => setArchiveTarget(p)}>
                              أرشفة
                            </Button>
                          )}
                        </div>
                      ) : (
                        <span className="text-[12px] text-muted">عرض فقط</span>
                      )}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      </Card>

      {/* Stocktaking Count Sheet With Review & Approval (US-14) */}
      <Card>
        <CardHeader>
          <div className="flex flex-wrap items-center gap-3">
            <div>
              <CardTitle>ورقة الجرد المخزني ({selectedStocktakeWhName})</CardTitle>
              <div className="mt-0.5 text-[12px] text-muted">
                أدخل العدّ الفعلي ثم راجع الفروقات — لا يتم تعديل الرصيد إلا بعد اعتماد المالك أو مدير
                المخزن
              </div>
            </div>
            <label htmlFor="stWarehouseSelect" className="sr-only">
              اختر المخزن للجرد
            </label>
            <select
              id="stWarehouseSelect"
              value={stocktakeWhId}
              onChange={(e) => setStocktakeWhId(e.target.value as WarehouseId)}
              className="rounded-[var(--radius-control)] border border-border-strong bg-surface px-2.5 py-1.5 text-[12.5px] font-semibold text-ink"
            >
              {warehouses.map((w) => (
                <option key={w.id} value={w.id}>
                  {w.name}
                </option>
              ))}
            </select>
          </div>
          <Badge id="stocktakeStatusBadge" tone="warn">
            بانتظار المراجعة والاعتماد
          </Badge>
        </CardHeader>
        <CardContent className="flex flex-col gap-3">
          <div
            className="w-full overflow-x-auto"
            tabIndex={0}
            role="region"
            aria-label="جدول ورقة الجرد المخزني"
          >
            <table className="w-full border-collapse text-[13px]">
              <thead>
                <tr>
                  <th className="border-b border-border bg-surface px-3.5 py-2 text-right text-[11.5px] font-bold text-muted">
                    الصنف
                  </th>
                  <th className="border-b border-border bg-surface px-3.5 py-2 text-left text-[11.5px] font-bold text-muted">
                    الرصيد الدفتري
                  </th>
                  <th className="border-b border-border bg-surface px-3.5 py-2 text-right text-[11.5px] font-bold text-muted">
                    العدّ الفعلي
                  </th>
                  <th className="border-b border-border bg-surface px-3.5 py-2 text-left text-[11.5px] font-bold text-muted">
                    الفرق (الفعلي - الدفتري)
                  </th>
                </tr>
              </thead>
              <tbody>
                {products.map((p, idx) => {
                  const bookQty = getProductStock(p, stocktakeWhId);
                  const rawCount = stocktakeCounts[p.id] ?? String(bookQty);
                  const variance = stEval.valid ? (stEval.variances[p.id] ?? 0) : 0;
                  const inputId =
                    idx === 0 ? 'stCountOil' : idx === 1 ? 'stCountTea' : `stCount-${p.id}`;
                  return (
                    <tr key={p.id} className="border-b border-border last:border-b-0">
                      <td className="px-3.5 py-2.5">
                        <strong>{p.name}</strong>
                      </td>
                      <td className="px-3.5 py-2.5 text-left">
                        <span className="num">{bookQty}</span>
                      </td>
                      <td className="px-3.5 py-2.5">
                        <label htmlFor={inputId} className="sr-only">
                          العد الفعلي لـ {p.name}
                        </label>
                        <Input
                          id={inputId}
                          data-stocktake-prod={p.id}
                          dir="ltr"
                          type="text"
                          inputMode="numeric"
                          disabled={!allowCatalogWrite || !hasStocktakeSnapshot}
                          value={rawCount}
                          onChange={(e) => {
                            const value = e.target.value;
                            updateDraft({
                              counts: { ...stocktakeCounts, [p.id]: value },
                              bookVersions,
                              edited: { ...stocktakeDraft.edited, [p.id]: true },
                            });
                          }}
                          aria-invalid={showStErr && parseNormalizedNumber(rawCount) < 0}
                          aria-describedby={showStErr ? 'stErr' : undefined}
                          className="w-[96px] py-1.5 text-center"
                        />
                      </td>
                      <td className="px-3.5 py-2.5 text-left">
                        <span className="num font-bold">
                          {variance > 0 ? `+${variance}` : String(variance)}
                        </span>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
          {showStErr && (
            <span id="stErr" role="alert" className="text-[12px] font-semibold text-danger">
              {stEval.error}
            </span>
          )}
          {staleCounts.length > 0 && (
            <div
              id="stConflict"
              role="alert"
              className="flex flex-wrap items-center justify-between gap-2 rounded-[var(--radius-control)] border border-warn bg-warn-soft px-3.5 py-2.5 text-[12.5px] font-semibold text-warn"
            >
              <span>
                تغيّر الرصيد الدفتري بعد إدخال العد لهذه الأصناف: {staleCounts.map((p) => p.name).join('، ')}. أعد
                عدّها قبل المراجعة.
              </span>
              <Button id="stRecountBtn" size="sm" onClick={recountStale}>
                إلغاء العد القديم وإعادة العد
              </Button>
            </div>
          )}
          <div className="flex justify-end">
            <Button
              id="reviewStocktakeBtn"
              variant="primary"
              disabled={!allowCatalogWrite || !hasStocktakeSnapshot}
              onClick={() => {
                setStAttempted(true);
                if (!stEval.valid || staleCounts.length > 0) return;
                setReviewOpen(true);
              }}
            >
              مراجعة واعتماد فروقات الجرد
            </Button>
          </div>
        </CardContent>
      </Card>

      {/* Stocktake Review & Approval Modal */}
      <AppDialog
        open={reviewOpen}
        onOpenChange={setReviewOpen}
        title="مراجعة واعتماد فروقات الجرد المخزني"
        mode="modal"
        widthClassName="max-w-[480px]"
        contentId="stocktakeApproveModal"
        footer={
          <>
            <Button onClick={() => setReviewOpen(false)}>تراجع للتعديل</Button>
            <Button
              id="confirmStocktakeApproveBtn"
              variant="primary"
              disabled={!stEval.hasVariances || !allowCatalogWrite || !hasStocktakeSnapshot}
              onClick={async () => {
                if (!hasStocktakeSnapshot || !bookVersions || approvingStocktake.current) return;
                approvingStocktake.current = true;
                try {
                  const key = getStocktakeKey();
                  if (await onApproveStocktake(stocktakeWhId, stocktakeCounts, bookVersions, key)) {
                    resetStocktakeKey();
                    // Posted counts are no longer unsaved; the next reload replaces them.
                    delete drafts[stocktakeWhId];
                    setStocktakeDraft((prev) => ({ ...prev, edited: {} }));
                    setReviewOpen(false);
                  }
                } finally {
                  approvingStocktake.current = false;
                }
              }}
            >
              اعتماد وترحيل التسويات
            </Button>
          </>
        }
      >
        <p className="m-0 text-[12.5px] text-muted">
          يرجى مراجعة الفروقات التالية قبل الترحيل النهائي لتسويات المخزون (يتطلب صلاحية المالك أو
          مدير المخزن):
        </p>
        <div
          id="stSummaryText"
          role="status"
          className={
            stEval.hasVariances
              ? 'rounded-[var(--radius-panel)] border border-warn bg-warn-soft px-3.5 py-3 text-[13px] font-semibold text-warn'
              : 'rounded-[var(--radius-panel)] border border-ok bg-ok-soft px-3.5 py-3 text-[13px] font-semibold text-ok'
          }
        >
          {stEval.hasVariances
            ? `فروقات ${selectedStocktakeWhName}: ${products
                .filter((p) => (stEval.variances[p.id] ?? 0) !== 0)
                .map((p) => {
                  const v = stEval.variances[p.id] ?? 0;
                  return `${p.name} (${v > 0 ? `+${v}` : v})`;
                })
                .join(' · ')}. لن يتم ترحيل أي تسوية إلا بعد الضغط على اعتماد.`
            : `لا توجد فروقات في ${selectedStocktakeWhName} — الأرصدة الدفترية والفعلية متطابقة 100% ولا يلزم ترحيل تسوية.`}
        </div>
      </AppDialog>

      {/* Inter-Warehouse Transfer Modal (BUG-002 + BUG-011) */}
      <AppDialog
        open={transferOpen}
        onOpenChange={setTransferOpen}
        title="تحويل بضاعة بين المخازن"
        mode="modal"
        widthClassName="max-w-[460px]"
        contentId="transferModal"
        footer={
          <>
            <span className="text-[11.5px] text-muted">متوسط التكلفة يبقى ثابتاً عند النقل</span>
            <div className="flex gap-2">
              <Button onClick={() => setTransferOpen(false)}>إلغاء</Button>
              <Button
                variant="primary"
                onClick={async () => {
                  setTrAttempted(true);
                  if (!trVal.valid) return;
                  const key = getTransferKey();
                  if (
                    await onTransfer({
                      fromWh: trFrom,
                      toWh: trTo,
                      productId: trProd,
                      qtyRaw: trQty,
                      idempotencyKey: key,
                    })
                  ) {
                    resetTransferKey();
                    setTrAttempted(false);
                    setTransferOpen(false);
                  }
                }}
              >
                تأكيد التحويل
              </Button>
            </div>
          </>
        }
      >
        <div className="flex flex-col gap-1">
          <label htmlFor="trProd" className="text-[12.5px] font-semibold text-ink-2">
            الصنف
          </label>
          <select
            id="trProd"
            value={trProd}
            onChange={(e) => setTrProd(e.target.value)}
            className="w-full rounded-[var(--radius-control)] border border-border-strong bg-surface px-2.5 py-2 text-[13px] text-ink"
          >
            {products.map((p) => (
              <option key={p.id} value={p.id}>
                {p.name}
              </option>
            ))}
          </select>
        </div>
        <div className="grid grid-cols-1 gap-2.5 sm:grid-cols-2">
          <div className="flex flex-col gap-1">
            <label htmlFor="trFrom" className="text-[12.5px] font-semibold text-ink-2">
              من مخزن
            </label>
            <select
              id="trFrom"
              value={trFrom}
              onChange={(e) => setTrFrom(e.target.value as WarehouseId)}
              className="w-full rounded-[var(--radius-control)] border border-border-strong bg-surface px-2.5 py-2 text-[13px] text-ink"
            >
              {warehouses.map((w) => {
                const prod = products.find((p) => p.id === trProd);
                const avail = prod ? getProductStock(prod, w.id) : 0;
                return (
                  <option key={w.id} value={w.id}>
                    {w.name} (متوفر: {avail})
                  </option>
                );
              })}
            </select>
          </div>
          <div className="flex flex-col gap-1">
            <label htmlFor="trTo" className="text-[12.5px] font-semibold text-ink-2">
              إلى مخزن
            </label>
            <select
              id="trTo"
              value={trTo}
              onChange={(e) => setTrTo(e.target.value as WarehouseId)}
              aria-invalid={trVal.sameWarehouse}
              aria-describedby={trVal.sameWarehouse ? 'trErr' : undefined}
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
        {trVal.sameWarehouse && (
          <span id="trErr" role="alert" className="text-[12px] font-semibold text-danger">
            لا يمكن اختيار نفس المخزن كمصدر ووجهة للتحويل.
          </span>
        )}
        <div className="flex flex-col gap-1">
          <label htmlFor="trQty" className="text-[12.5px] font-semibold text-ink-2">
            الكمية المراد نقلها
          </label>
          <Input
            id="trQty"
            dir="ltr"
            type="text"
            inputMode="numeric"
            value={trQty}
            onChange={(e) => setTrQty(e.target.value)}
            aria-invalid={showTrQtyErr}
            aria-describedby={showTrQtyErr ? 'trQtyErr' : undefined}
          />
          {showTrQtyErr && (
            <span id="trQtyErr" role="alert" className="text-[12px] font-semibold text-danger">
              {trVal.qtyError}
            </span>
          )}
        </div>
      </AppDialog>

      {/* Add / Edit Product Modal (BUG-009 + US-04 RowVersion) */}
      <AppDialog
        open={prodModalOpen}
        onOpenChange={(open) => {
          setProdModalOpen(open);
          if (!open) setEditingProduct(null);
        }}
        title={editingProduct ? `تعديل الصنف — ${editingProduct.name}` : 'إضافة صنف جديد'}
        mode="modal"
        widthClassName="max-w-[460px]"
        contentId="productModal"
        footer={
          <>
            <Button onClick={() => setProdModalOpen(false)}>إلغاء</Button>
            <Button
              id="saveProductBtn"
              variant="primary"
              disabled={saving.busy}
              onClick={() =>
                void saving.run(async () => {
                  setProdAttempted(true);
                  if (prodVal.error) return;
                  const ok =
                    editingProduct && onUpdateProduct
                      ? await onUpdateProduct({
                          id: editingProduct.id,
                          name: npName,
                          sku: npSku,
                          barcode: npBar,
                          priceRaw: npPrice,
                          usdPriceRaw: npUsdPrice,
                          uom: npUom,
                          reorderLevel: editingProduct.reorderLevel ?? 10,
                          rowVersion: editingProduct.rowVersion ?? '',
                        })
                      : await onAddProduct({
                          name: npName,
                          sku: npSku,
                          barcode: npBar,
                          priceRaw: npPrice,
                          usdPriceRaw: npUsdPrice,
                          uom: npUom, idempotencyKey: createKey.getKey() });
                  if (ok) {
                    createKey.reset();
                    setProdAttempted(false);
                    setEditingProduct(null);
                    setProdModalOpen(false);
                  }
                })
              }
            >
              {editingProduct ? 'حفظ التعديلات' : 'حفظ الصنف'}
            </Button>
          </>
        }
      >
        <div className="flex flex-col gap-1">
          <label htmlFor="npName" className="text-[12.5px] font-semibold text-ink-2">
            اسم الصنف
          </label>
          <Input
            id="npName"
            value={npName}
            onChange={(e) => setNpName(e.target.value)}
            aria-invalid={showProdErr && prodVal.field === 'name'}
            aria-describedby={showProdErr ? 'npErr' : undefined}
          />
        </div>
        <div className="grid grid-cols-1 gap-2.5 sm:grid-cols-2">
          <div className="flex flex-col gap-1">
            <label htmlFor="npSku" className="text-[12.5px] font-semibold text-ink-2">
              رمز الصنف (SKU)
            </label>
            <Input
              id="npSku"
              dir="ltr"
              value={npSku}
              onChange={(e) => setNpSku(e.target.value)}
              aria-invalid={showProdErr && prodVal.field === 'sku'}
              aria-describedby={showProdErr ? 'npErr' : undefined}
            />
          </div>
          <div className="flex flex-col gap-1">
            <label htmlFor="npBar" className="text-[12.5px] font-semibold text-ink-2">
              الباركود (اختياري)
            </label>
            <Input
              id="npBar"
              dir="ltr"
              value={npBar}
              onChange={(e) => setNpBar(e.target.value)}
              aria-invalid={showProdErr && prodVal.field === 'barcode'}
              aria-describedby={showProdErr ? 'npErr' : undefined}
            />
          </div>
        </div>
        <div className="grid grid-cols-1 gap-2.5 sm:grid-cols-2">
          <div className="flex flex-col gap-1">
            <label htmlFor="npPrice" className="text-[12.5px] font-semibold text-ink-2">
              سعر البيع (د.ع)
            </label>
            <Input
              id="npPrice"
              dir="ltr"
              type="text"
              inputMode="numeric"
              value={npPrice}
              onChange={(e) => setNpPrice(e.target.value)}
              aria-invalid={showProdErr && prodVal.field === 'price'}
              aria-describedby={showProdErr ? 'npErr' : undefined}
            />
          </div>
          <div className="flex flex-col gap-1">
            <label htmlFor="npUsdPrice" className="text-[12.5px] font-semibold text-ink-2">
              سعر البيع ($)
            </label>
            <Input
              id="npUsdPrice"
              dir="ltr"
              type="text"
              inputMode="decimal"
              value={npUsdPrice}
              onChange={(e) => setNpUsdPrice(e.target.value)}
              aria-invalid={showProdErr && prodVal.field === 'usdPrice'}
              aria-describedby={showProdErr ? 'npErr' : undefined}
            />
          </div>
        </div>
        <div className="flex flex-col gap-1">
          <label htmlFor="npUom" className="text-[12.5px] font-semibold text-ink-2">
            وحدة التعبئة
          </label>
          <Input id="npUom" value={npUom} onChange={(e) => setNpUom(e.target.value)} />
        </div>
        {showProdErr && (
          <span id="npErr" role="alert" className="text-[12px] font-semibold text-danger">
            {prodVal.error}
          </span>
        )}
      </AppDialog>

      <ConfirmDialog
        open={Boolean(archiveTarget)}
        onOpenChange={(open) => {
          if (!open) setArchiveTarget(null);
        }}
        title={archiveTarget ? `أرشفة الصنف «${archiveTarget.name}»` : 'أرشفة صنف'}
        body="سيتم إخفاء الصنف من الدليل النشط والعمليات الجديدة مع الاحتفاظ الكامل بجميع الفواتير وحركات المخزون السابقة."
        onConfirm={async () => {
          if (archiveTarget && onArchiveProduct) {
            await onArchiveProduct(archiveTarget.id);
          }
        }}
      />
    </section>
  );
}
