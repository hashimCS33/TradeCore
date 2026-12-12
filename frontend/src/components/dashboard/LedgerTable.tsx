import { Badge } from '@/components/ui/badge';
import { Card } from '@/components/ui/card';
import { formatCompactAmount } from '@/lib/format';
import { filterLedgerEntries } from '@/lib/validation';
import { cn } from '@/lib/utils';
import type { LedgerEntry, LedgerFilterTab } from '@/types/trade';

export interface LedgerTableProps {
  entries: ReadonlyArray<LedgerEntry>;
  activeTab: LedgerFilterTab;
  onTabChange: (tab: LedgerFilterTab) => void;
  searchQuery: string;
  onSearchChange: (q: string) => void;
}

const TABS: ReadonlyArray<{ id: LedgerFilterTab; label: string }> = [
  { id: 'all', label: 'جميع الحركات' },
  { id: 'iqd', label: 'دفتر الدينار (د.ع)' },
  { id: 'usd', label: 'دفتر الدولار ($)' },
  { id: 'risk', label: 'تجاوز حد الائتمان' },
];

export function LedgerTable({
  entries,
  activeTab,
  onTabChange,
  searchQuery,
  onSearchChange,
}: LedgerTableProps) {
  const filtered = filterLedgerEntries(entries, activeTab, searchQuery);

  return (
    <Card>
      <div className="flex flex-wrap items-center justify-between gap-2 border-b border-border bg-surface-sub px-4 py-2.5">
        <div className="flex flex-wrap gap-1" role="group" aria-label="تصفية دفتر الحركات">
          {TABS.map((tab) => {
            const selected = activeTab === tab.id;
            return (
              <button
                key={tab.id}
                type="button"
                aria-pressed={selected}
                onClick={() => onTabChange(tab.id)}
                className={cn(
                  'cursor-pointer rounded-[var(--radius-control)] border px-2.5 py-1 text-[12px] font-semibold transition-colors',
                  selected
                    ? 'border-border-strong bg-surface text-ink'
                    : 'border-transparent bg-transparent text-muted hover:text-ink',
                )}
              >
                {tab.label}
              </button>
            );
          })}
        </div>
        <label htmlFor="dashSearch" className="sr-only">
          بحث في الحركات
        </label>
        <input
          id="dashSearch"
          type="search"
          value={searchQuery}
          onChange={(e) => onSearchChange(e.target.value)}
          placeholder="ابحث بالعميل أو رقم الفاتورة..."
          className="w-[220px] max-w-full rounded-[var(--radius-control)] border border-border-strong bg-surface px-2.5 py-1.5 text-[12.5px] text-ink placeholder:text-muted"
        />
      </div>

      <div
        className="w-full overflow-x-auto"
        tabIndex={0}
        role="region"
        aria-label="جدول الحركات اليومية"
      >
        <table id="dashTable" className="w-full border-collapse text-[13px]">
          <thead>
            <tr>
              <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-right text-[11.5px] font-bold text-muted">
                المرجع
              </th>
              <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-right text-[11.5px] font-bold text-muted">
                العميل / المورد
              </th>
              <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-right text-[11.5px] font-bold text-muted">
                العملة
              </th>
              <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-left text-[11.5px] font-bold text-muted">
                الإجمالي
              </th>
              <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-right text-[11.5px] font-bold text-muted">
                نسبة التسديد
              </th>
              <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-left text-[11.5px] font-bold text-muted">
                المتبقي (ذمة)
              </th>
              <th className="whitespace-nowrap border-b border-border bg-surface px-3.5 py-2.5 text-right text-[11.5px] font-bold text-muted">
                الحالة
              </th>
            </tr>
          </thead>
          <tbody id="dashTableBody">
            {filtered.length === 0 ? (
              <tr id="dashNoMatchRow">
                <td colSpan={7} className="px-4 py-5 text-center text-muted">
                  لا توجد حركات مطابقة لمعايير البحث أو التصفية.
                </td>
              </tr>
            ) : (
              filtered.map((entry) => (
                <tr
                  key={entry.id}
                  data-row="entry"
                  className="border-b border-border last:border-b-0 hover:bg-surface-sub"
                >
                  <td className="whitespace-nowrap px-3.5 py-2.5 align-middle">
                    <span className="num font-bold">{entry.id}</span>
                    {entry.overrideApproved && (
                      <Badge tone="warn" className="mr-1.5">
                        تجاوز معتمد
                      </Badge>
                    )}
                  </td>
                  <td className="whitespace-nowrap px-3.5 py-2.5 align-middle">
                    <span className="inline-flex items-center gap-2">
                      <span
                        className="inline-grid h-6 w-6 shrink-0 place-items-center rounded-[var(--radius-control)] border border-border bg-surface-sub text-[11px] font-bold text-ink-2"
                        aria-hidden="true"
                      >
                        {entry.initials}
                      </span>
                      <span>
                        <strong>{entry.partyName}</strong> · {entry.partyMeta}
                      </span>
                    </span>
                  </td>
                  <td className="whitespace-nowrap px-3.5 py-2.5 align-middle">
                    <Badge tone={entry.currency === 'USD' ? 'usd' : 'iqd'}>
                      {entry.currency === 'USD' ? 'USD' : 'د.ع'}
                    </Badge>
                  </td>
                  <td className="whitespace-nowrap px-3.5 py-2.5 text-left align-middle">
                    <span className="num">{formatCompactAmount(entry.total, entry.currency)}</span>
                  </td>
                  <td className="whitespace-nowrap px-3.5 py-2.5 align-middle">
                    <div className="flex min-w-[108px] items-center gap-2">
                      <div className="h-1.5 flex-1 overflow-hidden rounded-full bg-border">
                        <div
                          className={cn(
                            'h-full rounded-full',
                            entry.statusTone === 'danger' && 'bg-danger',
                            entry.statusTone === 'warn' && 'bg-warn',
                            entry.statusTone === 'ok' &&
                              (entry.paidPercent === 100 ? 'bg-ok' : 'bg-primary'),
                          )}
                          style={{ width: `${entry.paidPercent}%` }}
                        />
                      </div>
                      <span className="num">{entry.paidPercent}%</span>
                    </div>
                  </td>
                  <td className="whitespace-nowrap px-3.5 py-2.5 text-left align-middle">
                    <span
                      className={cn(
                        'num',
                        entry.remaining > 0 && entry.statusTone === 'danger' && 'font-bold text-danger',
                        entry.remaining > 0 && entry.statusTone === 'warn' && 'font-bold text-warn',
                      )}
                    >
                      {formatCompactAmount(entry.remaining, entry.currency)}
                    </span>
                  </td>
                  <td className="whitespace-nowrap px-3.5 py-2.5 align-middle">
                    <Badge tone={entry.statusTone} dot>
                      {entry.statusLabel}
                    </Badge>
                  </td>
                </tr>
              ))
            )}
          </tbody>
        </table>
      </div>
    </Card>
  );
}
