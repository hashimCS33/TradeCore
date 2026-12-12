// Duplicate-submission check for the customer, supplier and product forms. Mocked API; run against a built preview.
//   TRADECORE_UI_URL=http://127.0.0.1:4399 node tests/duplicate-submit.mjs
import { chromium } from 'playwright';

const BASE = process.env.TRADECORE_UI_URL ?? 'http://127.0.0.1:4399';
const results = [];
const check = (name, ok, detail = '') => results.push({ name, ok: Boolean(ok), detail });
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

let writes = [];
let fail = false;
const rows = {
  customers: [{ id: 'c1', name: 'زبون', city: 'بغداد', iqdCreditLimit: 1, usdCreditLimit: 1, balanceIqd: 0, balanceUsd: 0 }],
  suppliers: [{ id: 's1', name: 'مورد', contact: 'x', balanceIqd: 0, balanceUsd: 0 }],
  products: [{ id: 'p1', sku: 'A1', barcode: null, name: 'صنف', uom: 'قطعة', iqdPrice: 1000, usdPrice: 1, reorderLevel: 1, costCurrencyCode: 'IQD', averageUnitCost: 1, totalStock: 1, warehouseStock: { w1: 1 }, warehouseStockVersions: { w1: 'v' }, rowVersion: 'r' }],
};

const browser = await chromium.launch();
const page = await browser.newPage({ viewport: { width: 1280, height: 900 } });
await page.route('**/api/**', async (route) => {
  const request = route.request();
  const path = new URL(request.url()).pathname.replace('/api/v1', '');
  const send = (body, status = 200) => route.fulfill({ status, contentType: 'application/json', body: JSON.stringify(body) });
  if (path === '/auth/me') return send({ userId: 'u', tenantId: 't', email: 'o@x', fullName: 'O', role: 'Owner' });
  if (path === '/auth/csrf') return send({ csrfToken: 'x' });
  if (request.method() !== 'GET') {
    writes.push({ method: request.method(), path, key: request.headers()['idempotency-key'] });
    await sleep(700);
    return fail ? send({ title: 'x', detail: 'failed' }, 500) : send({ id: 'n', name: 'n' }, 201);
  }
  if (path === '/dashboard') return send({ totalSalesIqd: 0, totalSalesUsd: 0, totalReceivablesIqd: 0, totalReceivablesUsd: 0, totalPayablesIqd: 0, totalPayablesUsd: 0, lowStockCount: 0, productCount: 1, warehouseCount: 1, weeklySales: [] });
  if (path.endsWith('invoices')) return send({ items: [], page: 1, pageSize: 50, totalCount: 0, totalPages: 0 });
  if (path.startsWith('/reports')) return send({ warehouseValuations: [], customerAgingIqd: [], customerAgingUsd: [], supplierPayables: [], salesProfitIqd: {}, salesProfitUsd: {} });
  if (path === '/warehouses') return send([{ id: 'w1', name: 'الرئيسي' }]);
  return send(rows[path.slice(1)] ?? []);
});
await page.goto(`${BASE}/app`);

const nav = (id) => page.click(`[data-view="${id}"]`);
const forms = [
  { name: 'customer', save: '#saveCustomerBtn', field: '#ncName', async add() { await nav('sales'); await page.getByText('ذمم العملاء والتحصيل', { exact: true }).first().click(); await page.getByRole('button', { name: '+ إضافة عميل' }).click(); }, edit: '[data-edit-cust="c1"]' },
  { name: 'supplier', save: '#saveSupplierBtn', field: '#nsName', async add() { await nav('purchases'); await page.getByRole('button', { name: /الموردون|الموردين/ }).last().click(); await page.getByRole('button', { name: /مورد/ }).filter({ hasText: '+' }).filter({ hasNotText: 'دفعة' }).click(); }, edit: '[data-edit-sup="s1"]' },
  { name: 'product', save: '#saveProductBtn', field: '#npName', async add() { await nav('inventory'); await page.getByRole('button', { name: '+ إضافة صنف' }).click(); }, edit: '[data-edit-prod="p1"]' },
];

// Three clicks in one task: React has not re-rendered, so a disabled attribute cannot help yet.
const burst = async (selector) => {
  writes = [];
  await page.evaluate((s) => { const button = document.querySelector(s); button.click(); button.click(); button.click(); }, selector);
};
const done = () => sleep(1500);

for (const form of forms) {
  try {
    fail = true;
    await form.add();
    await burst(form.save);
    await sleep(150);
    check(`${form.name}: save is disabled while sending`, await page.locator(form.save).isDisabled());
    await done();
    check(`${form.name}: 3 clicks send 1 request`, writes.length === 1, `${writes.length}`);
    const key = writes[0]?.key;
    check(`${form.name}: create carries an Idempotency-Key`, Boolean(key));

    await burst(form.save);
    await done();
    check(`${form.name}: retry after failure reuses the key`, key && writes.length === 1 && writes[0].key === key);

    await page.fill(form.field, 'اسم مختلف');
    await burst(form.save);
    await done();
    check(`${form.name}: changed data gets a new key`, writes[0]?.key && writes[0].key !== key);

    fail = false;
    const lastKey = writes[0]?.key;
    await burst(form.save);
    await done();
    await form.add();
    await page.fill(form.field, 'اسم مختلف');
    await burst(form.save);
    await done();
    check(`${form.name}: an intentional new entry after success gets a new key`, writes[0]?.key && writes[0].key !== lastKey);

    fail = true;
    await page.click(form.edit);
    await burst(form.save);
    await done();
    check(`${form.name}: 3 clicks on edit send 1 update`, writes.length === 1 && writes[0].method === 'PUT', `${writes.length}`);
    await page.keyboard.press('Escape');
  } catch (error) {
    check(`${form.name}: flow`, false, error.message.split('\n')[0]);
    await page.keyboard.press('Escape');
  }
}

await browser.close();
for (const r of results) console.log(`${r.ok ? 'PASS' : 'FAIL'}  ${r.name}${r.detail && !r.ok ? ` [${r.detail}]` : ''}`);
console.log(`${results.filter((r) => r.ok).length}/${results.length} passed`);
process.exitCode = results.every((r) => r.ok) ? 0 : 1;
