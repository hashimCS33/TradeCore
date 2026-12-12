import {
  ChartColumn,
  ChevronDown,
  FileText,
  LayoutDashboard,
  Package,
  Plus,
  Search,
  ShoppingBag,
} from 'lucide-react';

/** Illustrative figures only. Every value on this screen is sample data and is labelled as such. */
const RAIL = [LayoutDashboard, FileText, ShoppingBag, Package, ChartColumn];
const TABS = ['الرئيسية', 'المبيعات والعملاء', 'المشتريات والموردون', 'المخازن والأصناف', 'التقارير'];

type Row = { name: string; status: string; tone: 'due' | 'part'; amount: number; paid: number };

const LEDGERS = [
  {
    id: 'usdTotal',
    title: 'دفتر الدولار ($)',
    badge: '$',
    total: 3900,
    currency: 'USD' as const,
    tone: 'blue',
    line: 'M0 66 C20 58 34 46 56 48 S86 60 108 46 S140 24 164 30 S196 46 222 34 S262 24 300 6',
    rows: [
      { name: 'شركة الموصل', status: 'مسدد جزئياً', tone: 'part', amount: 2400, paid: 0.6 },
      { name: 'مخازن البصرة', status: 'آجل', tone: 'due', amount: 1500, paid: 0.25 },
    ] satisfies Row[],
  },
  {
    id: 'iqdTotal',
    title: 'دفتر الدينار (د.ع)',
    badge: 'د.ع',
    total: 1570000,
    currency: 'IQD' as const,
    tone: 'cyan',
    line: 'M0 58 C22 64 40 66 60 52 S92 40 112 52 S142 62 164 36 S196 40 218 40 S256 8 272 14 S292 12 300 4',
    rows: [
      { name: 'شركة النخيل', status: 'آجل', tone: 'due', amount: 1120000, paid: 0.15 },
      { name: 'مكتب الرافدين', status: 'مسدد جزئياً', tone: 'part', amount: 450000, paid: 0.7 },
    ] satisfies Row[],
  },
];

const MONTHS = ['حزيران', 'تموز', 'آب', 'أيلول', 'تشرين1', 'تشرين2', 'كانون1'];
const SERIES = [
  { name: 'المخزن الرئيسي', tone: 'blue', values: [140, 340, 270, 640, 520, 420, 820, 960] },
  { name: 'مخزن الكرادة', tone: 'cyan', values: [90, 220, 130, 430, 370, 380, 730, 670] },
];

const chartPoints = (values: number[]) => values.map((v, i) => `${36 + i * 46},${112 - v / 10}`).join(' ');

export function formatAmount(value: number, currency: 'IQD' | 'USD'): string {
  return currency === 'IQD'
    ? `${Math.round(value).toLocaleString('en-US')} د.ع`
    : `$${value.toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`;
}

/** Final value is rendered in the markup; the page animates up to it when motion is allowed. */
function Amount({ id, value, currency }: { id?: string; value: number; currency: 'IQD' | 'USD' }) {
  return (
    <bdi id={id} data-count={value} data-currency={currency}>
      {formatAmount(value, currency)}
    </bdi>
  );
}

