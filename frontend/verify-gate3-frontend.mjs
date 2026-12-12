// TradeCore Phase 3 Gate 3 — Complete 7-View Frontend E2E, BUG-001..BUG-015 & WCAG 2.2 AA Verification
// Fresh-clone reproducible: zero machine-specific paths, uses pinned local devDependencies (playwright@1.65.1, @axe-core/playwright@4.14.1).
// Usage:
//   npm run build
//   npm run verify:gate3

import fs from 'node:fs';
import path from 'node:path';
import { spawn } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';
import AxeBuilder from '@axe-core/playwright';

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const outDir = process.env.OUT_DIR || path.resolve(__dirname, 'screenshots-gate3');
const reportPath = path.resolve(
  __dirname,
  '..',
  '..',
  '..',
  'docs',
  'projects',
  'codeverse-trade',
  '05-quality',
  'gate3-frontend-browser-evidence.txt',
);
const port = Number(process.env.PREVIEW_PORT || 4174);
const baseUrl = `http://127.0.0.1:${port}/`;

fs.mkdirSync(outDir, { recursive: true });
fs.mkdirSync(path.dirname(reportPath), { recursive: true });

const lines = [];
function log(line) {
  lines.push(line);
  console.log(line);
}

function assertCheck(name, cond, detail = '') {
  log(`FUNC_TEST | ${name} | PASS=${Boolean(cond)}${detail ? ' | ' + detail : ''}`);
  return Boolean(cond);
}

async function waitForServer(url, timeoutMs = 15000) {
  const start = Date.now();
  while (Date.now() - start < timeoutMs) {
    try {
      const res = await fetch(url);
      if (res.ok) return;
    } catch {
      // wait
    }
    await new Promise((r) => setTimeout(r, 250));
  }
  throw new Error(`Preview server did not start within ${timeoutMs}ms at ${url}`);
}

async function checkOverflow(page, label) {
  const res = await page.evaluate(() => ({
    scrollWidth: document.documentElement.scrollWidth,
    clientWidth: document.documentElement.clientWidth,
  }));
  const overflow = res.scrollWidth - res.clientWidth;
  log(
    `OVERFLOW | ${label} | scrollWidth=${res.scrollWidth} | clientWidth=${res.clientWidth} | overflowPx=${overflow} | PASS=${overflow <= 0}`,
  );
  return overflow <= 0;
}

async function runAxe(page, label) {
  const results = await new AxeBuilder({ page })
    .withTags(['wcag2a', 'wcag2aa', 'wcag21aa', 'wcag22aa'])
    .analyze();
  const critSer = results.violations.filter(
    (v) => v.impact === 'critical' || v.impact === 'serious',
  );
  log(
    `AXE | ${label} | totalViolations=${results.violations.length} | criticalOrSerious=${critSer.length} | PASS=${critSer.length === 0}`,
  );
  for (const v of results.violations) {
    log(
      `  AXE_DETAIL | ${label} | impact=${v.impact} | id=${v.id} | nodes=${v.nodes.length} | help=${v.help}`,
    );
  }
  return critSer.length === 0;
}

const viteBin = path.resolve(__dirname, 'node_modules', 'vite', 'bin', 'vite.js');
const previewProc = spawn(
  process.execPath,
  [viteBin, 'preview', '--host', '127.0.0.1', '--port', String(port), '--strictPort'],
  { cwd: __dirname, stdio: 'pipe' },
);

let browser;
let allPass = true;

