// Regression check for workspace reload behaviour. Mocked API; run against a built preview.
//   npm run build && npx vite preview --port 4399
//   TRADECORE_UI_URL=http://127.0.0.1:4399 node tests/workspace-refresh.mjs
import { chromium } from 'playwright';

const BASE = process.env.TRADECORE_UI_URL ?? 'http://127.0.0.1:4399';
const results = [];
const check = (name, ok, detail = '') => results.push({ name, ok: Boolean(ok), detail });
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

const server = { tenant: 'A', stockChanged: false, authed: true, delayPage2: 0, delayDaily: 0 };
let log = [];

const user = () => ({ userId: `u${server.tenant}`, tenantId: server.tenant, email: 'o@example.com', fullName: `Owner ${server.tenant}`, role: 'Owner' });
const product = (n, qty, version) => ({
  id: `p${n}`, sku: `SKU-${n}`, barcode: null, name: `صنف ${n}`, uom: 'قطعة', iqdPrice: 1000, usdPrice: 1,
  reorderLevel: 1, costCurrencyCode: 'IQD', averageUnitCost: 500, totalStock: qty,
  warehouseStock: { w1: qty, w2: 0 }, warehouseStockVersions: { w1: version, w2: 'v0' }, rowVersion: 'r1',
});
const profit = (currencyCode, netSales) => ({ currencyCode, invoiceCount: 0, grossSales: netSales, returnsTotal: 0, netSales, estimatedCogs: 0, estimatedGrossProfit: 0 });

async function handle(route) {
  const url = new URL(route.request().url());
  const path = url.pathname.replace('/api/v1', '');
  const tenant = server.tenant;
  log.push(`${route.request().method()} ${path}${url.search}`);
  const send = (body, status = 200) => route.fulfill({ status, contentType: 'application/json', body: JSON.stringify(body) });
  const paged = (items) => ({ items, page: Number(url.searchParams.get('page') ?? 1), pageSize: 50, totalCount: 150, totalPages: 3 });

  if (path === '/auth/me') return server.authed ? send(user()) : send({}, 401);
  if (path === '/auth/csrf') return send({ csrfToken: 'x' });
  if (path === '/auth/logout') { server.authed = false; return route.fulfill({ status: 204 }); }
  if (path === '/auth/login') { server.authed = true; server.tenant = 'B'; return send({ user: user(), csrfToken: 'y' }); }
  if (path === '/customers/receipts' || path.endsWith('/receipts')) { server.stockChanged = true; return send({ ledgerEntryId: 'l', amount: 1, runningBalance: 0 }); }
  if (path === '/warehouses') return send([{ id: 'w1', name: 'الرئيسي' }, { id: 'w2', name: 'الكرخ' }]);
  if (path === '/products') {
    const c = server.stockChanged;
    return send([product(1, c ? 90 : 100, c ? 'v2' : 'v1'), product(2, c ? 45 : 50, c ? 'v2' : 'v1')]);
  }
  if (path === '/customers') return send([{ id: 'c1', name: `زبون ${tenant}`, city: 'بغداد', iqdCreditLimit: 9e6, usdCreditLimit: 100, balanceIqd: 500000, balanceUsd: 0 }]);
  if (path === '/suppliers') return send([]);
  if (path === '/purchase-invoices') return send(paged([]));
  if (path === '/sales-invoices') {
    const page = url.searchParams.get('page');
    const body = paged([{ id: `s${page}`, invoiceNumber: `INV-${tenant}-${page}`, customerId: 'c1', warehouseId: 'w1', currencyCode: 'IQD', totalAmount: 1000, paidAmount: 0, remainingAmount: 1000, creditOverrideApproved: false, isReturned: false, createdAtUtc: '2026-12-01T00:00:00Z' }]);
    if (page === '2') await sleep(server.delayPage2);
    return send(body);
  }
  if (path === '/dashboard') return send({ totalSalesIqd: 0, totalSalesUsd: 0, totalReceivablesIqd: 0, totalReceivablesUsd: 0, totalPayablesIqd: 0, totalPayablesUsd: 0, lowStockCount: 0, productCount: 2, warehouseCount: 2, weeklySales: [] });
  if (path === '/reports/operational') {
    const period = url.searchParams.get('salesPeriod') ?? 'all';
    if (period === 'daily') await sleep(server.delayDaily);
    const net = { all: 111, daily: 222, monthly: 333 }[period];
    return send({ warehouseValuations: [], customerAgingIqd: [], customerAgingUsd: [], supplierPayables: [], salesProfitIqd: profit('IQD', net), salesProfitUsd: profit('USD', net), generatedAtUtc: '2026-12-01T00:00:00Z', salesProfitPeriod: period });
  }
  return send([]);
}