export function HeroDashboard() {
  return (
    <div className="dash">
      <aside className="dash-rail" aria-hidden="true">
        <span className="dash-logo">TC</span>
        {RAIL.map((Icon, i) => (
          <span key={i} className={i === 0 ? 'dash-rail-item is-active' : 'dash-rail-item'}>
            <Icon />
          </span>
        ))}
      </aside>

      <div className="dash-body">
        <div className="dash-top">
          <strong>تريدكور</strong>
          <span className="dash-search">
            <Search aria-hidden="true" />
            ابحث عن صنف أو عميل
          </span>
          <span className="dash-select">
            المخزن الرئيسي <ChevronDown aria-hidden="true" />
          </span>
        </div>
        <div className="dash-tabs">
          {TABS.map((tab, i) => (
            <span key={tab} className={i === 0 ? 'dash-tab is-active' : 'dash-tab'}>
              {tab}
            </span>
          ))}
          <span className="dash-action">
            <Plus aria-hidden="true" /> فاتورة بيع
          </span>
        </div>

        <div className="dash-grid">
          {LEDGERS.map((ledger) => (
            <section key={ledger.id} className={`dash-panel tone-${ledger.tone}`}>
              <header>
                <span>{ledger.title}</span>
                <span className="dash-chip">{ledger.badge}</span>
              </header>
              <p className="dash-total">
                <Amount id={ledger.id} value={ledger.total} currency={ledger.currency} />
              </p>
              <svg className="dash-spark" viewBox="0 0 300 76" preserveAspectRatio="none" aria-hidden="true">
                <path className="chart-area" d={`${ledger.line} L300 76 L0 76 Z`} />
                <path className="chart-line" d={ledger.line} pathLength={1} />
              </svg>
              <ul>
                {ledger.rows.map((row) => (
                  <li key={row.name}>
                    <span className="dash-name">{row.name}</span>
                    <span className={`dash-status is-${row.tone}`}>{row.status}</span>
                    <span className="dash-track">
                      <i className={`chart-bar is-${row.tone}`} style={{ width: `${row.paid * 100}%` }} />
                    </span>
                    <Amount value={row.amount} currency={ledger.currency} />
                  </li>
                ))}
              </ul>
            </section>
          ))}

          <section className="dash-panel">
            <header>
              <span>حركة المخزون: رز 25 كغم</span>
            </header>
            <div className="dash-legend">
              {SERIES.map((s) => (
                <span key={s.name} className={`tone-${s.tone}`}>
                  {s.name}
                </span>
              ))}
            </div>
            <svg className="dash-chart" viewBox="0 0 364 132" direction="ltr" aria-hidden="true">
              {[1000, 750, 500, 250, 0].map((tick) => (
                <g key={tick}>
                  <line x1="36" x2="358" y1={112 - tick / 10} y2={112 - tick / 10} />
                  <text x="28" y={115 - tick / 10} textAnchor="end">
                    {tick}
                  </text>
                </g>
              ))}
              {MONTHS.map((month, i) => (
                <text key={month} x={59 + i * 46} y="128" textAnchor="middle">
                  {month}
                </text>
              ))}
              {SERIES.map((s) => (
                <g key={s.name} className={`tone-${s.tone}`}>
                  <polygon className="chart-area" points={`36,112 ${chartPoints(s.values)} 358,112`} />
                  <polyline className="chart-line" points={chartPoints(s.values)} pathLength={1} />
                </g>
              ))}
            </svg>
          </section>

          <section className="dash-panel">
            <header>
              <span>أعمار الذمم والتحصيل</span>
            </header>
            <div className="dash-split">
              <svg viewBox="0 0 170 112" direction="ltr" aria-hidden="true">
                {[
                  ['blue', 'M44 22 C86 22 86 90 128 90 L160 90', '0–30 يوم'],
                  ['mid', 'M44 56 C86 56 96 56 128 56 L160 56', '31–60 يوم'],
                  ['cyan', 'M44 90 C86 90 86 22 128 22 L160 22', '+60 يوم'],
                ].map(([tone, d, label], i) => (
                  <g key={label} className={`tone-${tone}`}>
                    <path className="chart-line" d={d} pathLength={1} />
                    <circle cx="160" cy={[90, 56, 22][i]} r="4" />
                    <text x="38" y={[25, 59, 93][i]} textAnchor="end">
                      {label}
                    </text>
                  </g>
                ))}
              </svg>
              <div className="dash-gauge">
                <svg viewBox="0 0 120 68" aria-hidden="true">
                  <defs>
                    <linearGradient id="gaugeFill" x1="0" x2="1">
                      <stop offset="0" stopColor="#2F6BF0" />
                      <stop offset="1" stopColor="#2BD0C4" />
                    </linearGradient>
                  </defs>
                  <path className="gauge-track" d="M12 64 A48 48 0 0 1 108 64" />
                  <path className="gauge-fill" d="M12 64 A48 48 0 0 1 108 64" pathLength={1} />
                </svg>
                <strong>
                  <Amount value={3200} currency="USD" />
                </strong>
                <span>المحصّل هذا الشهر</span>
              </div>
            </div>
          </section>
        </div>
        <p className="dash-sample">بيانات تجريبية</p>
      </div>
    </div>
  );
}
