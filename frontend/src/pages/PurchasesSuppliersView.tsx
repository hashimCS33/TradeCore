import * as React from 'react';
import { useSingleFlight } from '@/lib/singleFlight';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, CardHeader, CardTitle } from '@/components/ui/card';
import { ConfirmDialog } from '@/components/ui/confirm-dialog';
import { AppDialog } from '@/components/ui/dialog';
import { Input } from '@/components/ui/input';
import { formatMoney } from '@/lib/format';
import { StableIdempotencyKeyStore, useStableIdempotencyKey } from '@/lib/idempotency';
import {
  canArchiveParty,
  canManagePurchases,
  canRecordSupplierPayment,
  canVoidOrReturnPurchase,
} from '@/lib/rbac';
import type { PaginationMeta } from '@/lib/tradeApi';
import { evaluateReturnedLines, validateNewSupplier, validateSupplierPayment } from '@/lib/validation';
import type {
  Currency,
  Product,
  PurchaseInvoiceRecord,
  Supplier,
} from '@/types/trade';

export interface PurchasesSuppliersViewProps {
  purchases: ReadonlyArray<PurchaseInvoiceRecord>;
  suppliers: ReadonlyArray<Supplier>;
  products: ReadonlyArray<Product>;
  pagination?: PaginationMeta;
  onPageChange?: (page: number) => void;
  userRole?: string;
  onOpenNewPurchase: () => void;
  onPurchaseAction: (
    purchaseId: string,
    action: 'void' | 'credit_note',
    idempotencyKey: string,
    confirmedCreditNoteAmount?: number,
    returnedLines?: Array<{ productId: string; returnedQuantity: number }>,
  ) => Promise<boolean> | boolean;
  onSubmitSupplierPayment: (params: {
    supplierId: string;
    currency: Currency;
    amountRaw: string;
    idempotencyKey: string;
  }) => Promise<boolean> | boolean;
  onAddSupplier: (params: {
    idempotencyKey: string; name: string; contact: string }) => Promise<boolean> | boolean;
  onUpdateSupplier?: (params: { id: string; name: string; contact: string }) => Promise<boolean> | boolean;
  onArchiveSupplier?: (supplierId: string) => Promise<boolean> | boolean;
}