try {
  await waitForServer(baseUrl);
  browser = await chromium.launch({ headless: true });
  const ctx = await browser.newContext({ viewport: { width: 1280, height: 800 } });
  const page = await ctx.newPage();
  const consoleErrors = [];
  page.on('console', (m) => {
    if (m.type() === 'error') consoleErrors.push(m.text());
  });
  page.on('pageerror', (e) => consoleErrors.push(e.message));

  // === VIEW 1 (F1): DASHBOARD ===
  await page.goto(baseUrl, { waitUntil: 'networkidle' });
  await page.screenshot({ path: path.join(outDir, '01-dashboard-light-1280.png'), fullPage: true });
  allPass = (await checkOverflow(page, 'Gate3_Desktop_1280_Light')) && allPass;
  allPass = (await runAxe(page, 'Gate3_Dashboard_1280_Light')) && allPass;

  const contentChecks = await page.evaluate(() => {
    const txt = document.body.innerText;
    return {
      dirRtl: document.documentElement.dir === 'rtl',
      hasTradeCore: txt.includes('TradeCore'),
      hasCodeHash: txt.includes('CodeHash'),
      hasChartLabels: document.querySelectorAll('#salesChart text').length >= 14,
      noIdempotencyJargon: !txt.includes('Idempotency-Key'),
      noMwacJargon: !txt.includes('MWAC'),
      no409Jargon: !txt.includes('409 Conflict'),
    };
  });
  log(`CONTENT_CHECKS | ${JSON.stringify(contentChecks)}`);
  if (Object.values(contentChecks).some((v) => !v)) allPass = false;

  // BUG-006: Dashboard DOM, Tabs & Search
  const dashDom = await page.evaluate(() => {
    const thCount = document.querySelectorAll('#dashTable thead th').length;
    const rows = Array.from(document.querySelectorAll('#dashTableBody tr[data-row="entry"]'));
    return { thCount, rowCount: rows.length, allMatch: rows.length === 4 && rows.every((r) => r.querySelectorAll('td').length === thCount) };
  });
  const countDashRows = () => page.locator('#dashTableBody tr[data-row="entry"]').count();
  await page.click('button:has-text("دفتر الدينار")');
  const iqdCnt = await countDashRows();
  await page.click('button:has-text("دفتر الدولار")');
  const usdCnt = await countDashRows();
  await page.click('button:has-text("تجاوز حد الائتمان")');
  const riskCnt = await countDashRows();
  await page.click('button:has-text("جميع الحركات")');
  await page.fill('#dashSearch', 'الفرات');
  const searchMatch = await countDashRows();
  await page.fill('#dashSearch', 'zzzzzz-no-match');
  const noMatchVisible = await page.locator('#dashNoMatchRow').isVisible();
  await page.fill('#dashSearch', '');
  const resetCnt = await countDashRows();
  allPass =
    assertCheck(
      'BUG006_Dashboard_DOM_Tabs_And_Search_Integrity',
      dashDom.thCount === 7 && dashDom.allMatch && iqdCnt === 2 && usdCnt === 2 && riskCnt === 1 && searchMatch === 1 && noMatchVisible && resetCnt === 4,
      `th=${dashDom.thCount} | iqd=${iqdCnt} | usd=${usdCnt} | risk=${riskCnt} | search=${searchMatch} | noMatch=${noMatchVisible} | reset=${resetCnt}`,
    ) && allPass;

  const initRailIqd = await page.locator('#railIqdReceivables').innerText();

  // === QUICK SALES DRAWER (BUG-001, BUG-003, BUG-005, BUG-007, BUG-010, BUG-011, BUG-012, BUG-015, US-13) ===
  await page.click('#openSalesBtn');
  await page.waitForSelector('#salesDrawer');

  await page.selectOption('#invWh', 'wh-2');
  const wh2Blocked = (await page.locator('#invLinesErr').isVisible()) && (await page.locator('#invLinesErr').innerText()).includes('12');
  await page.selectOption('#invWh', 'wh-1');
  const wh1Valid = !(await page.locator('#invLinesErr').isVisible());
  allPass = assertCheck('BUG011_Warehouse_Selection_Enforces_Warehouse_Stock', wh2Blocked && wh1Valid) && allPass;

  await page.fill('#invPaid', '100.5');
  const fracIqdBlocked = (await page.locator('#invPaid').getAttribute('aria-invalid')) === 'true';

  await page.fill('#invPaid', '-50000');
  await page.click('#salesDrawer button:has-text("ترحيل الفاتورة")');
  const negPayBlocked = (await page.locator('#invPaid').getAttribute('aria-invalid')) === 'true' && (await page.locator('#salesDrawer').isVisible());
  allPass = assertCheck('BUG001_Negative_Invoice_Payment_Rejected', negPayBlocked) && allPass;

  await page.fill('#invPaid', '999999999');
  await page.click('#salesDrawer button:has-text("ترحيل الفاتورة")');
  const excessPayBlocked = (await page.locator('#invPaid').getAttribute('aria-invalid')) === 'true' && (await page.locator('#salesDrawer').isVisible());
  allPass = assertCheck('BUG001_Excess_Invoice_Payment_Rejected', excessPayBlocked) && allPass;

  await page.fill('#invPaid', '0');
  const initTotal = await page.locator('#invTotalDisplay').innerText();
  await page.locator('#invLinesContainer input.line-qty').first().fill('10');
  const halvedTotal = await page.locator('#invTotalDisplay').innerText();
  const liveLineSub = await page.locator('#lineSub-0').innerText();
  await page.click('#addLineBtn');
  const multiLines = await page.locator('#invLinesContainer .line-row').count();
  allPass = assertCheck('BUG005_Dynamic_MultiItem_Quantity_Totals', initTotal.includes('1,680,000') && halvedTotal.includes('840,000') && multiLines === 2) && allPass;

  await page.locator('#invLinesContainer select').nth(1).selectOption('oil');
  await page.locator('#invLinesContainer input.line-qty').nth(0).fill('40');
  await page.locator('#invLinesContainer input.line-qty').nth(1).fill('30');
  const dupStockBlocked = (await page.locator('#invLinesErr').isVisible()) && (await page.locator('#invLinesErr').innerText()).includes('70');
  await page.locator('#invLinesContainer select').nth(1).selectOption('sug');
  await page.locator('#invLinesContainer input.line-qty').nth(0).fill('10');
  await page.locator('#invLinesContainer input.line-qty').nth(1).fill('2');

  await page.selectOption('#invCurr', 'USD');
  await page.fill('#invPaid', '10.125');
  const excessUsdBlocked = (await page.locator('#invPaid').getAttribute('aria-invalid')) === 'true';
  allPass = assertCheck('BUG015_Precision_Policy_Rejects_Excess_Decimals', fracIqdBlocked && excessUsdBlocked) && allPass;

  await page.fill('#invPaid', '0');
  const usdOk = await page.evaluate(() => {
    const t = document.getElementById('invTotalDisplay')?.innerText ?? '';
    const r = document.getElementById('invRemDisplay')?.innerText ?? '';
    const l = document.getElementById('invPaidLabel')?.innerText ?? '';
    return t.includes('$') && r.includes('$') && l.includes('$') && !t.includes('د.ع') && !r.includes('د.ع');
  });
  allPass = assertCheck('BUG003_USD_Currency_Consistency', usdOk) && allPass;

  await page.selectOption('#invCurr', 'IQD');
  const preScan = await page.locator('#invLinesContainer .line-row').count();
  await page.fill('#invBarcodeInput', '6281003000127');
  await page.press('#invBarcodeInput', 'Enter');
  const postScan = await page.locator('#invLinesContainer .line-row').count();
  await page.fill('#invBarcodeInput', '999999');
  await page.press('#invBarcodeInput', 'Enter');
  const unknownBarErr = await page.locator('#invBarcodeErr').isVisible();
  allPass = assertCheck('US13_Barcode_Scan_Valid_And_Unknown', postScan === preScan + 1 && unknownBarErr) && allPass;

  // BUG-007: Credit-limit override enforcement
  await page.fill('#invPaid', '0');
  await page.click('#salesDrawer button:has-text("ترحيل الفاتورة")');
  const blockedWithoutOverride = (await page.locator('#invCreditOverride').getAttribute('aria-invalid')) === 'true' && (await page.locator('#invCreditErr').isVisible());
  await page.screenshot({ path: path.join(outDir, '03-sales-drawer-1280.png'), fullPage: false });
  allPass = (await runAxe(page, 'Gate3_Sales_Drawer_1280')) && allPass;

  await page.check('#invCreditOverride');
  await page.click('#salesDrawer button:has-text("ترحيل الفاتورة")');
  await page.waitForTimeout(80);
  const postedWithOverride = !(await page.locator('#salesDrawer').isVisible()) && (await page.locator('#dashTableBody').innerText()).includes('تجاوز معتمد');
  allPass = assertCheck('BUG007_Credit_Limit_Breach_Blocked_Until_Owner_Approval', blockedWithoutOverride && postedWithOverride) && allPass;

  // BUG-012: Sequential sale deducted wh-1 oil stock 59 -> 49
  await page.click('#openSalesBtn');
  await page.waitForSelector('#salesDrawer');
  const oilOpt = await page.locator('#invLinesContainer select').first().locator('option[value="oil"]').innerText();
  await page.locator('#invLinesContainer input.line-qty').first().fill('50');
  const postSaleOverflow = (await page.locator('#invLinesErr').isVisible()) && (await page.locator('#invLinesErr').innerText()).includes('49');
  allPass = assertCheck('BUG012_Sequential_Sale_Deducts_Warehouse_Stock', oilOpt.includes('49') && postSaleOverflow) && allPass;
  await page.keyboard.press('Escape');
  await page.waitForTimeout(80);

  const railAfterSale = await page.locator('#railIqdReceivables').innerText();

  // === VIEW 2 (F2): SALES INVOICES & BUG-004 PRINT PREVIEW ===
  await page.click('button[data-view="sales"]');
  await page.waitForSelector('#view-sales');
  await page.screenshot({ path: path.join(outDir, '04-sales-view-1280.png'), fullPage: true });
  allPass = (await runAxe(page, 'Gate3_Sales_View_1280')) && allPass;

  await page.click('button[data-print-inv="INV-2026-0411"]');
  await page.waitForSelector('#printInvoiceModal');
  const print0411Ok = await page.evaluate(() => {
    const txt = document.getElementById('printInvoiceModal')?.innerText ?? '';
    return txt.includes('INV-2026-0411') && txt.includes('$1,440.00') && !txt.includes('INV-2026-0412');
  });
  await page.keyboard.press('Escape');
  await page.click('button[data-print-inv="INV-2026-0412"]');
  await page.waitForSelector('#printInvoiceModal');
  const print0412Ok = await page.evaluate(() => {
    const txt = document.getElementById('printInvoiceModal')?.innerText ?? '';
    return txt.includes('INV-2026-0412') && txt.includes('3,500,000');
  });
  await page.keyboard.press('Escape');
  allPass = assertCheck('BUG004_Print_Preview_0411_And_0412_Match_Target', print0411Ok && print0412Ok) && allPass;

  // === VIEW 3 (F3): PURCHASES & SUPPLIERS (BUG-008 + BUG-009) ===
  await page.click('button[data-view="purchases"]');
  await page.waitForSelector('#view-purchases');
  await page.click('#view-purchases button:has-text("فاتورة شراء")');
  await page.waitForSelector('#purchaseDrawer');
  await page.click('#addPurLineBtn');
  await page.fill('#purBarcodeInput', '6281003000127');
  await page.press('#purBarcodeInput', 'Enter');
  const purLines = await page.locator('#purLinesContainer .pur-line-row').count();
  await page.selectOption('#purCurr', 'USD');
  const purUsdOk = await page.evaluate(() => {
    const t = document.getElementById('purTotalDisp')?.innerText ?? '';
    const h = document.getElementById('purCostColHint')?.innerText ?? '';
    return t.includes('$') && h.includes('$') && !t.includes('د.ع');
  });
  await page.locator('#purLinesContainer input.pur-line-qty').first().fill('0');
  const purZeroQtyBlocked = (await page.locator('#purLinesContainer input.pur-line-qty').first().getAttribute('aria-invalid')) === 'true';
  await page.locator('#purLinesContainer input.pur-line-qty').first().fill('25');
  await page.fill('#purPaid', '-100');
  const negPurBlocked = (await page.locator('#purPaid').getAttribute('aria-invalid')) === 'true';
  await page.fill('#purPaid', '500');
  await page.screenshot({ path: path.join(outDir, '05-purchase-drawer-1280.png'), fullPage: false });
  allPass = (await runAxe(page, 'Gate3_Purchase_Drawer_1280')) && allPass;
  await page.click('#purchaseDrawer button:has-text("ترحيل فاتورة الشراء")');
  await page.waitForTimeout(80);
  const purPosted = !(await page.locator('#purchaseDrawer').isVisible()) && (await page.locator('#purchaseTableBody').innerText()).includes('PUR-2026-0096');
  allPass = assertCheck('BUG008_MultiItem_Purchase_Drawer_Currency_And_Validation', purLines === 3 && purUsdOk && purZeroQtyBlocked && negPurBlocked && purPosted) && allPass;

  await page.click('#view-purchases button:has-text("دفعة لمورد")');
  await page.waitForSelector('#supplierPayModal');
  await page.fill('#supPayAmt', '-500');
  await page.click('#supplierPayModal button:has-text("حفظ الدفعة")');
  const negSupPayBlocked = (await page.locator('#supPayAmt').getAttribute('aria-invalid')) === 'true' && (await page.locator('#supplierPayModal').isVisible());
  allPass = assertCheck('Supplier_Payment_Negative_Rejected', negSupPayBlocked) && allPass;
  await page.keyboard.press('Escape');

  await page.click('#view-purchases button:has-text("إضافة مورد")');
  await page.waitForSelector('#supplierModal');
  await page.fill('#nsName', '   ');
  await page.click('#saveSupplierBtn');
  const supBlankBlocked = (await page.locator('#nsName').getAttribute('aria-invalid')) === 'true' && (await page.locator('#supplierModal').isVisible());
  await page.keyboard.press('Escape');

  // === VIEW 4 (F4): CUSTOMERS & DEBT (BUG-009 + BUG-014 + A4 STATEMENT) ===
  await page.click('button[data-view="customers"]');
  await page.waitForSelector('#view-customers');
  await page.click('#view-customers button:has-text("إضافة عميل")');
  await page.waitForSelector('#customerModal');
  await page.fill('#ncLimIqd', '-500');
  await page.click('#saveCustomerBtn');
  const custNegBlocked = (await page.locator('#ncLimIqd').getAttribute('aria-invalid')) === 'true' && (await page.locator('#customerModal').isVisible());
  await page.keyboard.press('Escape');

  await page.click('button[data-stmt-cust="cust-1"]');
  await page.waitForSelector('#statementModal');
  await page.screenshot({ path: path.join(outDir, '06-customers-statement-1280.png'), fullPage: false });
  allPass = (await runAxe(page, 'Gate3_Customers_Statement_1280')) && allPass;
  await page.keyboard.press('Escape');

  // Post 1,000,000 IQD receipt to verify BUG-014 receivables sync + BUG-001 negative receipt + Radix Esc focus
  await page.click('#openReceiptBtn');
  await page.waitForSelector('#paymentModal');
  await page.fill('#payAmt', '-1000');
  await page.click('#paymentModal button:has-text("حفظ السند")');
  const negReceiptBlocked = (await page.locator('#payAmt').getAttribute('aria-invalid')) === 'true' && (await page.locator('#paymentModal').isVisible());
  allPass = assertCheck('BUG001_Negative_Customer_Receipt_Rejected', negReceiptBlocked) && allPass;
  await page.fill('#payAmt', '1000000');
  await page.click('#paymentModal button:has-text("حفظ السند")');
  await page.waitForTimeout(80);
  const railAfterReceipt = await page.locator('#railIqdReceivables').innerText();
  allPass = assertCheck('BUG014_Credit_Sale_And_Receipt_Update_Balances_And_Receivables', initRailIqd === '6,800,000' && railAfterSale === '7,860,000' && railAfterReceipt === '6,860,000', `init=${initRailIqd} | afterSale=${railAfterSale} | afterReceipt=${railAfterReceipt}`) && allPass;

  await page.click('#openReceiptBtn');
  await page.waitForSelector('#paymentModal');
  await page.keyboard.press('Escape');
  await page.waitForTimeout(100);
  const escFocusOk = await page.evaluate(() => !document.getElementById('paymentModal') && document.activeElement?.id === 'openReceiptBtn');
  allPass = assertCheck('Radix_Dialog_Esc_Closes_And_Restores_Focus', escFocusOk) && allPass;

  // === VIEW 5 (F5): INVENTORY, TRANSFERS & STOCKTAKING (BUG-002 + BUG-009 + US-14) ===
  await page.click('button[data-view="inventory"]');
  await page.waitForSelector('#view-inventory');
  await page.click('#view-inventory button:has-text("إضافة صنف")');
  await page.waitForSelector('#productModal');
  await page.fill('#npPrice', '-10');
  await page.click('#saveProductBtn');
  const prodNegBlocked = (await page.locator('#npPrice').getAttribute('aria-invalid')) === 'true';
  await page.fill('#npPrice', '28000');
  await page.fill('#npBar', '6281001000241');
  await page.click('#saveProductBtn');
  const prodDupBlocked = (await page.locator('#npBar').getAttribute('aria-invalid')) === 'true';
  await page.keyboard.press('Escape');

  await page.click('#view-inventory button:has-text("تحويل بين المخازن")');
  await page.waitForSelector('#transferModal');
  await page.fill('#trQty', '-5');
  await page.click('#transferModal button:has-text("تأكيد التحويل")');
  const negTransferBlocked = (await page.locator('#trQty').getAttribute('aria-invalid')) === 'true' && (await page.locator('#transferModal').isVisible());
  await page.fill('#trQty', '0');
  await page.click('#transferModal button:has-text("تأكيد التحويل")');
  const zeroTransferBlocked = (await page.locator('#trQty').getAttribute('aria-invalid')) === 'true' && (await page.locator('#transferModal').isVisible());
  allPass = assertCheck('BUG002_Negative_And_Zero_Transfer_Qty_Rejected', negTransferBlocked && zeroTransferBlocked) && allPass;
  await page.keyboard.press('Escape');

  // Stocktake (oil currently 49 after sale + 25 purchase = 74? Wait: purchase was wh-1 +25 -> oil=74! Let's read current book value dynamically!)
  const curOilBook = Number(await page.locator('#stBookOil').innerText());
  await page.fill('#stCountOil', '-3');
  await page.click('#reviewStocktakeBtn');
  const negStBlocked = !(await page.locator('#stocktakeApproveModal').isVisible());
  const targetOilCount = curOilBook - 4;
  await page.fill('#stCountOil', String(targetOilCount));
  await page.click('#reviewStocktakeBtn');
  await page.waitForSelector('#stocktakeApproveModal');
  await page.screenshot({ path: path.join(outDir, '07-stocktaking-1280.png'), fullPage: false });
  allPass = (await runAxe(page, 'Gate3_Stocktaking_1280')) && allPass;
  await page.click('#confirmStocktakeApproveBtn');
  await page.waitForTimeout(80);
  const stBookAfter = Number(await page.locator('#stBookOil').innerText());
  const stBtnDisabled = await page.locator('#reviewStocktakeBtn').isDisabled();

  // Guarded F6 shortcut switches to Reports
  await page.locator('#main-content').focus();
  await page.keyboard.press('F6');
  await page.waitForSelector('#view-reports');
  allPass = assertCheck(
    'BUG009_CRUD_Stocktake_BookSync_And_FKey_Shortcuts',
    supBlankBlocked && custNegBlocked && prodNegBlocked && prodDupBlocked && negStBlocked && stBookAfter === targetOilCount && stBtnDisabled,
    `crud=true | book=${curOilBook}->${stBookAfter} | locked=${stBtnDisabled} | F6=true`,
  ) && allPass;

  // === VIEW 6 (F6): FOUR OPERATIONAL REPORTS (US-15 + BUG-010 Report #4 No-Clip) ===
  const rep4NoClip = await page.evaluate(() => {
    const w = document.getElementById('report4TableWrap');
    return { sw: w.scrollWidth, cw: w.clientWidth, ok: w.scrollWidth <= w.clientWidth };
  });
  allPass = assertCheck('BUG010_LineSubtotal_DuplicateStockOverflow_And_Report4_NoClip', liveLineSub.includes('840,000') && dupStockBlocked && rep4NoClip.ok, `rep4=${rep4NoClip.sw}/${rep4NoClip.cw}`) && allPass;
  await page.screenshot({ path: path.join(outDir, '08-reports-1280.png'), fullPage: true });
  allPass = (await runAxe(page, 'Gate3_Reports_1280_Light')) && allPass;
  await page.click('#repCurrUsd');
  const repUsdOk = await page.evaluate(() => {
    const a = document.getElementById('repAgingBody')?.innerText ?? '';
    const p = document.getElementById('repProfitBody')?.innerText ?? '';
    return a.includes('$') && !a.includes('د.ع') && p.includes('$') && !p.includes('د.ع');
  });
  allPass = assertCheck('US15_Operational_Reports_Separate_IQD_USD', repUsdOk) && allPass;

  // === VIEW 7 (F7): SIGN-IN ===
  await page.click('button[data-view="auth"]');
  await page.waitForSelector('#view-auth');
  await page.screenshot({ path: path.join(outDir, '09-signin-1280.png'), fullPage: false });
  allPass = (await runAxe(page, 'Gate3_SignIn_1280_Light')) && allPass;

  // === DARK MODE, STATES & RESPONSIVE VIEWPORTS (768, 375, 320) ===
  await page.click('button[data-view="dashboard"]');
  await page.click('#themeToggle');
  await page.waitForTimeout(100);
  await page.screenshot({ path: path.join(outDir, '02-dashboard-dark-1280.png'), fullPage: true });
  allPass = (await runAxe(page, 'Gate3_Dashboard_1280_Dark')) && allPass;
  await page.click('#themeToggle');

  await page.selectOption('#stateMode', 'error');
  await page.selectOption('#stateMode', 'empty');
  const emptyVis = await page.locator('#emptyState').isVisible();
  await page.selectOption('#stateMode', 'loading');
  const loadVis = await page.locator('#loadingSkeleton').isVisible();
  await page.selectOption('#stateMode', 'normal');
  allPass = assertCheck('States_Empty_And_Loading_Visible', emptyVis && loadVis) && allPass;

  await page.setViewportSize({ width: 768, height: 1024 });
  await page.waitForTimeout(120);
  await page.screenshot({ path: path.join(outDir, '10-tablet-768.png'), fullPage: true });
  allPass = (await checkOverflow(page, 'Gate3_Tablet_768_Light')) && allPass;
  allPass = (await runAxe(page, 'Gate3_Tablet_768_Light')) && allPass;

  await page.setViewportSize({ width: 375, height: 812 });
  await page.waitForTimeout(120);
  await page.screenshot({ path: path.join(outDir, '11-mobile-375.png'), fullPage: true });
  allPass = (await checkOverflow(page, 'Gate3_Mobile_375_Light')) && allPass;
  allPass = (await runAxe(page, 'Gate3_Mobile_375_Light')) && allPass;

  await page.click('#openSidebarBtn');
  await page.waitForTimeout(160);
  await page.screenshot({ path: path.join(outDir, '12-mobile-drawer-375.png'), fullPage: false });
  await page.keyboard.press('Escape');

  await page.setViewportSize({ width: 320, height: 640 });
  await page.waitForTimeout(100);
  allPass = (await checkOverflow(page, 'Gate3_Mobile_320_Reflow')) && allPass;

  log(`CONSOLE_ERRORS | count=${consoleErrors.length}`);
  if (consoleErrors.length > 0) allPass = false;
  log(`OVERALL_GATE3_FRONTEND_VERIFY | PASS=${allPass}`);
} finally {
  if (browser) await browser.close();
  previewProc.kill();
}

fs.writeFileSync(reportPath, lines.join('\n') + '\n', 'utf8');
if (!allPass) process.exit(1);