const browser = await chromium.launch();
const context = await browser.newContext({ viewport: { width: 1280, height: 900 } });
const page = await context.newPage();
const pageErrors = [];
page.on('pageerror', (e) => pageErrors.push(e.message));
await page.route('**/api/**', handle);

const settle = () => sleep(900);
const counts = {};
const measure = async (name, action) => {
  log = [];
  await action();
  await settle();
  const me = log.filter((l) => l.includes('/auth/me')).length;
  counts[name] = { total: log.length, authMe: me, requests: log };
};
const nav = (id) => page.click(`[data-view="${id}"]`);
const submitReceipt = async () => {
  await page.click('#openReceiptBtn');
  await page.getByRole('button', { name: 'حفظ السند' }).click();
};
const value = async (selector) => ((await page.locator(selector).count()) ? page.inputValue(selector) : '(unmounted)');
const run = async (name, fn) => {
  try { await fn(); } catch (e) { check(name, false, e.message.split('\n')[0]); }
};

await measure('initialLoad', () => page.goto(`${BASE}/app`));

await run('pagination', async () => {
  await nav('sales');
  await measure('salesPageChange', () => page.getByRole('button', { name: 'التالي' }).click());
  check('page change sends one batch of 8', counts.salesPageChange.total === 8, `${counts.salesPageChange.total} requests`);
  check('page change does not recheck the session', counts.salesPageChange.authMe === 0, `${counts.salesPageChange.authMe} /auth/me`);
});

await run('stocktake', async () => {
  await nav('inventory');
  await page.fill('[data-stocktake-prod="p1"]', '97');
  await measure('receiptSave', submitReceipt);
  check('receipt save sends 1 write and one batch of 8', counts.receiptSave.requests.filter((r) => !r.includes('csrf')).length === 9, `${counts.receiptSave.total} requests`);
  const edited = await value('[data-stocktake-prod="p1"]');
  check('edited count survives refresh', edited === '97', edited);
  const untouched = await value('[data-stocktake-prod="p2"]');
  check('untouched count follows new stock', untouched === '45', untouched);
  check('stale book stock is flagged', await page.locator('#stConflict').count() === 1);
  await nav('dashboard');
  await nav('inventory');
  const back = await value('[data-stocktake-prod="p1"]');
  check('edited count survives leaving the section', back === '97', back);
  if (await page.locator('#stRecountBtn').count()) {
    await page.click('#stRecountBtn');
    check('recount takes the new book stock', (await value('[data-stocktake-prod="p1"]')) === '90' && (await page.locator('#stConflict').count()) === 0);
  } else check('recount takes the new book stock', false, 'no recount control');
});

await run('reports', async () => {
  await nav('reports');
  server.delayDaily = 1500;
  await page.click('[data-sales-period="daily"]');
  await page.click('[data-sales-period="monthly"]');
  await sleep(2000);
  server.delayDaily = 0;
  const text = await page.locator('#view-reports').innerText();
  check('slow older report response is ignored', text.includes('333') && !text.includes('222'));
  await measure('receiptSaveOnReports', submitReceipt);
  const refetch = counts.receiptSaveOnReports.requests.find((r) => r.includes('/reports/operational'));
  check('refresh keeps the selected report period', refetch?.includes('salesPeriod=monthly'), refetch);
});

await run('tenant race', async () => {
  await nav('sales');
  server.delayPage2 = 2500;
  await page.getByRole('button', { name: 'التالي' }).click();
  await sleep(200);
  if (!(await page.locator('#logoutBtn').count())) {
    server.delayPage2 = 0;
    check('late response from previous tenant is ignored', false, 'app unmounted while paging');
    return;
  }
  await page.click('#logoutBtn');
  await page.fill('#loginEmail', 'b@example.com');
  await page.fill('#loginPass', 'password-b');
  server.delayPage2 = 0;
  await page.locator('#view-auth button[type="submit"]').click();
  await sleep(3500);
  await nav('sales');
  const body = await page.locator('#main-content').innerText();
  check('late response from previous tenant is ignored', body.includes('INV-B-1') && !body.includes('INV-A-'), body.match(/INV-[AB]-\d/g)?.join(' '));
});

check('no page errors', pageErrors.length === 0, pageErrors.join('; '));
await browser.close();

for (const [name, c] of Object.entries(counts)) console.log(`${name}: ${c.total} requests, ${c.authMe} x /auth/me`);
for (const r of results) console.log(`${r.ok ? 'PASS' : 'FAIL'}  ${r.name}${r.detail && !r.ok ? ` [${r.detail}]` : ''}`);
console.log(`${results.filter((r) => r.ok).length}/${results.length} passed`);
process.exitCode = results.every((r) => r.ok) ? 0 : 1;