export function PurchasesSuppliersView({
  purchases,
  suppliers,
  products,
  pagination,
  onPageChange,
  userRole = 'Owner',
  onOpenNewPurchase,
  onPurchaseAction,
  onSubmitSupplierPayment,
  onAddSupplier,
  onUpdateSupplier,
  onArchiveSupplier,
}: PurchasesSuppliersViewProps) {
  const allowManagePurchases = canManagePurchases(userRole);
  const allowVoidOrReturn = canVoidOrReturnPurchase(userRole);
  const allowSupplierPayment = canRecordSupplierPayment(userRole);
  const allowArchiveSupplier = canArchiveParty(userRole);
  const [supPayOpen, setSupPayOpen] = React.useState(false);
  const [supPaySubmitting, setSupPaySubmitting] = React.useState(false);
  const supPayInFlightRef = React.useRef(false);
  const [addSupOpen, setAddSupOpen] = React.useState(false);
  const [editingSupplier, setEditingSupplier] = React.useState<Supplier | null>(null);
  const [archiveSupplierTarget, setArchiveSupplierTarget] = React.useState<Supplier | null>(null);
  const [confirmAction, setConfirmAction] = React.useState<{
    id: string;
    title: string;
    body: string;
  } | null>(null);
  const [creditNote, setCreditNote] = React.useState<{
    purchase: PurchaseInvoiceRecord;
    title: string;
    body: string;
  } | null>(null);
  const [returnQtys, setReturnQtys] = React.useState<Record<string, string>>({});
  const returning = useSingleFlight();

  const openCreditNote = (purchase: PurchaseInvoiceRecord, title: string, body: string) => {
    setReturnQtys({});
    setCreditNote({ purchase, title, body });
  };

  const returnLines = creditNote?.purchase.lines ?? [];
  const productById = new Map(products.map((p) => [p.id, p]));
  const availableByProduct = Object.fromEntries(
    returnLines.map((l) => [
      l.productId,
      productById.get(l.productId)?.stockByWarehouse[creditNote!.purchase.warehouseId] ?? 0,
    ]),
  );
  const returnEval = evaluateReturnedLines({ lines: returnLines, rawQtys: returnQtys, available: availableByProduct });

  const submitCreditNote = () =>
    returning.run(async () => {
      if (!creditNote || returnEval.error) return;
      const { id, total } = creditNote.purchase;
      const key = actionKeyStoreRef.current!.getKey(
        `purchase:credit_note:${id}:${JSON.stringify(returnEval.returnedLines)}`,
      );
      if (await onPurchaseAction(id, 'credit_note', key, total, returnEval.returnedLines)) {
        actionKeyStoreRef.current!.reset();
        setCreditNote(null);
      }
    });

  const actionKeyStoreRef = React.useRef<StableIdempotencyKeyStore | null>(null);
  if (!actionKeyStoreRef.current) {
    actionKeyStoreRef.current = new StableIdempotencyKeyStore();
  }

  const [paySupId, setPaySupId] = React.useState(suppliers[0]?.id ?? '');
  const [payCurr, setPayCurr] = React.useState<Currency>('IQD');
  const [payAmt, setPayAmt] = React.useState('500000');
  const [payAttempted, setPayAttempted] = React.useState(false);

  React.useEffect(() => {
    const first = suppliers[0];
    if (first && !suppliers.some((s) => s.id === paySupId)) {
      setPaySupId(first.id);
    }
  }, [suppliers, paySupId]);

  const [newSupName, setNewSupName] = React.useState('شركة النهرين للاستيراد');
  const [newSupContact, setNewSupContact] = React.useState('البصرة · 0770-000-0000');
  const [supAttempted, setSupAttempted] = React.useState(false);

  const supPayErr = validateSupplierPayment(payAmt, payCurr);
  const showSupPayErr = Boolean(supPayErr && (payAttempted || payAmt !== '500000'));
  const newSupErr = validateNewSupplier(newSupName);
  const showNewSupErr = Boolean(newSupErr && supAttempted);

  // One create per distinct payload until it succeeds, so a retry cannot add a second record.
  const createKey = useStableIdempotencyKey(JSON.stringify([newSupName, newSupContact]));
  const saving = useSingleFlight();

  const supPayFingerprint = React.useMemo(
    () => JSON.stringify({ paySupId, payCurr, payAmt }),
    [paySupId, payCurr, payAmt],
  );
  const { getKey: getSupPayKey, reset: resetSupPayKey } =
    useStableIdempotencyKey(supPayFingerprint);

  React.useEffect(() => {
    if (!supPayOpen) resetSupPayKey();
  }, [supPayOpen, resetSupPayKey]);

  const openAddSupplierModal = () => {
    setEditingSupplier(null);
    setNewSupName('شركة النهرين للاستيراد');
    setNewSupContact('البصرة · 0770-000-0000');
    setSupAttempted(false);
    setAddSupOpen(true);
  };

  const openEditSupplierModal = (s: Supplier) => {
    setEditingSupplier(s);
    setNewSupName(s.name);
    setNewSupContact(s.contact);
    setSupAttempted(false);
    setAddSupOpen(true);
  };

  return (
    <section id="view-purchases" aria-label="المشتريات والموردون" className="flex flex-col gap-5">
      <div className="flex flex-wrap items-end justify-between gap-3">
        <div>
          <h1 className="m-0 text-[22px] font-extrabold tracking-[-0.015em] text-ink">
            فواتير الشراء وذمم الموردين
          </h1>
          <p className="m-0 mt-0.5 text-[13px] text-muted">
            تحديث تلقائي لمتوسط التكلفة المرجح عند الاستلام · تفريق واضح بين إلغاء الفاتورة ومرتجع
            المشتريات بعد البيع
          </p>
        </div>
        <div className="print-hide flex flex-wrap gap-2">
          {allowManagePurchases && <Button onClick={openAddSupplierModal}>+ إضافة مورد</Button>}
          {allowSupplierPayment && <Button onClick={() => setSupPayOpen(true)}>+ دفعة لمورد</Button>}
          {allowManagePurchases && (
            <Button variant="primary" onClick={onOpenNewPurchase}>
              + فاتورة شراء
            </Button>
          )}
        </div>
      </div>

      {!allowManagePurchases && (
        <div
          role="note"
          className="rounded-[var(--radius-panel)] border border-border bg-surface-sub px-3.5 py-2.5 text-[12.5px] font-semibold text-muted"
        >
          صلاحية العرض فقط: إنشاء فواتير الشراء وإدارة الموردين متاح للمالك ومدير المخزن، بينما الإلغاء وصرف الموردين للمالك فقط.
        </div>
      )}

      <Card>
        <div
          className="w-full overflow-x-auto"
          tabIndex={0}
          role="region"
          aria-label="جدول فواتير الشراء وذمم الموردين"
        >
          <table className="w-full border-collapse text-[13px]">
            <thead>
              <tr>
                <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-right text-[11.5px] font-bold text-muted">
                  رقم الشراء
                </th>
                <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-right text-[11.5px] font-bold text-muted">
                  المورد
                </th>
                <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-right text-[11.5px] font-bold text-muted">
                  المخزن
                </th>
                <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-right text-[11.5px] font-bold text-muted">
                  العملة
                </th>
                <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-left text-[11.5px] font-bold text-muted">
                  الإجمالي
                </th>
                <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-left text-[11.5px] font-bold text-muted">
                  المتبقي للمورد
                </th>
                <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-right text-[11.5px] font-bold text-muted">
                  حالة البضاعة
                </th>
                <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-right text-[11.5px] font-bold text-muted">
                  إجراء
                </th>
              </tr>
            </thead>
            <tbody id="purchaseTableBody">
              {purchases.map((pur) => (
                <tr
                  key={pur.id}
                  className="border-b border-border last:border-b-0 hover:bg-surface-sub"
                >
                  <td className="whitespace-nowrap px-3.5 py-2.5 align-middle">
                    <span className="num font-bold">{pur.invoiceNumber ?? pur.id}</span>{' '}
                    <Badge tone="iqd">{pur.itemCount} أصناف</Badge>
                  </td>
                  <td className="whitespace-nowrap px-3.5 py-2.5 align-middle">{pur.supplierName}</td>
                  <td className="whitespace-nowrap px-3.5 py-2.5 align-middle">{pur.warehouseName}</td>
                  <td className="whitespace-nowrap px-3.5 py-2.5 align-middle">
                    <Badge tone={pur.currency === 'USD' ? 'usd' : 'iqd'}>
                      {pur.currency === 'USD' ? 'USD' : 'د.ع'}
                    </Badge>
                  </td>
                  <td className="whitespace-nowrap px-3.5 py-2.5 text-left align-middle">
                    <span className="num">{formatMoney(pur.total, pur.currency)}</span>
                  </td>
                  <td className="whitespace-nowrap px-3.5 py-2.5 text-left align-middle">
                    <span className={pur.remaining > 0 ? 'num font-bold text-warn' : 'num'}>
                      {formatMoney(pur.remaining, pur.currency)}
                    </span>
                  </td>
                  <td className="whitespace-nowrap px-3.5 py-2.5 align-middle">
                    {pur.status === 'unallocated' && <Badge tone="ok">لم يُبع منها بعد</Badge>}
                    {pur.status === 'partially_sold' && <Badge tone="warn">تم بيع جزء منها</Badge>}
                    {pur.status === 'voided' && <Badge tone="danger">ملغاة</Badge>}
                    {pur.status === 'credit_note' && <Badge tone="iqd">إشعار دائن مُصدر</Badge>}
                  </td>
                  <td className="whitespace-nowrap px-3.5 py-2.5 align-middle">
                    {pur.status === 'unallocated' ? (
                      allowVoidOrReturn ? (
                        <div className="flex flex-wrap gap-1.5">
                          {pur.paid === 0 && (
                            <Button
                              size="sm"
                              onClick={() =>
                                setConfirmAction({
                                  id: pur.id,
                                  title: `إلغاء فاتورة الشراء ${pur.invoiceNumber ?? pur.id}`,
                                  body: 'سيتم عكس الكميات المستلمة بالكامل واستعادة متوسط التكلفة السابق بدقة وإلغاء ذمة الفاتورة غير المسددة.',
                                })
                              }
                            >
                              إلغاء الفاتورة
                            </Button>
                          )}
                          <Button
                            size="sm"
                            onClick={() =>
                              openCreditNote(
                                pur,
                                `إشعار دائن مؤكد لـ ${pur.invoiceNumber ?? pur.id}`,
                                `تأكيد إصدار إشعار دائن من المورد بكامل مبلغ الفاتورة (${formatMoney(pur.total, pur.currency)}) مع الاحتفاظ بالرصيد الدائن للمورد عند وجود دفعات سابقة.`,
                              )
                            }
                          >
                            مرتجع / إشعار دائن
                          </Button>
                        </div>
                      ) : (
                        <span className="text-[12px] text-muted">للمالك فقط</span>
                      )
                    ) : pur.status === 'partially_sold' ? (
                      allowVoidOrReturn ? (
                        <Button
                          size="sm"
                          onClick={() =>
                            openCreditNote(
                              pur,
                              `مرتجع مشتريات / إشعار دائن لـ ${pur.invoiceNumber ?? pur.id}`,
                              `تم بيع جزء من هذه الشحنة سابقاً، لذا لا يمكن إلغاء الفاتورة مباشرة. تأكيد إصدار إشعار دائن من المورد بكامل مبلغ الفاتورة (${formatMoney(pur.total, pur.currency)}).`,
                            )
                          }
                        >
                          مرتجع / إشعار دائن
                        </Button>
                      ) : (
                        <span className="text-[12px] text-muted">للمالك فقط</span>
                      )
                    ) : (
                      <span className="text-[12px] text-muted">تمت التسوية</span>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        {pagination && onPageChange && (
          <div className="flex flex-wrap items-center justify-between gap-2 border-t border-border px-4 py-2.5 text-[12.5px] text-muted">
            <span className="num">
              صفحة {pagination.page} من {pagination.totalPages} (إجمالي {pagination.totalCount} فاتورة شراء)
            </span>
            <div className="flex gap-1.5">
              <Button
                size="sm"
                disabled={pagination.page <= 1}
                onClick={() => onPageChange(pagination.page - 1)}
              >
                السابق
              </Button>
              <Button
                size="sm"
                disabled={pagination.page >= pagination.totalPages}
                onClick={() => onPageChange(pagination.page + 1)}
              >
                التالي
              </Button>
            </div>
          </div>
        )}
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>دليل الموردين والأرصدة المستحقة</CardTitle>
        </CardHeader>
        <div
          className="w-full overflow-x-auto"
          tabIndex={0}
          role="region"
          aria-label="جدول دليل الموردين"
        >
          <table className="w-full border-collapse text-[13px]">
            <thead>
              <tr>
                <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-right text-[11.5px] font-bold text-muted">
                  المورد
                </th>
                <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-right text-[11.5px] font-bold text-muted">
                  التواصل
                </th>
                <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-left text-[11.5px] font-bold text-muted">
                  المستحق (د.ع)
                </th>
                <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-left text-[11.5px] font-bold text-muted">
                  المستحق (USD)
                </th>
                <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-right text-[11.5px] font-bold text-muted">
                  إجراء
                </th>
              </tr>
            </thead>
            <tbody>
              {suppliers.map((s) => (
                <tr key={s.id} className="border-b border-border last:border-b-0 hover:bg-surface-sub">
                  <td className="whitespace-nowrap px-3.5 py-2.5 font-semibold text-ink">{s.name}</td>
                  <td className="whitespace-nowrap px-3.5 py-2.5 text-muted">{s.contact || '—'}</td>
                  <td className="num whitespace-nowrap px-3.5 py-2.5 text-left">
                    {formatMoney(s.iqdPayable, 'IQD')}
                  </td>
                  <td className="num whitespace-nowrap px-3.5 py-2.5 text-left">
                    {formatMoney(s.usdPayable, 'USD')}
                  </td>
                  <td className="whitespace-nowrap px-3.5 py-2.5">
                    <div className="flex gap-1.5">
                      {allowManagePurchases && onUpdateSupplier && (
                        <Button size="sm" data-edit-sup={s.id} onClick={() => openEditSupplierModal(s)}>
                          تعديل
                        </Button>
                      )}
                      {allowArchiveSupplier && onArchiveSupplier && (
                        <Button size="sm" data-archive-sup={s.id} onClick={() => setArchiveSupplierTarget(s)}>
                          أرشفة
                        </Button>
                      )}
                      {!allowManagePurchases && !allowArchiveSupplier && (
                        <span className="text-[12px] text-muted">عرض فقط</span>
                      )}
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </Card>

      {/* Supplier Payment Modal */}
      <AppDialog
        open={supPayOpen}
        onOpenChange={setSupPayOpen}
        title="تسجيل سند صرف لمورد"
        mode="modal"
        widthClassName="max-w-[440px]"
        contentId="supplierPayModal"
        footer={
          <>
            <span className="text-[11.5px] text-muted">حماية تلقائية من تكرار السند</span>
            <div className="flex gap-2">
              <Button onClick={() => setSupPayOpen(false)}>إلغاء</Button>
              <Button
                variant="primary"
                disabled={supPaySubmitting}
                onClick={async () => {
                  setPayAttempted(true);
                  if (supPayErr || supPaySubmitting || supPayInFlightRef.current) return;
                  supPayInFlightRef.current = true;
                  setSupPaySubmitting(true);
                  try {
                    const key = getSupPayKey();
                    if (
                      await onSubmitSupplierPayment({
                        supplierId: paySupId,
                        currency: payCurr,
                        amountRaw: payAmt,
                        idempotencyKey: key,
                      })
                    ) {
                      resetSupPayKey();
                      setPayAttempted(false);
                      setSupPayOpen(false);
                    }
                  } finally {
                    supPayInFlightRef.current = false;
                    setSupPaySubmitting(false);
                  }
                }}
              >
                {supPaySubmitting ? 'جارٍ الحفظ...' : 'حفظ الدفعة'}
              </Button>
            </div>
          </>
        }
      >
        <div className="flex flex-col gap-1">
          <label htmlFor="supPayParty" className="text-[12.5px] font-semibold text-ink-2">
            المورد
          </label>
          <select
            id="supPayParty"
            value={paySupId}
            onChange={(e) => setPaySupId(e.target.value)}
            className="w-full rounded-[var(--radius-control)] border border-border-strong bg-surface px-2.5 py-2 text-[13px] text-ink"
          >
            {suppliers.map((s) => (
              <option key={s.id} value={s.id}>
                {s.name} ({formatMoney(s.iqdPayable, 'IQD')} · {formatMoney(s.usdPayable, 'USD')})
              </option>
            ))}
          </select>
        </div>
        <div className="grid grid-cols-1 gap-2.5 sm:grid-cols-2">
          <div className="flex flex-col gap-1">
            <label htmlFor="supPayCurr" className="text-[12.5px] font-semibold text-ink-2">
              العملة
            </label>
            <select
              id="supPayCurr"
              value={payCurr}
              onChange={(e) => setPayCurr(e.target.value as Currency)}
              className="w-full rounded-[var(--radius-control)] border border-border-strong bg-surface px-2.5 py-2 text-[13px] text-ink"
            >
              <option value="IQD">دينار عراقي (د.ع)</option>
              <option value="USD">دولار أمريكي ($)</option>
            </select>
          </div>
          <div className="flex flex-col gap-1">
            <label htmlFor="supPayAmt" className="text-[12.5px] font-semibold text-ink-2">
              المبلغ المدفوع
            </label>
            <Input
              id="supPayAmt"
              dir="ltr"
              type="text"
              inputMode={payCurr === 'USD' ? 'decimal' : 'numeric'}
              value={payAmt}
              onChange={(e) => setPayAmt(e.target.value)}
              aria-invalid={showSupPayErr}
              aria-describedby={showSupPayErr ? 'supPayErr' : undefined}
            />
            {showSupPayErr && (
              <span id="supPayErr" role="alert" className="text-[12px] font-semibold text-danger">
                {supPayErr}
              </span>
            )}
          </div>
        </div>
      </AppDialog>

      {/* Add / Edit Supplier Modal (BUG-009) */}
      <AppDialog
        open={addSupOpen}
        onOpenChange={(open) => {
          setAddSupOpen(open);
          if (!open) setEditingSupplier(null);
        }}
        title={editingSupplier ? `تعديل المورد — ${editingSupplier.name}` : 'إضافة مورد جديد'}
        mode="modal"
        widthClassName="max-w-[420px]"
        contentId="supplierModal"
        footer={
          <>
            <Button onClick={() => setAddSupOpen(false)}>إلغاء</Button>
            <Button
              id="saveSupplierBtn"
              variant="primary"
              disabled={saving.busy}
              onClick={() =>
                void saving.run(async () => {
                  setSupAttempted(true);
                  if (newSupErr) return;
                  const ok =
                    editingSupplier && onUpdateSupplier
                      ? await onUpdateSupplier({
                          id: editingSupplier.id,
                          name: newSupName,
                          contact: newSupContact,
                        })
                      : await onAddSupplier({ name: newSupName, contact: newSupContact, idempotencyKey: createKey.getKey() });
                  if (ok) {
                    createKey.reset();
                    setSupAttempted(false);
                    setEditingSupplier(null);
                    setAddSupOpen(false);
                  }
                })
              }
            >
              {editingSupplier ? 'حفظ التعديلات' : 'حفظ المورد'}
            </Button>
          </>
        }
      >
        <div className="flex flex-col gap-1">
          <label htmlFor="nsName" className="text-[12.5px] font-semibold text-ink-2">
            اسم المورد / الشركة
          </label>
          <Input
            id="nsName"
            value={newSupName}
            onChange={(e) => setNewSupName(e.target.value)}
            aria-invalid={showNewSupErr}
            aria-describedby={showNewSupErr ? 'nsErr' : undefined}
          />
        </div>
        <div className="flex flex-col gap-1">
          <label htmlFor="nsCity" className="text-[12.5px] font-semibold text-ink-2">
            المدينة / الهاتف
          </label>
          <Input id="nsCity" value={newSupContact} onChange={(e) => setNewSupContact(e.target.value)} />
        </div>
        {showNewSupErr && (
          <span id="nsErr" role="alert" className="text-[12px] font-semibold text-danger">
            {newSupErr}
          </span>
        )}
      </AppDialog>

      <ConfirmDialog
        open={Boolean(confirmAction)}
        onOpenChange={(open) => {
          if (!open) setConfirmAction(null);
        }}
        title={confirmAction?.title ?? 'تأكيد الإجراء'}
        body={confirmAction?.body ?? ''}
        onConfirm={async () => {
          if (!confirmAction) return;
          const key = actionKeyStoreRef.current!.getKey(`purchase:void:${confirmAction.id}`);
          const ok = await onPurchaseAction(confirmAction.id, 'void', key);
          if (ok) {
            actionKeyStoreRef.current!.reset();
          }
        }}
      />

      <AppDialog
        open={Boolean(creditNote)}
        onOpenChange={(open) => {
          if (!open) setCreditNote(null);
        }}
        title={creditNote?.title ?? 'إشعار دائن / مرتجع مشتريات'}
        mode="modal"
        widthClassName="max-w-[520px]"
        contentId="confirmModal"
        footer={
          <>
            <Button onClick={() => setCreditNote(null)}>تراجع</Button>
            <Button
              id="confirmOkBtn"
              variant="danger"
              disabled={returning.busy || Boolean(returnEval.error)}
              onClick={() => void submitCreditNote()}
            >
              تأكيد وتنفيذ
            </Button>
          </>
        }
      >
        <p id="confirmBody" className="m-0 text-[13px] text-ink-2">
          {creditNote?.body}
        </p>
        <p className="m-0 text-[12.5px] font-semibold text-ink-2">
          أدخل الكمية التي أعيدت فعلياً إلى المورد. ما يُترك فارغاً يبقى في المخزن.
        </p>
        {returnLines.map((l) => {
          const name = productById.get(l.productId)?.name ?? 'صنف مؤرشف';
          const available = availableByProduct[l.productId] ?? 0;
          return (
            <div key={l.productId} className="flex items-center justify-between gap-3">
              <div className="min-w-0">
                <div className="truncate text-[13px] font-semibold text-ink">{name}</div>
                <div className="text-[11.5px] text-muted">
                  في الفاتورة <span className="num">{l.quantity}</span> · في المخزن <span className="num">{available}</span>
                </div>
              </div>
              <Input
                dir="ltr"
                type="text"
                inputMode="decimal"
                aria-label={`الكمية المرتجعة من ${name}`}
                data-return-qty={l.productId}
                value={returnQtys[l.productId] ?? ''}
                disabled={available <= 0}
                placeholder="0"
                onChange={(e) => {
                  const value = e.target.value;
                  setReturnQtys((prev) => ({ ...prev, [l.productId]: value }));
                }}
                className="w-[96px] shrink-0 text-center"
              />
            </div>
          );
        })}
        {returnEval.error && (
          <span role="alert" className="text-[12px] font-semibold text-danger">
            {returnEval.error}
          </span>
        )}
      </AppDialog>

      <ConfirmDialog
        open={Boolean(archiveSupplierTarget)}
        onOpenChange={(open) => {
          if (!open) setArchiveSupplierTarget(null);
        }}
        title={archiveSupplierTarget ? `أرشفة المورد «${archiveSupplierTarget.name}»` : 'أرشفة مورد'}
        body="سيتم إخفاء المورد من القائمة النشطة مع الاحتفاظ الكامل بفواتير الشراء والذمم السابقة."
        onConfirm={async () => {
          if (archiveSupplierTarget && onArchiveSupplier) {
            await onArchiveSupplier(archiveSupplierTarget.id);
          }
        }}
      />
    </section>
  );
}
