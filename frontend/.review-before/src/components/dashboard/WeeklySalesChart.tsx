import { Badge } from '@/components/ui/badge';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { formatCompactAmount } from '@/lib/format';
import type { DailySalesTotal } from '@/lib/tradeApi';
import type { Currency } from '@/types/trade';

const WEEK_DAYS = ['السبت', 'الأحد', 'الإثنين', 'الثلاثاء', 'الأربعاء', 'الخميس', 'الجمعة'] as const;

export interface WeeklySalesChartProps {
  currency: Currency;
  weeklySales?: readonly DailySalesTotal[];
}

export function WeeklySalesChart({ currency, weeklySales }: WeeklySalesChartProps) {
  const title =
    currency === 'USD' ? 'حركة المبيعات — دولار أمريكي (USD)' : 'حركة المبيعات — دينار عراقي (د.ع)';

  if (!weeklySales) {
    return (
      <Card>
        <CardHeader>
          <CardTitle>{title}</CardTitle>
        </CardHeader>
        <CardContent>بيانات المبيعات الأسبوعية غير متاحة حالياً</CardContent>
      </Card>
    );
  }

  const totalKey = currency === 'USD' ? 'totalUsd' : 'totalIqd';
  const values = WEEK_DAYS.map((_, day) => weeklySales[day]?.[totalKey] ?? 0);

  const peak = Math.max(...values, currency === 'USD' ? 100 : 100000);
  const maxVal = peak * 1.25;
  const pts: Array<[number, number]> = values.map((v, i) => [
    108 + i * 74,
    162 - Math.round((v / maxVal) * 112),
  ]);

  let linePath = '';
  pts.forEach((p, idx) => {
    if (idx === 0) {
      linePath = `M${p[0]} ${p[1]}`;
    } else {
      const prev = pts[idx - 1]!;
      const cx = Math.round((prev[0] + p[0]) / 2);
      linePath += ` C${cx} ${prev[1]}, ${cx} ${p[1]}, ${p[0]} ${p[1]}`;
    }
  });
  const firstPt = pts[0]!;
  const lastPt = pts[pts.length - 1]!;
  const areaPath = `${linePath} L${lastPt[0]} 162 L${firstPt[0]} 162 Z`;
  const gradId = `chartGrad_${currency}`;
  const strokeVar = currency === 'USD' ? 'var(--color-chart-usd)' : 'var(--color-chart-iqd)';
  const labels = values.map((v) => formatCompactAmount(v, currency));
  const yTicks = [
    formatCompactAmount(maxVal, currency),
    formatCompactAmount(maxVal * 0.66, currency),
    formatCompactAmount(maxVal * 0.33, currency),
    '0',
  ];

  return (
    <Card>
      <CardHeader>
        <CardTitle id="chartTitle">{title}</CardTitle>
        <Badge tone={currency === 'USD' ? 'usd' : 'iqd'}>بيانات حية من الفواتير</Badge>
      </CardHeader>
      <CardContent>
        <svg
          id="salesChart"
          viewBox="0 0 600 205"
          width="100%"
          height="205"
          role="img"
          aria-label={title}
          className="block w-full"
        >
          <defs>
            <linearGradient id={gradId} x1="0" y1="0" x2="0" y2="1">
              <stop offset="0%" stopColor={strokeVar} stopOpacity="var(--chart-area-opacity)" />
              <stop offset="100%" stopColor={strokeVar} stopOpacity="0.01" />
            </linearGradient>
          </defs>
          {[46, 85, 124, 162].map((y, idx) => (
            <g key={y}>
              <line
                x1="64"
                y1={y}
                x2="584"
                y2={y}
                stroke="var(--color-chart-grid)"
                strokeWidth="1"
                strokeDasharray={idx < 3 ? '3 3' : undefined}
              />
              <text
                x="60"
                direction="ltr"
                y={y + 4}
                textAnchor="end"
                fill="var(--color-chart-text)"
                fontSize="10.5"
                style={{ fontFamily: 'var(--font-num)' }}
              >
                {yTicks[idx]}
              </text>
            </g>
          ))}
          <path d={areaPath} fill={`url(#${gradId})`} />
          <path d={linePath} fill="none" stroke={strokeVar} strokeWidth="2.8" strokeLinecap="round" />
          {pts.map((pt, idx) => (
            <g key={WEEK_DAYS[idx]}>
              <circle
                cx={pt[0]}
                cy={pt[1]}
                r="4.8"
                fill="var(--color-surface)"
                stroke={strokeVar}
                strokeWidth="2.5"
              />
              <text
                x={pt[0]}
                y={pt[1] - 12}
                textAnchor="middle"
                fill="var(--color-ink)"
                fontSize="12"
                fontWeight="700"
                style={{ fontFamily: 'var(--font-num)' }}
              >
                {labels[idx]}
              </text>
              <text
                x={pt[0]}
                y="188"
                textAnchor="middle"
                fill="var(--color-chart-text)"
                fontSize="12"
                fontWeight="600"
                style={{ fontFamily: 'var(--font-body)' }}
              >
                {WEEK_DAYS[idx]}
              </text>
            </g>
          ))}
        </svg>
        <table className="sr-only" aria-label="بيانات المبيعات الأسبوعية">
          <thead>
            <tr>
              <th>اليوم</th>
              <th>القيمة</th>
            </tr>
          </thead>
          <tbody>
            {WEEK_DAYS.map((day, idx) => (
              <tr key={day}>
                <td>{day}</td>
                <td>{labels[idx]}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </CardContent>
    </Card>
  );
}
