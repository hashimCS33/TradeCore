import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { cn } from '@/lib/utils';
import type { WarehouseStockSummary } from '@/types/trade';

export interface WarehouseDistributionCardProps {
  warehouses: ReadonlyArray<WarehouseStockSummary>;
}

export function WarehouseDistributionCard({ warehouses }: WarehouseDistributionCardProps) {
  const totalCartons = warehouses.reduce((sum, w) => sum + w.cartons, 0);

  return (
    <Card>
      <CardHeader>
        <CardTitle>توزيع المخزون حسب المخزن</CardTitle>
        <span className="text-[12px] text-muted">
          الإجمالي: <strong className="num text-ink">{totalCartons.toLocaleString('en-US')}</strong> كرتون
        </span>
      </CardHeader>
      <CardContent>
        <div className="flex flex-col gap-3.5">
          {warehouses.map((wh) => (
            <div key={wh.id}>
              <div className="mb-1.5 flex items-center justify-between gap-2 text-[12.5px] font-semibold">
                <span>{wh.name}</span>
                <span className="num text-ink-2">
                  {wh.cartons.toLocaleString('en-US')} كرتون ({wh.percent}%)
                </span>
              </div>
              <div className="h-[9px] overflow-hidden rounded-full border border-border bg-surface-sub">
                <div
                  className={cn(
                    'h-full rounded-full',
                    wh.tone === 'primary' && 'bg-primary',
                    wh.tone === 'ok' && 'bg-ok',
                    wh.tone === 'warn' && 'bg-warn',
                  )}
                  style={{ width: `${wh.percent}%` }}
                />
              </div>
            </div>
          ))}
        </div>
      </CardContent>
    </Card>
  );
}
