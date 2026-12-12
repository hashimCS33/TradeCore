import assert from 'node:assert/strict';
import fs from 'node:fs/promises';
import { chromium } from 'playwright';

const BASE_URL = process.env.TRADECORE_E2E_URL ?? 'http://127.0.0.1:5173';
// TEST-ONLY local credentials with env overrides
const OWNER_EMAIL = process.env.TRADECORE_SEED_OWNER_EMAIL ?? 'owner@tradecore.local';
const OWNER_PASSWORD = process.env.TRADECORE_SEED_OWNER_PASSWORD ?? 'TradeCore!Test123';

const pageErrors = [];
const serverErrors = [];
let allowSynthetic503 = false;

const browser = await chromium.launch({ headless: true });
const context = await browser.newContext({ viewport: { width: 1280, height: 800 } });
const page = await context.newPage();

page.on('pageerror', (err) => pageErrors.push(String(err)));
page.on('response', (res) => {
  const path = new URL(res.url()).pathname;
  if (res.status() === 503 && res.request().method() === 'POST' &&
    (path === '/api/v1/public/demo-requests' ||
      (allowSynthetic503 && (path.endsWith('/receipts') || /^\/api\/v1\/inventory\/stocktakes\/[^/]+\/approve$/.test(path))))) return;
  if (res.status() >= 500) serverErrors.push(`${res.status()} ${res.url()}`);
});

let passed = 0;
async function check(name, fn) {
  await fn();
  passed++;
  console.log(`  PASS [${passed}] ${name}`);
}

async function assertZeroOverflow(label) {
  for (const width of [1280, 768, 375]) {
    await page.setViewportSize({ width, height: 800 });
    const overflow = await page.evaluate(
      () => document.documentElement.scrollWidth - document.documentElement.clientWidth,
    );
    assert.ok(overflow <= 0, `${label} horizontal overflow at ${width}px: ${overflow}px`);
  }
  await page.setViewportSize({ width: 1280, height: 800 });
}

