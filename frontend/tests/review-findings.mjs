// Browser regressions for the 2026-12-11 code review findings. Mocked API; run against a dev server or preview.
//   TRADECORE_UI_URL=http://127.0.0.1:5292 node tests/review-findings.mjs
import { chromium } from 'playwright';

const BASE = process.env.TRADECORE_UI_URL ?? 'http://127.0.0.1:5292';
const results = [];
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

const product = (id, name, cost, currency) => ({
  id, sku: id, barcode: null, name, uom: 'قطعة', iqdPrice: 1000, usdPrice: 1, reorderLevel: 1,
  costCurrencyCode: currency, averageUnitCost: cost, totalStock: 50, warehouseStock: { w1: 50 },
  warehouseStockVersions: { w1: 'v' }, rowVersion: 'r',
});

const browser = await chromium.launch();

async function open({ role = 'Owner', products = [product('p1', 'صنف أول', 400, 'IQD')], onWrite } = {}) {
  const context = await browser.newContext({ viewport: { width: 1280, height: 900 }, acceptDownloads: true });
  const page = await context.newPage();
  page.setDefaultTimeout(8000);
  const writes = [];
  const errors = [];
  page.on('pageerror', (error) => errors.push(String(error)));
  await page.route('**/api/**', async (route) => {
    const request = route.request();
    const url = new URL(request.url());
    const path = url.pathname.replace('/api/v1', '');
    const send = (body, status = 200) => route.fulfill({ status, contentType: 'application/json', body: JSON.stringify(body) });
    const paged = (items) => send({ items, page: 1, pageSize: 50, totalCount: items.length, totalPages: 1 });
    if (path === '/auth/me') return send({ userId: 'u', tenantId: 't', email: 'o@x', fullName: 'O', role });
    if (path === '/auth/csrf') return send({ csrfToken: 'x' });
    if (request.method() !== 'GET') {
      const write = { path, key: request.headers()['idempotency-key'], body: request.postDataJSON?.() ?? null };
      writes.push(write);
      if (onWrite && (await onWrite(write, writes, route))) return;
      return send({ id: 'n', invoiceNumber: 'INV-1', name: 'n' }, 201);
    }
    if (path === '/warehouses') return send([{ id: 'w1', name: 'الرئيسي' }]);
    if (path === '/products') return send(products);
    if (path === '/customers') return send([{ id: 'c1', name: 'زبون', city: 'بغداد', iqdCreditLimit: 10_000_000, usdCreditLimit: 10_000, balanceIqd: 5000, balanceUsd: 100 }]);
    if (path === '/suppliers') return send([{ id: 's1', name: 'مورد', contact: 'x', balanceIqd: 4000, balanceUsd: 0 }]);
    if (path === '/sales-invoices') return paged([]);
    if (path === '/purchase-invoices') {
      return paged([{ id: 'pur1', invoiceNumber: 'PUR-1', supplierId: 's1', warehouseId: 'w1', currencyCode: 'IQD', totalAmount: 4000, paidAmount: 0, remainingAmount: 4000, status: 'Unallocated', createdAtUtc: '2026-12-01T00:00:00Z', itemCount: 1, lines: [{ productId: 'p1', quantity: 10 }] }]);
    }
    if (path === '/dashboard') return send({ totalSalesIqd: 0, totalSalesUsd: 0, totalReceivablesIqd: 0, totalReceivablesUsd: 0, totalPayablesIqd: 0, totalPayablesUsd: 0, lowStockCount: 0, productCount: products.length, warehouseCount: 1, weeklySales: [] });
    if (path.startsWith('/reports')) {
      const profit = (currencyCode) => ({ currencyCode, invoiceCount: 1, grossSales: 10, returnsTotal: 0, netSales: 10, estimatedCogs: 4, estimatedGrossProfit: 6 });
      return send({ warehouseValuations: [], customerAgingIqd: [], customerAgingUsd: [], supplierPayables: [], salesProfitIqd: profit('IQD'), salesProfitUsd: profit('USD'), salesProfitPeriod: url.searchParams.get('salesPeriod') ?? 'all', salesProfitReferenceDate: url.searchParams.get('date') });
    }
    return send([]);
  });
  await page.goto(`${BASE}/app`);
  await page.waitForSelector('#view-dashboard', { timeout: 20000 });
  return { page, context, writes, errors };
}

async function scenario(name, options, run) {
  let session;
  try {
    session = await open(options);
    await run(session);
    if (session.errors.length) throw new Error(`page errors: ${session.errors.join('; ')}`);
    results.push({ name, ok: true });
  } catch (error) {
    results.push({ name, ok: false, detail: String(error.message ?? error).split('\n')[0] });
  } finally {
    await session?.context.close();
  }
}

const expect = (condition, message) => {
  if (!condition) throw new Error(message);
};
const nav = (page, id) => page.click(`[data-view="${id}"]`);
const salesTab = async (page, id) => {
  await nav(page, 'sales');
  await page.click(`[data-sales-tab="${id}"]`);
};
const purchasesTab = async (page, id) => {
  await nav(page, 'purchases');
  await page.click(`[data-purchases-tab="${id}"]`);
};

