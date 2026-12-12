import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { WeeklySalesChart } from './WeeklySalesChart';

describe('WeeklySalesChart', () => {
  it('does not report zero sales when an older API has no weekly totals', () => {
    const markup = renderToStaticMarkup(<WeeklySalesChart currency="IQD" />);

    expect(markup).toContain('بيانات المبيعات الأسبوعية غير متاحة حالياً');
    expect(markup).not.toContain('<table');
  });

  it('renders separate currency totals in the same day slots', () => {
    const weeklySales = [
      { date: '2026-12-05', totalIqd: 3000, totalUsd: 12.34 },
      { date: '2026-12-06', totalIqd: 4000, totalUsd: 5.67 },
    ];

    const iqd = renderToStaticMarkup(<WeeklySalesChart currency="IQD" weeklySales={weeklySales} />);
    const usd = renderToStaticMarkup(<WeeklySalesChart currency="USD" weeklySales={weeklySales} />);

    const tableValues = (markup: string) =>
      [...markup.matchAll(/<td>[^<]+<\/td><td>([^<]+)<\/td>/g)].map((row) => row[1]);

    expect(tableValues(iqd)).toEqual(['3,000', '4,000', '0', '0', '0', '0', '0']);
    expect(tableValues(usd)).toEqual(['$12.34', '$5.67', '$0.00', '$0.00', '$0.00', '$0.00', '$0.00']);
  });
});
