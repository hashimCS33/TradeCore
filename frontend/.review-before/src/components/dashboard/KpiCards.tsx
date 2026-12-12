import { AlertTriangle, CircleDollarSign, Coins, Package } from 'lucide-react';
import { Badge } from '@/components/ui/badge';
import { formatMoney } from '@/lib/format';
import type { BackendDashboardSummaryDto } from '@/lib/tradeApi';

export interface KpiCardsProps {
  dashboard: BackendDashboardSummaryDto;
  overLimitCount: number;
}

export function KpiCards({ dashboard, overLimitCount }: KpiCardsProps) {
  return (
    <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-4">
      <article className="flex min-w-0 flex-col gap-2 rounded-[var(--radius-panel)] border border-border border-t-[3px] border-t-primary bg-surface px-4 py-4 shadow-[var(--shadow-card)] transition-colors hover:border-border-strong">
        <div className="flex items-center justify-between gap-2 text-[12.5px] font-semibold text-muted">
          <span className="inline-flex min-w-0 items-center gap-2">
            <span className="inline-grid h-[26px] w-[26px] shrink-0 place-items-center rounded-[var(--radius-control)] bg-iqd-bg text-iqd-ink" aria-hidden="true">
              <Coins className="h-3.5 w-3.5" />
            </span>
            <span>إجمالي المبيعات (دينار)</span>
          </span>
          <Badge tone="iqd">د.ع</Badge>
        </div>
        <div className="num text-[23px] leading-[1.25] font-bold tracking-[-0.02em] text-ink">
          {formatMoney(dashboard.totalSalesIqd, 'IQD')}
        </div>
        <div className="flex flex-wrap items-center justify-between gap-1.5 text-[12px] text-muted">
          <span>
            الذمم: <strong className="num text-ink">{formatMoney(dashboard.totalReceivablesIqd, 'IQD')}</strong>
          </span>
        </div>
      </article>

      <article className="flex min-w-0 flex-col gap-2 rounded-[var(--radius-panel)] border border-border border-t-[3px] border-t-ok bg-surface px-4 py-4 shadow-[var(--shadow-card)] transition-colors hover:border-border-strong">
        <div className="flex items-center justify-between gap-2 text-[12.5px] font-semibold text-muted">
          <span className="inline-flex min-w-0 items-center gap-2">
            <span className="inline-grid h-[26px] w-[26px] shrink-0 place-items-center rounded-[var(--radius-control)] bg-ok-soft text-ok" aria-hidden="true">
              <CircleDollarSign className="h-3.5 w-3.5" />
            </span>
            <span>إجمالي المبيعات (دولار)</span>
          </span>
          <Badge tone="usd">USD</Badge>
        </div>
        <div className="num text-[23px] leading-[1.25] font-bold tracking-[-0.02em] text-ink">
          {formatMoney(dashboard.totalSalesUsd, 'USD')}
        </div>
        <div className="flex flex-wrap items-center justify-between gap-1.5 text-[12px] text-muted">
          <span>
            الذمم: <strong className="num text-ink">{formatMoney(dashboard.totalReceivablesUsd, 'USD')}</strong>
          </span>
        </div>
      </article>

      <article className="flex min-w-0 flex-col gap-2 rounded-[var(--radius-panel)] border border-border border-t-[3px] border-t-danger bg-surface px-4 py-4 shadow-[var(--shadow-card)] transition-colors hover:border-border-strong">
        <div className="flex items-center justify-between gap-2 text-[12.5px] font-semibold text-muted">
          <span className="inline-flex min-w-0 items-center gap-2">
            <span className="inline-grid h-[26px] w-[26px] shrink-0 place-items-center rounded-[var(--radius-control)] bg-danger-soft text-danger" aria-hidden="true">
              <AlertTriangle className="h-3.5 w-3.5" />
            </span>
            <span>عملاء تجاوزوا حد الائتمان</span>
          </span>
          <Badge tone="danger" dot>
            مراجعة
          </Badge>
        </div>
        <div className="text-[23px] leading-[1.25] font-bold tracking-[-0.02em] text-ink">
          <span className="num">{overLimitCount}</span> عملاء
        </div>
        <div className="flex flex-wrap items-center justify-between gap-1.5 text-[12px] text-muted">
          <span>
            مستحقات الموردين: <span className="num">{formatMoney(dashboard.totalPayablesIqd, 'IQD')}</span>
          </span>
        </div>
      </article>

      <article className="flex min-w-0 flex-col gap-2 rounded-[var(--radius-panel)] border border-border border-t-[3px] border-t-warn bg-surface px-4 py-4 shadow-[var(--shadow-card)] transition-colors hover:border-border-strong">
        <div className="flex items-center justify-between gap-2 text-[12.5px] font-semibold text-muted">
          <span className="inline-flex min-w-0 items-center gap-2">
            <span className="inline-grid h-[26px] w-[26px] shrink-0 place-items-center rounded-[var(--radius-control)] bg-warn-soft text-warn" aria-hidden="true">
              <Package className="h-3.5 w-3.5" />
            </span>
            <span>أصناف دون حد إعادة الطلب</span>
          </span>
          <Badge tone="warn" dot>
            تنبيه
          </Badge>
        </div>
        <div className="text-[23px] leading-[1.25] font-bold tracking-[-0.02em] text-ink">
          <span className="num">{dashboard.lowStockCount}</span> أصناف
        </div>
        <div className="flex flex-wrap items-center justify-between gap-1.5 text-[12px] text-muted">
          <span>
            إجمالي الأصناف: <span className="num">{dashboard.productCount}</span> · المخازن:{' '}
            <span className="num">{dashboard.warehouseCount}</span>
          </span>
        </div>
      </article>
    </div>
  );
}