await scenario('supplier return sends the quantities entered and refuses too many', {}, async ({ page, writes }) => {
  await purchasesTab(page, 'invoices');
  await page.getByRole('button', { name: 'مرتجع / إشعار دائن' }).click();
  const quantity = page.locator('[data-return-qty="p1"]');
  expect((await quantity.count()) === 1, 'no returned-quantity input in the dialog');
  await quantity.fill('11');
  expect(await page.locator('#confirmOkBtn').isDisabled(), 'more than invoiced can be submitted');
  await quantity.fill('٣');
  await page.click('#confirmOkBtn');
  await sleep(500);
  const sent = writes.find((w) => w.path === '/purchase-invoices/pur1/return');
  expect(sent, 'no return request');
  expect(JSON.stringify(sent.body.returnedLines) === '[{"productId":"p1","returnedQuantity":3}]', `sent ${JSON.stringify(sent.body)}`);
  expect(sent.body.confirmedCreditNoteAmount === 4000, 'credit amount changed');
});

await scenario('a decimal comma is rejected, not read as a bigger number', {}, async ({ page }) => {
  await page.click('#openReceiptBtn');
  await page.selectOption('#payCurr', 'USD');
  await page.fill('#payAmt', '12,50');
  await page.locator('#payAmtErr').waitFor({ timeout: 3000 });
});

await scenario(
  'purchase cost is empty when the product has no cost in the invoice currency',
  { products: [product('p1', 'صنف أول', 400, 'IQD'), product('p2', 'صنف جديد', 0, 'IQD')] },
  async ({ page }) => {
    await purchasesTab(page, 'new-purchase');
    const cost = page.getByLabel('تكلفة الوحدة 1');
    expect((await cost.inputValue()) === '400', 'recorded IQD cost not prefilled');
    await page.getByRole('button', { name: 'دولار أمريكي ($)' }).click();
    const usd = await cost.inputValue();
    expect(usd === '', `USD cost prefilled with ${usd}`);
    expect(await page.locator('#submitPurchaseBtn').isDisabled(), 'submittable without a cost');
    await page.getByRole('button', { name: 'دينار عراقي (د.ع)' }).click();
    await page.getByLabel('اختيار صنف الشراء 1').selectOption('p2');
    const none = await cost.inputValue();
    expect(none === '', `product without cost prefilled with ${none}`);
  },
);

let lost = true;
await scenario(
  'a sale draft and its idempotency key survive tab and section changes',
  {
    onWrite: async (_write, _writes, route) => {
      if (!lost) return false;
      lost = false;
      await route.abort('failed');
      return true;
    },
  },
  async ({ page, writes }) => {
    await salesTab(page, 'new-sale');
    const quantity = page.getByLabel('كمية الصنف 1');
    await quantity.fill('7');
    await page.click('#submitSaleBtn');
    await sleep(600);
    await page.click('[data-sales-tab="customers"]');
    await nav(page, 'dashboard');
    await salesTab(page, 'new-sale');
    const kept = await quantity.inputValue();
    expect(kept === '7', `draft quantity became ${kept}`);
    await page.click('#submitSaleBtn');
    await sleep(600);
    expect(writes.length === 2, `${writes.length} requests`);
    expect(writes[0].key && writes[0].key === writes[1].key, 'retry used a new idempotency key');
    await page.click('[data-sales-tab="new-sale"]');
    const after = await quantity.inputValue();
    expect(after === '2', `posted sale still in the form (quantity ${after})`);
  },
);

// The posted purchase moves the average cost; the next form must show the new one.
const restocked = [product('p1', 'صنف أول', 400, 'IQD')];
const recost = async () => {
  restocked[0].averageUnitCost = 450;
  return false;
};

await scenario('a posted purchase does not stay in the kept form', { products: restocked, onWrite: recost }, async ({ page, writes }) => {
  await purchasesTab(page, 'new-purchase');
  const quantity = page.getByLabel('كمية الشراء 1');
  await quantity.fill('25');
  await purchasesTab(page, 'invoices');
  await purchasesTab(page, 'new-purchase');
  expect((await quantity.inputValue()) === '25', 'purchase draft was lost');
  await page.click('#submitPurchaseBtn');
  await sleep(700);
  expect(writes.length === 1, `${writes.length} requests`);
  await page.click('[data-purchases-tab="new-purchase"]');
  const after = await quantity.inputValue();
  expect(after === '10', `form still holds ${after} after posting`);
  const cost = await page.getByLabel('تكلفة الوحدة 1').inputValue();
  expect(cost === '450', `next purchase is prefilled with the old cost ${cost}`);
});

await scenario('the report date matches the figures after leaving and returning', {}, async ({ page }) => {
  await nav(page, 'reports');
  await page.click('[data-sales-period="daily"]');
  await page.locator('#view-reports input[type="date"]').fill('2026-12-01');
  await sleep(500);
  await nav(page, 'dashboard');
  await nav(page, 'reports');
  const shown = await page.locator('#view-reports input[type="date"]').inputValue();
  expect(shown === '2026-12-01', `picker shows ${shown}`);
  const [download] = await Promise.all([page.waitForEvent('download'), page.click('[data-export-csv="sales-profit"]')]);
  expect(download.suggestedFilename().includes('2026-12-01'), `file is ${download.suggestedFilename()}`);
});

await scenario('a platform admin is not offered a blank new-invoice tab', { role: 'PlatformAdmin' }, async ({ page }) => {
  await nav(page, 'sales');
  await page.waitForSelector('[data-sales-tab="invoices"]');
  expect((await page.locator('[data-sales-tab="new-sale"]').count()) === 0, 'new-sale tab is shown');
});

await browser.close();
for (const r of results) console.log(`${r.ok ? 'PASS' : 'FAIL'}  ${r.name}${r.ok ? '' : `  (${r.detail})`}`);
console.log(`${results.filter((r) => r.ok).length}/${results.length} passed`);
process.exit(results.every((r) => r.ok) ? 0 : 1);
