import * as React from 'react';
import { Button } from '@/components/ui/button';
import { Card, CardHeader, CardTitle } from '@/components/ui/card';
import { downloadCsvFile } from '@/lib/csvExport';
import { formatMoney, salesFilterInputs, salesPeriodTag } from '@/lib/format';
import type { BackendOperationalReportsDto, SalesProfitPeriod } from '@/lib/tradeApi';
import { cn } from '@/lib/utils';
import type { Currency } from '@/types/trade';

export interface OperationalReportsViewProps {
  reports: BackendOperationalReportsDto;
  onExportToast: (message: string) => void;
  onSalesPeriodChange?: (period: SalesProfitPeriod, referenceDate?: string) => Promise<void> | void;
}

export function OperationalReportsView({
  reports,
  onExportToast,
  onSalesPeriodChange,
}: OperationalReportsViewProps) {
  const [reportCurr, setReportCurr] = React.useState<Currency>('IQD');
  const [salesPeriod, setSalesPeriod] = React.useState<SalesProfitPeriod>(
    reports.salesProfitPeriod ?? 'all',
  );
  const todayIso = React.useMemo(() => new Date(Date.now() + 3 * 60 * 60 * 1000).toISOString().slice(0, 10), []);
  // The view remounts on every visit, so start from the period the loaded figures belong to.
  const [initialInputs] = React.useState(() =>
    salesFilterInputs(reports.salesProfitPeriod, reports.salesProfitReferenceDate, todayIso),
  );
  const [dayValue, setDayValue] = React.useState<string>(initialInputs.day);
  const [monthValue, setMonthValue] = React.useState<string>(initialInputs.month);
  const [filterLoading, setFilterLoading] = React.useState(false);

  const applySalesFilter = async (nextPeriod: SalesProfitPeriod, nextDate?: string) => {
    setSalesPeriod(nextPeriod);
    if (!onSalesPeriodChange) return;
    setFilterLoading(true);
    try {
      await onSalesPeriodChange(nextPeriod, nextPeriod === 'all' ? undefined : nextDate);
    } finally {
      setFilterLoading(false);
    }
  };

  const totalIqdVal = reports.warehouseValuations.reduce((s, v) => s + v.valuationIqd, 0);
  const totalUsdVal = reports.warehouseValuations.reduce((s, v) => s + v.valuationUsd, 0);

  const agingList = reportCurr === 'USD' ? reports.customerAgingUsd : reports.customerAgingIqd;
  const sum0To30 = agingList.reduce((s, r) => s + r.current0To30, 0);
  const sum31To60 = agingList.reduce((s, r) => s + r.days31To60, 0);
  const sum60Plus = agingList.reduce((s, r) => s + r.days60Plus, 0);
  const count0To30 = agingList.filter((r) => r.current0To30 > 0).length;
  const count31To60 = agingList.filter((r) => r.days31To60 > 0).length;
  const count60Plus = agingList.filter((r) => r.days60Plus > 0).length;

  const salesSummary = reportCurr === 'USD' ? reports.salesProfitUsd : reports.salesProfitIqd;
  const marginPct =
    salesSummary.netSales > 0
      ? ((salesSummary.estimatedGrossProfit / salesSummary.netSales) * 100).toFixed(1)
      : '0.0';

  const sym = reportCurr === 'USD' ? 'USD' : 'د.ع';
  const dateStamp = new Date().toISOString().slice(0, 10);

  const exportValuationCsv = () => {
    downloadCsvFile(
      `tradecore-warehouse-valuation-${dateStamp}.csv`,
      ['المخزن', 'إجمالي الكمية', 'التقييم (IQD)', 'التقييم (USD)'],
      [
        ...reports.warehouseValuations.map((v) => [
          v.warehouseName,
          v.totalQuantity,
          v.valuationIqd,
          v.valuationUsd,
        ]),
        ['الإجمالي', '', totalIqdVal, totalUsdVal],
      ],
    );
    onExportToast('تم تنزيل ملف CSV لتقييم المخزون (د.ع / USD منفصل).');
  };

  const exportAgingCsv = () => {
    downloadCsvFile(
      `tradecore-customer-aging-${reportCurr.toLowerCase()}-${dateStamp}.csv`,
      ['العميل', 'العملة', '0-30 يوماً', '31-60 يوماً', 'أكثر من 60 يوماً', 'إجمالي الذمة'],
      agingList.map((r) => [
        r.customerName,
        reportCurr,
        r.current0To30,
        r.days31To60,
        r.days60Plus,
        r.totalDebt,
      ]),
    );
    onExportToast(`تم تنزيل تقرير أعمار الذمم (${sym}) بصيغة CSV.`);
  };

  const exportSupplierPayablesCsv = () => {
    downloadCsvFile(
      `tradecore-supplier-payables-${dateStamp}.csv`,
      ['المورد', 'المستحق (IQD)', 'المستحق (USD)'],
      reports.supplierPayables.map((s) => [s.supplierName, s.payableIqd, s.payableUsd]),
    );
    onExportToast('تم تنزيل ملف CSV لمستحقات الموردين (د.ع / USD منفصل).');
  };

  const exportSalesProfitCsv = () => {
    const periodTag = salesPeriodTag(reports.salesProfitPeriod, reports.salesProfitReferenceDate);
    downloadCsvFile(
      `tradecore-sales-profit-${reportCurr.toLowerCase()}-${periodTag}-${dateStamp}.csv`,
      ['الفترة', 'العملة', 'عدد الفواتير', 'إجمالي المبيعات', 'المرتجعات', 'صافي المبيعات', 'التكلفة التقديرية', 'الربح التقديري', 'هامش الربح %'],
      [
        [
          periodTag === 'all' ? 'كل الفترات' : periodTag,
          reportCurr,
          salesSummary.invoiceCount,
          salesSummary.grossSales,
          salesSummary.returnsTotal,
          salesSummary.netSales,
          salesSummary.estimatedCogs,
          salesSummary.estimatedGrossProfit,
          `${marginPct}%`,
        ],
      ],
    );
    onExportToast(`تم تنزيل تقرير المبيعات وصافي الربح (${sym}) بصيغة CSV.`);
  };

  return (
    <section id="view-reports" aria-label="التقارير التشغيلية" className="flex flex-col gap-5">
      <div className="flex flex-wrap items-end justify-between gap-3">
        <div>
          <h1 className="m-0 text-[22px] font-extrabold tracking-[-0.015em] text-ink">
            التقارير التشغيلية الأساسية (4 تقارير)
          </h1>
          <p className="m-0 mt-0.5 text-[13px] text-muted">
            بيانات حية من قاعدة البيانات · قيم الدينار العراقي (د.ع) والدولار الأمريكي ($) مفصولة دائماً
          </p>
        </div>
        <div className="print-hide inline-flex overflow-hidden rounded-[var(--radius-control)] border border-border-strong"
          role="group"
          aria-label="تبديل عملة تقارير الأعمار والمبيعات"
        >
          <button
            type="button"
            aria-pressed={reportCurr === 'IQD'}
            onClick={() => setReportCurr('IQD')}
            className={cn(
              'cursor-pointer px-3 py-1.5 text-[12px] font-bold transition-colors',
              reportCurr === 'IQD'
                ? 'bg-primary-fill text-primary-ink'
                : 'bg-surface text-muted hover:text-ink',
            )}
          >
            دينار عراقي (د.ع)
          </button>
          <button
            type="button"
            aria-pressed={reportCurr === 'USD'}
            onClick={() => setReportCurr('USD')}
            className={cn(
              'cursor-pointer px-3 py-1.5 text-[12px] font-bold transition-colors',
              reportCurr === 'USD'
                ? 'bg-primary-fill text-primary-ink'
                : 'bg-surface text-muted hover:text-ink',
            )}
          >
            دولار أمريكي ($)
          </button>
        </div>
      </div>

      <div className="grid grid-cols-1 gap-4 lg:grid-cols-2">
        <Card>
          <CardHeader>
            <div>
              <CardTitle>1. تقييم المخزون حسب المخزن (متوسط التكلفة)</CardTitle>
              <div className="mt-0.5 text-[12px] text-muted">عمودان منفصلان للدينار والدولار</div>
            </div>
            <Button
              size="sm"
              className="print-hide"
              data-export-csv="valuation"
              onClick={exportValuationCsv}
            >
              تصدير CSV
            </Button>
          </CardHeader>
          <div className="w-full overflow-x-auto" tabIndex={0} role="region" aria-label="تقييم المخزون">
            <table className="w-full border-collapse text-[13px]">
              <thead>
                <tr>
                  <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-right text-[11.5px] font-bold text-muted">
                    المخزن
                  </th>
                  <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-left text-[11.5px] font-bold text-muted">
                    التقييم (د.ع)
                  </th>
                  <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-left text-[11.5px] font-bold text-muted">
                    التقييم (USD)
                  </th>
                </tr>
              </thead>
              <tbody>
                {reports.warehouseValuations.map((v) => (
                  <tr key={v.warehouseId} className="border-b border-border hover:bg-surface-sub">
                    <td className="px-3.5 py-2.5 font-semibold text-ink">{v.warehouseName}</td>
                    <td className="num px-3.5 py-2.5 text-left">{formatMoney(v.valuationIqd, 'IQD')}</td>
                    <td className="num px-3.5 py-2.5 text-left">{formatMoney(v.valuationUsd, 'USD')}</td>
                  </tr>
                ))}
                <tr className="bg-surface-sub font-bold">
                  <td className="px-3.5 py-2.5">الإجمالي</td>
                  <td className="num px-3.5 py-2.5 text-left">{formatMoney(totalIqdVal, 'IQD')}</td>
                  <td className="num px-3.5 py-2.5 text-left">{formatMoney(totalUsdVal, 'USD')}</td>
                </tr>
              </tbody>
            </table>
          </div>
        </Card>

        <Card>
          <CardHeader>
            <div>
              <CardTitle>2. أعمار ذمم العملاء ({sym})</CardTitle>
              <div className="mt-0.5 text-[12px] text-muted">توزيع الديون: 0–30 / 31–60 / 60+ يوماً</div>
            </div>
            <Button size="sm" className="print-hide" data-export-csv="aging" onClick={exportAgingCsv}>
              تصدير CSV
            </Button>
          </CardHeader>
          <div className="w-full overflow-x-auto" tabIndex={0} role="region" aria-label="أعمار ذمم العملاء">
            <table className="w-full border-collapse text-[13px]">
              <thead>
                <tr>
                  <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-right text-[11.5px] font-bold text-muted">
                    الفترة
                  </th>
                  <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-left text-[11.5px] font-bold text-muted">
                    عدد العملاء
                  </th>
                  <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-left text-[11.5px] font-bold text-muted">
                    الإجمالي ({sym})
                  </th>
                </tr>
              </thead>
              <tbody>
                <tr className="border-b border-border hover:bg-surface-sub">
                  <td className="px-3.5 py-2.5 font-semibold">0 – 30 يوماً</td>
                  <td className="num px-3.5 py-2.5 text-left">{count0To30}</td>
                  <td className="num px-3.5 py-2.5 text-left">{formatMoney(sum0To30, reportCurr)}</td>
                </tr>
                <tr className="border-b border-border hover:bg-surface-sub">
                  <td className="px-3.5 py-2.5 font-semibold">31 – 60 يوماً</td>
                  <td className="num px-3.5 py-2.5 text-left">{count31To60}</td>
                  <td className="num px-3.5 py-2.5 text-left">{formatMoney(sum31To60, reportCurr)}</td>
                </tr>
                <tr className="hover:bg-surface-sub">
                  <td className="px-3.5 py-2.5 font-semibold">أكثر من 60 يوماً</td>
                  <td className="num px-3.5 py-2.5 text-left">{count60Plus}</td>
                  <td className="num px-3.5 py-2.5 text-left">{formatMoney(sum60Plus, reportCurr)}</td>
                </tr>
              </tbody>
            </table>
          </div>
        </Card>

        <Card>
          <CardHeader>
            <div>
              <CardTitle>3. ملخص مستحقات الموردين</CardTitle>
              <div className="mt-0.5 text-[12px] text-muted">رصيد دائن لكل مورد حسب العملة</div>
            </div>
            <Button size="sm" className="print-hide" data-export-csv="payables" onClick={exportSupplierPayablesCsv}>
              تصدير CSV
            </Button>
          </CardHeader>
          <div className="w-full overflow-x-auto" tabIndex={0} role="region" aria-label="مستحقات الموردين">
            <table className="w-full border-collapse text-[13px]">
              <thead>
                <tr>
                  <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-right text-[11.5px] font-bold text-muted">
                    المورد
                  </th>
                  <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-left text-[11.5px] font-bold text-muted">
                    المستحق (د.ع)
                  </th>
                  <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-left text-[11.5px] font-bold text-muted">
                    المستحق (USD)
                  </th>
                </tr>
              </thead>
              <tbody>
                {reports.supplierPayables.map((s) => (
                  <tr key={s.supplierId} className="border-b border-border last:border-b-0 hover:bg-surface-sub">
                    <td className="px-3.5 py-2.5 font-semibold text-ink">{s.supplierName}</td>
                    <td className="num px-3.5 py-2.5 text-left">{formatMoney(s.payableIqd, 'IQD')}</td>
                    <td className="num px-3.5 py-2.5 text-left">{formatMoney(s.payableUsd, 'USD')}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </Card>

        <Card>
          <CardHeader>
            <div>
              <CardTitle>4. المبيعات وصافي الربح التقديري ({sym})</CardTitle>
              <div className="mt-0.5 text-[12px] text-muted">
                محتسب بناءً على متوسط التكلفة المرجّح
                {reports.salesProfitPeriod === 'daily' && ` · يومي (${reports.salesProfitReferenceDate ?? dayValue})`}
                {reports.salesProfitPeriod === 'monthly' && ` · شهري (${reports.salesProfitReferenceDate ?? monthValue})`}
              </div>
            </div>
            <div className="print-hide flex flex-wrap items-center gap-1.5">
              <div
                className="inline-flex overflow-hidden rounded-[var(--radius-control)] border border-border-strong"
                role="group"
                aria-label="تصفية فترة المبيعات والأرباح"
              >
                {(
                  [
                    { id: 'all', label: 'الكل' },
                    { id: 'daily', label: 'يومي' },
                    { id: 'monthly', label: 'شهري' },
                  ] as const
                ).map((p) => (
                  <button
                    key={p.id}
                    type="button"
                    disabled={filterLoading}
                    aria-pressed={salesPeriod === p.id}
                    data-sales-period={p.id}
                    onClick={() =>
                      void applySalesFilter(
                        p.id,
                        p.id === 'daily' ? dayValue : p.id === 'monthly' ? monthValue : undefined,
                      )
                    }
                    className={cn(
                      'cursor-pointer px-2.5 py-1 text-[11.5px] font-bold transition-colors',
                      salesPeriod === p.id
                        ? 'bg-primary-fill text-primary-ink'
                        : 'bg-surface text-muted hover:text-ink',
                    )}
                  >
                    {p.label}
                  </button>
                ))}
              </div>
              {salesPeriod === 'daily' && (
                <input
                  type="date"
                  aria-label="تاريخ التقرير اليومي"
                  value={dayValue}
                  disabled={filterLoading}
                  onChange={(e) => {
                    const v = e.target.value;
                    setDayValue(v);
                    if (v) void applySalesFilter('daily', v);
                  }}
                  className="rounded-[var(--radius-control)] border border-border-strong bg-surface px-2 py-1 text-[12px] text-ink"
                />
              )}
              {salesPeriod === 'monthly' && (
                <input
                  type="month"
                  aria-label="شهر التقرير الشهري"
                  value={monthValue}
                  disabled={filterLoading}
                  onChange={(e) => {
                    const v = e.target.value;
                    setMonthValue(v);
                    if (v) void applySalesFilter('monthly', v);
                  }}
                  className="rounded-[var(--radius-control)] border border-border-strong bg-surface px-2 py-1 text-[12px] text-ink"
                />
              )}
              <Button size="sm" data-export-csv="sales-profit" onClick={exportSalesProfitCsv}>
                تصدير CSV
              </Button>
              <Button size="sm" onClick={() => window.print()}>
                طباعة A4
              </Button>
            </div>
          </CardHeader>
          <div className="w-full overflow-x-auto" tabIndex={0} role="region" aria-label="المبيعات والربح التقديري">
            <table className="w-full border-collapse text-[13px]">
              <thead>
                <tr>
                  <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-right text-[11.5px] font-bold text-muted">
                    الفواتير
                  </th>
                  <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-left text-[11.5px] font-bold text-muted">
                    صافي المبيعات
                  </th>
                  <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-left text-[11.5px] font-bold text-muted">
                    التكلفة التقديرية
                  </th>
                  <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-left text-[11.5px] font-bold text-muted">
                    الربح التقديري
                  </th>
                </tr>
              </thead>
              <tbody>
                <tr className="hover:bg-surface-sub">
                  <td className="num px-3.5 py-2.5 font-semibold">{salesSummary.invoiceCount}</td>
                  <td className="num px-3.5 py-2.5 text-left">{formatMoney(salesSummary.netSales, reportCurr)}</td>
                  <td className="num px-3.5 py-2.5 text-left">{formatMoney(salesSummary.estimatedCogs, reportCurr)}</td>
                  <td className="num px-3.5 py-2.5 text-left font-bold text-ok">
                    {formatMoney(salesSummary.estimatedGrossProfit, reportCurr)} ({marginPct}%)
                  </td>
                </tr>
              </tbody>
            </table>
          </div>
        </Card>
      </div>
    </section>
  );
}
