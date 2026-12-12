import * as React from 'react';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { ConfirmDialog } from '@/components/ui/confirm-dialog';
import { AppDialog } from '@/components/ui/dialog';
import { formatMoney } from '@/lib/format';
import { StableIdempotencyKeyStore } from '@/lib/idempotency';
import { canCreateSalesOrReceipts, canReturnSales } from '@/lib/rbac';
import type { PaginationMeta } from '@/lib/tradeApi';
import type { SalesInvoiceLineSummary, SalesInvoiceRecord } from '@/types/trade';

export interface SalesInvoicesViewProps {
  invoices: ReadonlyArray<SalesInvoiceRecord>;
  pagination?: PaginationMeta;
  onPageChange?: (page: number) => void;
  userRole?: string;
  onOpenNewSale: () => void;
  onReturnInvoice: (invoiceId: string, idempotencyKey: string) => Promise<boolean> | boolean;
  onLoadPrintLines?: (invoiceId: string) => Promise<SalesInvoiceLineSummary[]>;
}

export function SalesInvoicesView({
  invoices,
  pagination,
  onPageChange,
  userRole = 'Owner',
  onOpenNewSale,
  onReturnInvoice,
  onLoadPrintLines,
}: SalesInvoicesViewProps) {
  const allowSales = canCreateSalesOrReceipts(userRole);
  const [printInvoice, setPrintInvoice] = React.useState<SalesInvoiceRecord | null>(null);
  const [printLines, setPrintLines] = React.useState<SalesInvoiceLineSummary[]>([]);
  const [printLoading, setPrintLoading] = React.useState(false);
  const [returnTarget, setReturnTarget] = React.useState<SalesInvoiceRecord | null>(null);
  const returnKeyStoreRef = React.useRef<StableIdempotencyKeyStore | null>(null);
  if (!returnKeyStoreRef.current) {
    returnKeyStoreRef.current = new StableIdempotencyKeyStore();
  }

  React.useEffect(() => {
    if (!printInvoice) {
      setPrintLines([]);
      return;
    }
    if (!onLoadPrintLines) {
      setPrintLines(printInvoice.lines);
      return;
    }
    let cancelled = false;
    setPrintLoading(true);
    onLoadPrintLines(printInvoice.id)
      .then((loaded) => {
        if (!cancelled) setPrintLines(loaded);
      })
      .catch(() => {
        if (!cancelled) setPrintLines(printInvoice.lines);
      })
      .finally(() => {
        if (!cancelled) setPrintLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [printInvoice, onLoadPrintLines]);

  return (
    <section id="view-sales" aria-label="فواتير البيع بالجملة" className="flex flex-col gap-5">
      <div className="flex flex-wrap items-end justify-between gap-3">
        <div>
          <h1 className="m-0 text-[22px] font-extrabold tracking-[-0.015em] text-ink">
            فواتير البيع بالجملة
          </h1>
          <p className="m-0 mt-0.5 text-[13px] text-muted">
            خصم فوري من رصيد المخزن وترحيل المتبقي إلى دفتر ذمم العميل في عملية واحدة متكاملة
          </p>
        </div>
        <div className="print-hide flex flex-wrap gap-2">
          <Button
            onClick={() => setPrintInvoice(invoices[0] ?? null)}
            disabled={invoices.length === 0}
          >
            معاينة طباعة فاتورة A4
          </Button>
          {allowSales && (
            <Button variant="primary" onClick={onOpenNewSale}>
              + إنشاء فاتورة بيع
            </Button>
          )}
        </div>
      </div>

      <Card>
        <div
          className="w-full overflow-x-auto"
          tabIndex={0}
          role="region"
          aria-label="جدول فواتير البيع بالجملة"
        >
          <table className="w-full border-collapse text-[13px]">
            <thead>
              <tr>
                <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-right text-[11.5px] font-bold text-muted">
                  رقم الفاتورة
                </th>
                <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-right text-[11.5px] font-bold text-muted">
                  العميل
                </th>
                <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-right text-[11.5px] font-bold text-muted">
                  المخزن
                </th>
                <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-right text-[11.5px] font-bold text-muted">
                  التعبئة
                </th>
                <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-right text-[11.5px] font-bold text-muted">
                  العملة
                </th>
                <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-left text-[11.5px] font-bold text-muted">
                  الإجمالي
                </th>
                <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-left text-[11.5px] font-bold text-muted">
                  المدفوع
                </th>
                <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-left text-[11.5px] font-bold text-muted">
                  المتبقي
                </th>
                <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-right text-[11.5px] font-bold text-muted">
                  إجراء
                </th>
              </tr>
            </thead>
            <tbody id="salesTableBody">
              {invoices.map((inv) => (
                <tr
                  key={inv.id}
                  className="border-b border-border last:border-b-0 hover:bg-surface-sub"
                >
                  <td className="whitespace-nowrap px-3.5 py-2.5 align-middle">
                    <span className="num font-bold">{inv.packSummary || inv.id}</span>
                    {inv.overrideApproved && (
                      <Badge tone="warn" className="mr-1.5">
                        تجاوز معتمد
                      </Badge>
                    )}
                    {inv.returned && (
                      <Badge tone="danger" className="mr-1.5">
                        مرتجع
                      </Badge>
                    )}
                  </td>
                  <td className="whitespace-nowrap px-3.5 py-2.5 align-middle">{inv.customerName}</td>
                  <td className="whitespace-nowrap px-3.5 py-2.5 align-middle">{inv.warehouseName}</td>
                  <td className="whitespace-nowrap px-3.5 py-2.5 align-middle">{inv.packSummary}</td>
                  <td className="whitespace-nowrap px-3.5 py-2.5 align-middle">
                    <Badge tone={inv.currency === 'USD' ? 'usd' : 'iqd'}>
                      {inv.currency === 'USD' ? 'USD' : 'د.ع'}
                    </Badge>
                  </td>
                  <td className="whitespace-nowrap px-3.5 py-2.5 text-left align-middle">
                    <span className="num">{formatMoney(inv.total, inv.currency)}</span>
                  </td>
                  <td className="whitespace-nowrap px-3.5 py-2.5 text-left align-middle">
                    <span className="num">{formatMoney(inv.paid, inv.currency)}</span>
                  </td>
                  <td className="whitespace-nowrap px-3.5 py-2.5 text-left align-middle">
                    <span className={inv.remaining > 0 ? 'num font-bold text-danger' : 'num'}>
                      {formatMoney(inv.remaining, inv.currency)}
                    </span>
                  </td>
                  <td className="whitespace-nowrap px-3.5 py-2.5 align-middle">
                    <div className="flex gap-1.5">
                      <Button
                        size="sm"
                        data-print-inv={inv.id}
                        onClick={() => setPrintInvoice(inv)}
                      >
                        طباعة A4
                      </Button>
                      {canReturnSales(userRole) && (
                        <Button
                          size="sm"
                          disabled={Boolean(inv.returned)}
                          onClick={() => setReturnTarget(inv)}
                        >
                          مرتجع بيع
                        </Button>
                      )}
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        {pagination && onPageChange && (
          <div className="print-hide flex flex-wrap items-center justify-between gap-2 border-t border-border px-4 py-2.5 text-[12.5px] text-muted">
            <span className="num">
              صفحة {pagination.page} من {pagination.totalPages} (إجمالي {pagination.totalCount} فاتورة)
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

      {/* Dynamic Per-Invoice Printable A4 Modal (BUG-004) */}
      <AppDialog
        open={Boolean(printInvoice)}
        onOpenChange={(open) => {
          if (!open) setPrintInvoice(null);
        }}
        title={printInvoice ? `فاتورة بيع بالجملة #${printInvoice.packSummary || printInvoice.id} (A4)` : 'فاتورة بيع بالجملة (A4)'}
        mode="modal"
        widthClassName="max-w-[580px]"
        contentId="printInvoiceModal"
        printable
        footer={
          <>
            <span className="text-[11.5px] text-muted">TradeCore · تطوير CodeHash</span>
            <Button variant="primary" onClick={() => window.print()}>
              طباعة الفاتورة
            </Button>
          </>
        }
      >
        {printInvoice && (
          <>
            <div id="printInvMeta" className="text-[12.5px] text-muted">
              شركة الرافدين للتجارة العامة · العميل: {printInvoice.customerName} · المخزن:{' '}
              {printInvoice.warehouseName} · العملة:{' '}
              {printInvoice.currency === 'USD' ? 'دولار أمريكي ($)' : 'دينار عراقي (د.ع)'}
            </div>
            <div
              className="w-full overflow-x-auto"
              tabIndex={0}
              role="region"
              aria-label="جدول أصناف الفاتورة للطباعة"
            >
              <table className="w-full border-collapse text-[13px]">
                <thead>
                  <tr>
                    <th className="border-b border-border px-2.5 py-2 text-right text-[11.5px] font-bold text-muted">
                      الصنف
                    </th>
                    <th className="border-b border-border px-2.5 py-2 text-right text-[11.5px] font-bold text-muted">
                      الكمية
                    </th>
                    <th className="border-b border-border px-2.5 py-2 text-left text-[11.5px] font-bold text-muted">
                      السعر
                    </th>
                    <th className="border-b border-border px-2.5 py-2 text-left text-[11.5px] font-bold text-muted">
                      الإجمالي
                    </th>
                  </tr>
                </thead>
                <tbody id="printInvLines">
                  {printLoading ? (
                    <tr>
                      <td colSpan={4} className="px-2.5 py-4 text-center text-muted">
                        جارٍ تحميل تفاصيل أصناف الفاتورة...
                      </td>
                    </tr>
                  ) : printLines.length === 0 ? (
                    <tr>
                      <td colSpan={4} className="px-2.5 py-4 text-center text-muted">
                        لا توجد أصناف مسجلة لهذه الفاتورة.
                      </td>
                    </tr>
                  ) : (
                    printLines.map((line, i) => (
                      <tr key={`${line.productId}-${i}`} className="border-b border-border last:border-b-0">
                        <td className="px-2.5 py-2">{line.name}</td>
                        <td className="px-2.5 py-2">{line.qtyLabel}</td>
                        <td className="px-2.5 py-2 text-left">
                          <span className="num">{formatMoney(line.unitPrice, printInvoice.currency)}</span>
                        </td>
                        <td className="px-2.5 py-2 text-left">
                          <span className="num">{formatMoney(line.subtotal, printInvoice.currency)}</span>
                        </td>
                      </tr>
                    ))
                  )}
                </tbody>
              </table>
            </div>
            <div id="printInvTotals" className="flex flex-wrap justify-between gap-2 font-bold">
              <span>
                الإجمالي:{' '}
                <span className="num">{formatMoney(printInvoice.total, printInvoice.currency)}</span>
              </span>
              <span>
                المدفوع:{' '}
                <span className="num">{formatMoney(printInvoice.paid, printInvoice.currency)}</span>
              </span>
              <span className={printInvoice.remaining > 0 ? 'text-danger' : 'text-ok'}>
                المتبقي:{' '}
                <span className="num">
                  {formatMoney(printInvoice.remaining, printInvoice.currency)}
                </span>
              </span>
            </div>
          </>
        )}
      </AppDialog>

      <ConfirmDialog
        open={Boolean(returnTarget)}
        onOpenChange={(open) => {
          if (!open) setReturnTarget(null);
        }}
        title={returnTarget ? `مرتجع بيع للفاتورة ${returnTarget.packSummary || returnTarget.id}` : 'مرتجع بيع'}
        body="سيتم إرجاع الكميات للمخزن وإضافة إشعار دائن بنفس العملة إلى دفتر العميل."
        onConfirm={async () => {
          if (!returnTarget) return;
          const key = returnKeyStoreRef.current!.getKey(`return-sale:${returnTarget.id}`);
          const ok = await onReturnInvoice(returnTarget.id, key);
          if (ok) {
            returnKeyStoreRef.current!.reset();
          }
        }}
      />
    </section>
  );
}