try {
  console.log(`=== TradeCore Refined Direction C + ADR-005 Full-Stack E2E (${BASE_URL}) ===`);

  await check('1. ADR-005 landing, unconfigured demo returns 503 and shows an error, 0px overflow', async () => {
    await page.goto(BASE_URL, { waitUntil: 'networkidle' });
    await page.waitForSelector('#view-landing', { timeout: 10000 });
    assert.equal(await page.locator('#view-dashboard').count(), 0);
    await assertZeroOverflow('Landing Page');

    // Request Demo modal submits live POST /api/v1/public/demo-requests with Arabic phone digits
    await page.click('#openDemoModalBtn');
    await page.waitForSelector('#demoDialog', { timeout: 5000 });
    await page.fill('#demoFullName', 'حسين علي');
    await page.fill('#demoCompany', 'مكتب النهرين التجاري');
    await page.fill('#demoCity', 'بغداد');
    await page.fill('#demoWarehouses', '٢');
    await page.fill('#demoPhone', '٠٧٧١٢٣٤٥٦٧٨');
    const [demoResp] = await Promise.all([
      page.waitForResponse((r) => r.url().includes('/api/v1/public/demo-requests') && r.request().method() === 'POST'),
      page.click('#submitDemoRequestBtn'),
    ]);
    assert.equal(demoResp.status(), 503);
    const problem = await demoResp.json();
    assert.equal(problem.status, 503);
    await page.waitForSelector('#demoErr', { timeout: 5000 });
    assert.equal(await page.locator('#demoSuccessBox').count(), 0);
    await page.keyboard.press('Escape');
  });

  await check('2. /login SignInView gates unauthenticated /app + invalid credentials return 401', async () => {
    await page.goto(`${BASE_URL}/app`, { waitUntil: 'networkidle' });
    await page.waitForSelector('#view-auth', { timeout: 10000 });
    assert.equal(await page.locator('#view-dashboard').count(), 0);

    await page.click('#view-auth button:has-text("العودة إلى الصفحة التعريفية")');
    await page.waitForSelector('#view-landing', { timeout: 5000 });
    await page.click('#goToLoginBtn');
    await page.waitForSelector('#view-auth', { timeout: 5000 });

    await page.fill('#loginEmail', OWNER_EMAIL);
    await page.fill('#loginPass', 'Wrong!Password999');
    await page.click('#view-auth button[type="submit"]');
    await page.waitForSelector('#loginErr', { timeout: 10000 });
  });

  await check('3. Valid Owner login sets HttpOnly cookie, loads live SQL Server data, zero web-storage tokens & zero cashbox UI', async () => {
    await page.fill('#loginEmail', OWNER_EMAIL);
    await page.fill('#loginPass', OWNER_PASSWORD);
    await page.click('#view-auth button[type="submit"]');
    await page.waitForSelector('#view-dashboard', { timeout: 15000 });

    const cookies = await context.cookies();
    const authCookie = cookies.find((c) => c.name === 'tradecore.auth');
    assert.ok(authCookie && authCookie.httpOnly === true, 'tradecore.auth must be HttpOnly');

    const storageKeys = await page.evaluate(() => ({
      local: Object.keys(window.localStorage),
      session: Object.keys(window.sessionStorage),
    }));
    assert.equal(storageKeys.local.length, 0);
    assert.equal(storageKeys.session.length, 0);

    const bodyTxt = await page.textContent('body');
    assert.ok(bodyTxt.includes('مخزن جميلة المركزي'));
    assert.ok(!bodyTxt.includes('صندوق د.ع') && !bodyTxt.includes('صندوق $'), 'Unapproved cashbox chips must not appear');
    assert.equal(await page.locator('#stateMode').count(), 0, 'Developer state dropdown must be removed');
    await assertZeroOverflow('Dashboard Workspace');
  });

  await check('4. Full-Canvas Sales Builder: Arabic digits (٣٥) retain focus, duplicate lines blocked, double-click sends 1 POST', async () => {
    await page.click('#openSalesBtn');
    await page.waitForSelector('#salesInvoiceBuilder', { timeout: 10000 });

    const qtyInput = page.locator('#invLinesContainer input[aria-label="كمية الصنف 1"]');
    await qtyInput.click();
    await qtyInput.fill('');
    await qtyInput.type('٣٥', { delay: 30 });
    assert.equal(await qtyInput.inputValue(), '٣٥', 'Typing Arabic digits must preserve input focus & value');

    // Add duplicate product line exceeding stock (35 + 40 > stock) -> blocked inline
    await page.click('#addInvLineBtn');
    const secondProdSelect = page.locator('#invLinesContainer select[aria-label="اختيار الصنف 2"]');
    const firstProdVal = await page.locator('#invLinesContainer select[aria-label="اختيار الصنف 1"]').inputValue();
    await secondProdSelect.selectOption(firstProdVal);
    await page.locator('#invLinesContainer input[aria-label="كمية الصنف 2"]').fill('40');
    await page.waitForSelector('#invLinesErr', { timeout: 5000 });
    assert.equal(await page.locator('#submitSaleBtn').isDisabled(), true);

    // Remove duplicate line and restore qty 2 with Arabic paid amount
    await page.locator('#invLinesContainer button[aria-label="حذف السطر"]').nth(1).click();
    await qtyInput.fill('٢');
    await page.fill('#invPaid', '١٠٠٠٠');

    let postCount = 0;
    page.on('request', (req) => {
      if (req.url().endsWith('/api/v1/sales-invoices') && req.method() === 'POST') postCount++;
    });

    const [saleResp] = await Promise.all([
      page.waitForResponse((r) => r.url().includes('/api/v1/sales-invoices') && r.request().method() === 'POST'),
      page.dblclick('#submitSaleBtn'),
    ]);
    assert.equal(saleResp.status(), 201);
    assert.equal(postCount, 1, 'Double-click must fire strictly 1 POST');
    const createdSale = await saleResp.json();
    assert.ok(createdSale.invoiceNumber);

    await page.reload({ waitUntil: 'networkidle' });
    await page.waitForSelector('#view-dashboard', { timeout: 15000 });
    assert.ok((await page.textContent('body')).includes(createdSale.invoiceNumber));
  });

  await check('5. Sales view displays pagination footer and processes live Sales Return', async () => {
    await page.click('button[data-view="sales"]');
    await page.click('button[data-sales-tab="invoices"]');
    await page.waitForSelector('#view-sales', { timeout: 10000 });
    assert.ok((await page.textContent('#view-sales')).includes('صفحة 1 من'));

    await page.click('#view-sales button:has-text("مرتجع بيع")');
    const [retResp] = await Promise.all([
      page.waitForResponse((r) => r.url().includes('/return') && r.request().method() === 'POST'),
      page.click('[role="dialog"] button:has-text("تأكيد")'),
    ]);
    assert.equal(retResp.status(), 200);
  });

  await check('6. Full-Canvas Purchase Builder + Void Purchase via paginated Purchases hub', async () => {
    await page.click('button[data-view="purchases"]');
    await page.click('button[data-purchases-tab="new-purchase"]');
    await page.waitForSelector('#purchaseInvoiceBuilder', { timeout: 10000 });

    const [purResp] = await Promise.all([
      page.waitForResponse((r) => r.url().includes('/api/v1/purchase-invoices') && r.request().method() === 'POST'),
      page.click('#submitPurchaseBtn'),
    ]);
    assert.equal(purResp.status(), 201);

    await page.waitForSelector('#view-purchases button:has-text("إلغاء الفاتورة")', { timeout: 10000 });
    assert.ok((await page.textContent('#view-purchases')).includes('صفحة 1 من'));
    await page.click('#view-purchases button:has-text("إلغاء الفاتورة")');
    const [voidResp] = await Promise.all([
      page.waitForResponse((r) => r.url().includes('/void') && r.request().method() === 'POST'),
      page.click('[role="dialog"] button:has-text("تأكيد")'),
    ]);
    assert.equal(voidResp.status(), 200);
  });

  await check('7. Record real Customer Receipt + verify live Customer Statement under Sales/Customers hub', async () => {
    await page.click('button[data-view="sales"]');
    await page.click('button[data-sales-tab="customers"]');
    await page.waitForSelector('#view-customers', { timeout: 10000 });

    await page.click('#view-customers button:has-text("تسجيل سند قبض")');
    await page.waitForSelector('#paymentModal', { timeout: 10000 });
    await page.fill('#payAmt', '٥٠٠٠٠');
    const [rcptResp] = await Promise.all([
      page.waitForResponse((r) => r.url().includes('/receipts') && r.request().method() === 'POST'),
      page.click('#paymentModal button:has-text("حفظ السند")'),
    ]);
    assert.equal(rcptResp.status(), 201);

    const [stmtResp] = await Promise.all([
      page.waitForResponse((r) => r.url().includes('/statement') && r.request().method() === 'GET'),
      page.click('#view-customers button:has-text("كشف حساب عميل")'),
    ]);
    assert.equal(stmtResp.status(), 200);
    await page.waitForSelector('#stmtBody tr', { timeout: 10000 });
    assert.ok((await page.locator('#stmtBody tr').count()) >= 2);
    await page.keyboard.press('Escape');
  });

  await check('8. Inventory Transfer + Stocktake Submit & Approve (US-14)', async () => {
    await page.click('button[data-view="inventory"]');
    await page.waitForSelector('#view-inventory', { timeout: 10000 });

    await page.click('#view-inventory button:has-text("تحويل بين المخازن")');
    await page.waitForSelector('[role="dialog"]', { timeout: 10000 });
    const [trfResp] = await Promise.all([
      page.waitForResponse((r) => r.url().includes('/inventory/transfers') && r.request().method() === 'POST'),
      page.click('[role="dialog"] button:has-text("تأكيد التحويل")'),
    ]);
    assert.equal(trfResp.status(), 201);

    await page.fill('#stCountOil', '58');
    await page.click('#reviewStocktakeBtn');
    await page.waitForSelector('#confirmStocktakeApproveBtn:not([disabled])', { timeout: 10000 });
    const [stResp] = await Promise.all([
      page.waitForResponse((r) => r.url().includes('/approve') && r.request().method() === 'POST'),
      page.click('#confirmStocktakeApproveBtn'),
    ]);
    assert.equal(stResp.status(), 200);

    // An approved historical count must not lock a new draft. Simulate a lost approval response.
    await page.waitForSelector('#stocktakeApproveModal', { state: 'hidden' });
    await page.fill('#stCountOil', '57');
    await page.click('#reviewStocktakeBtn');
    const approvalPath = '**/api/v1/inventory/stocktakes/*/approve';
    const approveRequests = [];
    await page.route(approvalPath, async (route) => {
      const request = route.request();
      approveRequests.push([request.url(), request.headers()['idempotency-key']]);
      if (approveRequests.length === 1) {
        const committed = await route.fetch();
        assert.equal(committed.status(), 200);
        await route.fulfill({ status: 503, json: { status: 503, title: 'Approval response lost' } });
      } else {
        await route.continue();
      }
    });
    allowSynthetic503 = true;
    await Promise.all([
      page.waitForResponse((r) => r.url().endsWith('/approve') && r.status() === 503),
      page.click('#confirmStocktakeApproveBtn'),
    ]);
    allowSynthetic503 = false;
    await page.getByText('Approval response lost', { exact: true }).waitFor();
    const [retried] = await Promise.all([
      page.waitForResponse((r) => r.url().endsWith('/approve') && r.status() === 200),
      page.click('#confirmStocktakeApproveBtn'),
    ]);
    assert.equal(retried.headers()['idempotent-replayed'], 'true');
    assert.ok(approveRequests[0][1]);
    assert.deepEqual(approveRequests[0], approveRequests[1]);
    await page.unroute(approvalPath);
    await page.waitForSelector('#stocktakeApproveModal', { state: 'hidden' });
  });

  await check('9. Live Operational Reports preserve all 4 reports (incl. Profit & Debt Aging) + real CSV download', async () => {
    await page.click('button[data-view="reports"]');
    await page.waitForSelector('#view-reports', { timeout: 10000 });
    const txt = await page.textContent('#view-reports');
    assert.ok(txt.includes('تقييم المخزون حسب المخزن'));
    assert.ok(txt.includes('أعمار ذمم العملاء'));
    assert.ok(txt.includes('مستحقات الموردين'));
    assert.ok(txt.includes('المبيعات وصافي الربح التقديري'));
    assert.ok(txt.includes('مخزن جميلة المركزي'));

    const [download] = await Promise.all([
      page.waitForEvent('download'),
      page.click('[data-export-csv="valuation"]'),
    ]);
    assert.ok(download.suggestedFilename().endsWith('.csv'));
    const csvPath = await download.path();
    assert.ok(csvPath);
    const bytes = await fs.readFile(csvPath, 'utf8');
    assert.ok(bytes.startsWith('\uFEFF'), 'CSV must start with UTF-8 BOM');
    assert.ok(bytes.includes('IQD') && bytes.includes('USD'));

    for (const period of ['daily', 'monthly']) {
      const selected = page.locator(`[data-sales-period="${period}"]`);
      const [response] = await Promise.all([
        page.waitForResponse((res) => {
          const url = new URL(res.url());
          return url.pathname === '/api/v1/reports/operational' && url.searchParams.get('salesPeriod') === period;
        }),
        selected.click(),
      ]);
      assert.equal(response.status(), 200);
      const referenceDate = new URL(response.url()).searchParams.get('date');
      assert.match(referenceDate, period === 'daily' ? /^\d{4}-\d{2}-\d{2}$/ : /^\d{4}-\d{2}$/);
      const report = await response.json();
      assert.equal(report.salesProfitPeriod, period);
      assert.equal(report.salesProfitReferenceDate, referenceDate);
      assert.equal(typeof report.salesProfitIqd.estimatedGrossProfit, 'number');
      assert.equal(typeof report.salesProfitUsd.estimatedGrossProfit, 'number');
      assert.equal(await selected.getAttribute('aria-pressed'), 'true');
    }
  });

  await check('10. Sales Invoice A4 Print modal & @media print hide topbar, strip shadows, preserve thead', async () => {
    await page.click('button[data-view="sales"]');
    await page.click('button[data-sales-tab="invoices"]');
    await page.waitForSelector('#view-sales', { timeout: 10000 });
    const [printResp] = await Promise.all([
      page.waitForResponse((r) => r.url().includes('/print') && r.request().method() === 'GET'),
      page.click('#salesTableBody button:has-text("طباعة A4")'),
    ]);
    assert.equal(printResp.status(), 200);
    await page.waitForSelector('#printInvoiceModal', { timeout: 10000 });
    assert.ok((await page.locator('#printInvLines tr').count()) >= 1);

    await page.emulateMedia({ media: 'print' });
    const printStyles = await page.evaluate(() => {
      const topbar = document.querySelector('#appTopbar');
      const modal = document.querySelector('#printInvoiceModal');
      const thead = document.querySelector('#printInvoiceModal thead');
      return {
        topbarDisplay: topbar ? getComputedStyle(topbar).display : '',
        modalShadow: modal ? getComputedStyle(modal).boxShadow : '',
        modalOverflow: modal ? getComputedStyle(modal).overflow : '',
        theadDisplay: thead ? getComputedStyle(thead).display : '',
      };
    });
    await page.emulateMedia({ media: 'screen' });
    await page.keyboard.press('Escape');

    assert.equal(printStyles.topbarDisplay, 'none');
    assert.equal(printStyles.modalShadow, 'none');
    assert.equal(printStyles.modalOverflow, 'visible');
    assert.equal(printStyles.theadDisplay, 'table-header-group');
  });

  await check('11. Product Edit (RowVersion PUT) and Soft-Archive (DELETE 204) work via Inventory UI', async () => {
    await page.click('button[data-view="inventory"]');
    await page.waitForSelector('#view-inventory', { timeout: 10000 });

    await page.click('#view-inventory button:has-text("+ إضافة صنف")');
    await page.waitForSelector('#productModal', { timeout: 10000 });
    const uniqueSuffix = Date.now().toString().slice(-5);
    await page.fill('#npName', `صنف اختبار أرشفة ${uniqueSuffix}`);
    await page.fill('#npSku', `TST-${uniqueSuffix}`);
    await page.fill('#npBar', '');
    await page.fill('#npPrice', '12000');
    await page.fill('#npUsdPrice', '8.25');
    const [createResp] = await Promise.all([
      page.waitForResponse((r) => r.url().endsWith('/api/v1/products') && r.request().method() === 'POST'),
      page.click('#saveProductBtn'),
    ]);
    assert.equal(createResp.status(), 201);
    const createdProd = await createResp.json();

    await page.waitForSelector(`[data-edit-prod="${createdProd.id}"]`, { timeout: 10000 });
    await page.click(`[data-edit-prod="${createdProd.id}"]`);
    await page.waitForSelector('#productModal', { timeout: 10000 });
    await page.fill('#npName', `صنف محدث ${uniqueSuffix}`);
    const [putResp] = await Promise.all([
      page.waitForResponse((r) => r.url().includes(`/api/v1/products/${createdProd.id}`) && r.request().method() === 'PUT'),
      page.click('#saveProductBtn'),
    ]);
    assert.equal(putResp.status(), 200);
    assert.ok((await page.textContent('#inventoryTableBody')).includes(`صنف محدث ${uniqueSuffix}`));

    await page.click(`[data-archive-prod="${createdProd.id}"]`);
    const [delResp] = await Promise.all([
      page.waitForResponse((r) => r.url().includes(`/api/v1/products/${createdProd.id}`) && r.request().method() === 'DELETE'),
      page.click('[role="dialog"] button:has-text("تأكيد")'),
    ]);
    assert.equal(delResp.status(), 204);
    await page.waitForFunction(
      (id) => !document.querySelector(`[data-archive-prod="${id}"]`),
      createdProd.id,
      { timeout: 10000 },
    );
  });

  await check('12. Retry after transient 503 reuses exact same Idempotency-Key header', async () => {
    const receiptKeys = [];
    let failFirst = true;
    await page.route('**/api/v1/customers/*/receipts', async (route) => {
      const hdrs = route.request().headers();
      if (hdrs['idempotency-key']) receiptKeys.push(hdrs['idempotency-key']);
      if (failFirst) {
        failFirst = false;
        await route.fulfill({
          status: 503,
          contentType: 'application/problem+json',
          body: JSON.stringify({ status: 503, title: 'Transient Error', detail: 'Temporary network interruption' }),
        });
        return;
      }
      await route.continue();
    });

    await page.click('button[data-view="sales"]');
    await page.click('button[data-sales-tab="customers"]');
    await page.waitForSelector('#view-customers', { timeout: 10000 });
    await page.click('#view-customers button:has-text("تسجيل سند قبض")');
    await page.waitForSelector('#paymentModal', { timeout: 10000 });
    await page.fill('#payAmt', '25000');

    allowSynthetic503 = true;
    await Promise.all([
      page.waitForResponse((r) => r.url().includes('/receipts') && r.status() === 503),
      page.click('#paymentModal button:has-text("حفظ السند")'),
    ]);
    allowSynthetic503 = false;
    assert.equal(await page.locator('#paymentModal').count(), 1);

    const [retryResp] = await Promise.all([
      page.waitForResponse((r) => r.url().includes('/receipts') && r.status() === 201),
      page.click('#paymentModal button:has-text("حفظ السند")'),
    ]);
    assert.equal(retryResp.status(), 201);
    await page.locator('#paymentModal').waitFor({ state: 'hidden', timeout: 15000 });
    await page.unroute('**/api/v1/customers/*/receipts');
    assert.equal(receiptKeys.length, 2);
    assert.equal(receiptKeys[0], receiptKeys[1], 'Retry must send identical Idempotency-Key');
  });

  await check('13. Purchase status transitions to PartiallySold after subsequent sale', async () => {
    await page.click('button[data-view="purchases"]');
    await page.click('button[data-purchases-tab="new-purchase"]');
    await page.waitForSelector('#purchaseInvoiceBuilder', { timeout: 10000 });
    const [purResp] = await Promise.all([
      page.waitForResponse((r) => r.url().endsWith('/api/v1/purchase-invoices') && r.request().method() === 'POST'),
      page.click('#submitPurchaseBtn'),
    ]);
    assert.equal(purResp.status(), 201);
    const createdPur = await purResp.json();
    await page.waitForSelector('#purchaseTableBody', { timeout: 10000 });
    assert.ok((await page.textContent('#purchaseTableBody')).includes(createdPur.invoiceNumber));
    assert.ok((await page.textContent('#purchaseTableBody')).includes('لم يُبع منها بعد'));

    await page.click('#openSalesBtn');
    await page.waitForSelector('#salesInvoiceBuilder', { timeout: 10000 });
    const [saleResp] = await Promise.all([
      page.waitForResponse((r) => r.url().endsWith('/api/v1/sales-invoices') && r.request().method() === 'POST'),
      page.click('#submitSaleBtn'),
    ]);
    assert.equal(saleResp.status(), 201);

    await page.click('button[data-view="purchases"]');
    await page.click('button[data-purchases-tab="invoices"]');
    await page.waitForSelector('#purchaseTableBody', { timeout: 10000 });
    const rowText = await page.locator(`#purchaseTableBody tr:has-text("${createdPur.invoiceNumber}")`).textContent();
    assert.ok(rowText && rowText.includes('تم بيع جزء منها'), `Expected PartiallySold badge, got: ${rowText}`);
    assert.ok(rowText.includes('مرتجع / إشعار دائن'));
  });

  await check('14. Logout immediately revokes cookie (Zero-TTL 401)', async () => {
    const [logoutResp] = await Promise.all([
      page.waitForResponse((r) => r.url().includes('/api/v1/auth/logout') && r.request().method() === 'POST'),
      page.click('#logoutBtn'),
    ]);
    assert.equal(logoutResp.status(), 204);
    await page.waitForSelector('#view-auth', { timeout: 10000 });

    const meStatus = await page.evaluate(async () => {
      const r = await fetch('/api/v1/auth/me', { credentials: 'include' });
      return r.status;
    });
    assert.equal(meStatus, 401);
  });

  await check('15. Role-Based Navigation hides Purchases hub for SalesClerk & server enforces Arabic 403', async () => {
    const clerkEmail = process.env.TRADECORE_SEED_CLERK_EMAIL ?? 'clerk@tradecore.local';
    await page.fill('#loginEmail', clerkEmail);
    await page.fill('#loginPass', OWNER_PASSWORD);
    await page.click('#view-auth button[type="submit"]');
    await page.waitForSelector('#view-dashboard', { timeout: 15000 });

    const topbarTxt = await page.textContent('#appTopbar');
    assert.ok(topbarTxt.includes('موظف المبيعات'), 'Topbar must show Arabic role label');
    assert.equal(await page.locator('button[data-view="purchases"]').count(), 0, 'Purchases hub must be hidden for SalesClerk');

    await page.click('button[data-view="inventory"]');
    await page.waitForSelector('#view-inventory', { timeout: 10000 });
    assert.equal(await page.locator('#view-inventory button:has-text("+ إضافة صنف")').count(), 0);

    const api403 = await page.evaluate(async () => {
      const csrfRes = await fetch('/api/v1/auth/csrf', { credentials: 'include' });
      const { csrfToken } = await csrfRes.json();
      const res = await fetch('/api/v1/products', {
        method: 'POST',
        credentials: 'include',
        headers: { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': csrfToken },
        body: JSON.stringify({
          sku: 'CLERK-FORBID',
          name: 'Blocked',
          uom: 'Box',
          iqdPrice: 1000,
          usdPrice: 1,
          initialUnitCost: 500,
          costCurrencyCode: 'IQD',
        }),
      });
      return { status: res.status, text: await res.text() };
    });
    assert.equal(api403.status, 403);
    assert.ok(api403.text.includes('غير مصرح بالوصول'));
    assert.equal(pageErrors.length, 0, `Page errors: ${pageErrors.join('; ')}`);
    assert.equal(serverErrors.length, 0, `Server 5xx errors: ${serverErrors.join('; ')}`);
  });

  console.log(`\nALL ${passed}/${passed} REFINED DIRECTION C + ADR-005 FULL-STACK E2E CHECKS PASSED.`);
} finally {
  await browser.close();
}
