// TradeCore Phase 3 Pilot Page — Real Browser Functional, Regression, Sequential State & WCAG 2.2 AA Verification
// Fresh-clone reproducible: zero machine-specific paths, uses pinned local devDependencies (playwright@1.65.1, @axe-core/playwright@4.14.1).
// Usage:
//   npm run build
//   npm run verify:pilot

import fs from 'node:fs';
import path from 'node:path';
import { spawn } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';
import AxeBuilder from '@axe-core/playwright';

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const outDir = process.env.OUT_DIR || path.resolve(__dirname, 'screenshots-pilot');
const reportPath = path.resolve(
  __dirname,
  '..',
  '..',
  '..',
  'docs',
  'projects',
  'codeverse-trade',
  '05-quality',
  'phase3-pilot-browser-evidence.txt',
);
const port = Number(process.env.PREVIEW_PORT || 4173);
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
      // retry until ready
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

  await page.goto(baseUrl, { waitUntil: 'networkidle' });
  await page.screenshot({ path: path.join(outDir, '01-pilot-desktop-light-1280.png'), fullPage: true });
  allPass = (await checkOverflow(page, 'Pilot_Desktop_1280_Light')) && allPass;
  allPass = (await runAxe(page, 'Pilot_Desktop_1280_Light')) && allPass;

  // Content & Terminology Checks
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

  // === BUG-006: Dashboard DOM, Tab Filter & Live Search Integrity ===
  const dashDom = await page.evaluate(() => {
    const thCount = document.querySelectorAll('#dashTable thead th').length;
    const rows = Array.from(document.querySelectorAll('#dashTableBody tr[data-row="entry"]'));
    const allCellsMatch = rows.length === 4 && rows.every((r) => r.querySelectorAll('td').length === thCount);
    return { thCount, rowCount: rows.length, allCellsMatch };
  });
  const countRows = () => page.locator('#dashTableBody tr[data-row="entry"]').count();
  await page.click('button:has-text("دفتر الدينار")');
  const iqdCount = await countRows();
  await page.click('button:has-text("دفتر الدولار")');
  const usdCount = await countRows();
  await page.click('button:has-text("تجاوز حد الائتمان")');
  const riskCount = await countRows();
  await page.click('button:has-text("جميع الحركات")');
  await page.fill('#dashSearch', 'الفرات');
  const searchMatch = await countRows();
  await page.fill('#dashSearch', 'zzzzzz-no-match');
  const noMatchVisible = await page.locator('#dashNoMatchRow').isVisible();
  await page.fill('#dashSearch', '');
  const resetCount = await countRows();
  allPass =
    assertCheck(
      'BUG006_Dashboard_DOM_Tabs_And_Search_Integrity',
      dashDom.thCount === 7 &&
        dashDom.allCellsMatch &&
        iqdCount === 2 &&
        usdCount === 2 &&
        riskCount === 1 &&
        searchMatch === 1 &&
        noMatchVisible &&
        resetCount === 4,
      `th=${dashDom.thCount} | rows=${dashDom.rowCount} | iqd=${iqdCount} | usd=${usdCount} | risk=${riskCount} | searchMatch=${searchMatch} | noMatch=${noMatchVisible} | reset=${resetCount}`,
    ) && allPass;

  // Record initial sidebar IQD receivables before sales/receipts (BUG-014)
  const initialRailIqd = await page.locator('#railIqdReceivables').innerText();

  // === BUG-001, BUG-003, BUG-005, BUG-007, BUG-010, BUG-011, BUG-012, BUG-015 & US-13 via Radix Sales Sheet ===
  await page.click('#openSalesBtn');
  await page.waitForSelector('#salesDrawer');

  // BUG-011: Switching warehouse to wh-2 (oil stock = 12) blocks default qty 20
  await page.selectOption('#invWh', 'wh-2');
  const wh2Blocked =
    (await page.locator('#invLinesErr').isVisible()) &&
    (await page.locator('#invLinesErr').innerText()).includes('12');
  await page.selectOption('#invWh', 'wh-1');
  const wh1Valid = !(await page.locator('#invLinesErr').isVisible());
  allPass =
    assertCheck(
      'BUG011_Warehouse_Selection_Enforces_Warehouse_Stock',
      wh2Blocked && wh1Valid,
      `wh2Qty20Blocked=${wh2Blocked} | wh1Qty20Valid=${wh1Valid}`,
    ) && allPass;

  // BUG-015: Fractional IQD payment rejected
  await page.fill('#invPaid', '100.5');
  const fracIqdBlocked =
    (await page.locator('#invPaid').getAttribute('aria-invalid')) === 'true' &&
    (await page.locator('#invPaidErr').innerText()).includes('أعداداً صحيحة');

  // BUG-001: Negative & Excess payment rejected
  await page.fill('#invPaid', '-50000');
  await page.click('#salesDrawer button:has-text("ترحيل الفاتورة")');
  const negPayBlocked =
    (await page.locator('#invPaid').getAttribute('aria-invalid')) === 'true' &&
    (await page.locator('#salesDrawer').isVisible());
  allPass = assertCheck('BUG001_Negative_Invoice_Payment_Rejected', negPayBlocked, 'input=-50000') && allPass;

  await page.fill('#invPaid', '999999999');
  await page.click('#salesDrawer button:has-text("ترحيل الفاتورة")');
  const excessPayBlocked =
    (await page.locator('#invPaid').getAttribute('aria-invalid')) === 'true' &&
    (await page.locator('#salesDrawer').isVisible());
  allPass = assertCheck('BUG001_Excess_Invoice_Payment_Rejected', excessPayBlocked, 'input=999999999') && allPass;

  await page.fill('#invPaid', '0');
  const initTotal = await page.locator('#invTotalDisplay').innerText();
  await page.locator('#invLinesContainer input.line-qty').first().fill('10');
  const halvedTotal = await page.locator('#invTotalDisplay').innerText();
  const liveLineSub = await page.locator('#lineSub-0').innerText();
  await page.click('#addLineBtn');
  const multiLines = await page.locator('#invLinesContainer .line-row').count();
  const multiTotal = await page.locator('#invTotalDisplay').innerText();
  allPass =
    assertCheck(
      'BUG005_Dynamic_MultiItem_Quantity_Totals',
      initTotal.includes('1,680,000') &&
        halvedTotal.includes('840,000') &&
        multiLines === 2 &&
        multiTotal !== halvedTotal,
      `init=${initTotal} | qty10=${halvedTotal} | lines=${multiLines} | multi=${multiTotal}`,
    ) && allPass;

  // Duplicate-line stock overflow (BUG-010)
  await page.locator('#invLinesContainer select').nth(1).selectOption('oil');
  await page.locator('#invLinesContainer input.line-qty').nth(0).fill('40');
  await page.locator('#invLinesContainer input.line-qty').nth(1).fill('30');
  const dupStockBlocked =
    (await page.locator('#invLinesErr').isVisible()) &&
    (await page.locator('#invLinesErr').innerText()).includes('70');
  allPass =
    assertCheck(
      'BUG010_Live_Subtotal_And_Duplicate_Stock_Overflow_Blocked',
      liveLineSub.includes('840,000') && dupStockBlocked,
      `lineSub0=${liveLineSub} | dupStock70Blocked=${dupStockBlocked}`,
    ) && allPass;

  await page.locator('#invLinesContainer select').nth(1).selectOption('sug');
  await page.locator('#invLinesContainer input.line-qty').nth(0).fill('10');
  await page.locator('#invLinesContainer input.line-qty').nth(1).fill('2');

  // USD currency consistency (BUG-003) + 3-decimal USD rejected (BUG-015)
  await page.selectOption('#invCurr', 'USD');
  await page.fill('#invPaid', '10.125');
  const excessUsdDecBlocked =
    (await page.locator('#invPaid').getAttribute('aria-invalid')) === 'true' &&
    (await page.locator('#invPaidErr').innerText()).includes('منزلتين عشريتين');
  allPass =
    assertCheck(
      'BUG015_Precision_Policy_Rejects_Excess_Decimals',
      fracIqdBlocked && excessUsdDecBlocked,
      `fracIqdBlocked=${fracIqdBlocked} | excessUsdDecBlocked=${excessUsdDecBlocked}`,
    ) && allPass;

  await page.fill('#invPaid', '0');
  const usdCheck = await page.evaluate(() => {
    const total = document.getElementById('invTotalDisplay')?.innerText ?? '';
    const rem = document.getElementById('invRemDisplay')?.innerText ?? '';
    const paidLbl = document.getElementById('invPaidLabel')?.innerText ?? '';
    return {
      total,
      rem,
      paidLbl,
      ok:
        total.includes('$') &&
        rem.includes('$') &&
        paidLbl.includes('$') &&
        !total.includes('د.ع') &&
        !rem.includes('د.ع') &&
        !paidLbl.includes('د.ع'),
    };
  });
  allPass = assertCheck('BUG003_USD_Currency_Consistency', usdCheck.ok, JSON.stringify(usdCheck)) && allPass;

  // Barcode scan valid + unknown (US-13)
  await page.selectOption('#invCurr', 'IQD');
  const preScan = await page.locator('#invLinesContainer .line-row').count();
  await page.fill('#invBarcodeInput', '6281003000127');
  await page.press('#invBarcodeInput', 'Enter');
  const postScan = await page.locator('#invLinesContainer .line-row').count();
  await page.fill('#invBarcodeInput', '999999');
  await page.press('#invBarcodeInput', 'Enter');
  const unknownBarErr = await page.locator('#invBarcodeErr').isVisible();
  allPass =
    assertCheck(
      'US13_Barcode_Scan_Valid_And_Unknown',
      postScan === preScan + 1 && unknownBarErr,
      `before=${preScan} | afterValid=${postScan} | unknownErr=${unknownBarErr}`,
    ) && allPass;

  // Credit-limit override enforcement (BUG-007) — posts 10 oil + 2 sug + 1 tea = 1,060,000 IQD credit for cust-1
  await page.fill('#invPaid', '0');
  const preCount = await countRows();
  await page.click('#salesDrawer button:has-text("ترحيل الفاتورة")');
  const blockedWithoutOverride =
    (await page.locator('#invCreditOverride').getAttribute('aria-invalid')) === 'true' &&
    (await page.locator('#invCreditErr').isVisible()) &&
    (await countRows()) === preCount;

  await page.screenshot({ path: path.join(outDir, '03-pilot-sales-drawer-1280.png'), fullPage: false });
  allPass = (await runAxe(page, 'Pilot_Sales_Drawer_1280')) && allPass;

  await page.check('#invCreditOverride');
  await page.click('#salesDrawer button:has-text("ترحيل الفاتورة")');
  await page.waitForTimeout(100);
  const postedWithOverride =
    !(await page.locator('#salesDrawer').isVisible()) &&
    (await countRows()) === preCount + 1 &&
    (await page.locator('#dashTableBody').innerText()).includes('تجاوز معتمد');
  allPass =
    assertCheck(
      'BUG007_Credit_Limit_Breach_Blocked_Until_Owner_Approval',
      blockedWithoutOverride && postedWithOverride,
      `blockedWithoutOverride=${blockedWithoutOverride} | postedWithOverride=${postedWithOverride}`,
    ) && allPass;

  // BUG-012: Reopen Sales Drawer and confirm oil stock in wh-1 dropped from 59 -> 49 (so qty 50 is now blocked!)
  await page.click('#openSalesBtn');
  await page.waitForSelector('#salesDrawer');
  const oilOptionText = await page.locator('#invLinesContainer select').first().locator('option[value="oil"]').innerText();
  await page.locator('#invLinesContainer input.line-qty').first().fill('50');
  const postSaleOverflowBlocked =
    (await page.locator('#invLinesErr').isVisible()) &&
    (await page.locator('#invLinesErr').innerText()).includes('49');
  allPass =
    assertCheck(
      'BUG012_Sequential_Sale_Deducts_Warehouse_Stock',
      oilOptionText.includes('49') && postSaleOverflowBlocked,
      `oilOption=${oilOptionText} | qty50Blocked=${postSaleOverflowBlocked}`,
    ) && allPass;
  await page.keyboard.press('Escape');
  await page.waitForTimeout(80);

  // BUG-014: Check sidebar IQD receivables increased by 1,060,000 (6,800,000 -> 7,860,000), then post 1,000,000 receipt -> 6,860,000
  const railAfterSale = await page.locator('#railIqdReceivables').innerText();

  // Radix Dialog Escape + Focus Restoration + Negative Receipt Rejection (BUG-001)
  await page.click('#openReceiptBtn');
  await page.waitForSelector('#paymentModal');
  await page.fill('#payAmt', '-1000');
  await page.click('#paymentModal button:has-text("حفظ السند")');
  const negReceiptBlocked =
    (await page.locator('#payAmt').getAttribute('aria-invalid')) === 'true' &&
    (await page.locator('#payAmtErr').isVisible()) &&
    (await page.locator('#paymentModal').isVisible());
  allPass = assertCheck('BUG001_Negative_Customer_Receipt_Rejected', negReceiptBlocked, 'input=-1000') && allPass;

  await page.screenshot({ path: path.join(outDir, '04-pilot-receipt-modal-1280.png'), fullPage: false });
  allPass = (await runAxe(page, 'Pilot_Receipt_Modal_1280')) && allPass;

  await page.fill('#payAmt', '1000000');
  await page.click('#paymentModal button:has-text("حفظ السند")');
  await page.waitForTimeout(100);
  const railAfterReceipt = await page.locator('#railIqdReceivables').innerText();
  allPass =
    assertCheck(
      'BUG014_Credit_Sale_And_Receipt_Update_Balances_And_Receivables',
      initialRailIqd === '6,800,000' && railAfterSale === '7,860,000' && railAfterReceipt === '6,860,000',
      `init=${initialRailIqd} | afterSale=${railAfterSale} | afterReceipt=${railAfterReceipt}`,
    ) && allPass;

  // Verify Escape closes Radix Dialog and restores focus to trigger
  await page.click('#openReceiptBtn');
  await page.waitForSelector('#paymentModal');
  await page.keyboard.press('Escape');
  await page.waitForTimeout(120);
  const escFocusReturn = await page.evaluate(
    () => !document.getElementById('paymentModal') && document.activeElement?.id === 'openReceiptBtn',
  );
  allPass = assertCheck('Radix_Dialog_Esc_Closes_And_Restores_Focus', escFocusReturn) && allPass;

  // Dark Mode, Conflict, Empty & Loading States
  await page.click('#themeToggle');
  await page.waitForTimeout(120);
  await page.screenshot({ path: path.join(outDir, '02-pilot-desktop-dark-1280.png'), fullPage: true });
  allPass = (await runAxe(page, 'Pilot_Desktop_1280_Dark')) && allPass;
  await page.click('#themeToggle');

  await page.selectOption('#stateMode', 'error');
  await page.waitForTimeout(80);
  await page.screenshot({ path: path.join(outDir, '08-pilot-conflict-1280.png'), fullPage: false });
  await page.selectOption('#stateMode', 'empty');
  const emptyVisible = await page.locator('#emptyState').isVisible();
  await page.selectOption('#stateMode', 'loading');
  const loadingVisible = await page.locator('#loadingSkeleton').isVisible();
  await page.selectOption('#stateMode', 'normal');
  allPass = assertCheck('States_Empty_And_Loading_Visible', emptyVisible && loadingVisible) && allPass;

  // Responsive Viewports: 768, 375, 320
  await page.setViewportSize({ width: 768, height: 1024 });
  await page.waitForTimeout(120);
  await page.screenshot({ path: path.join(outDir, '05-pilot-tablet-768.png'), fullPage: true });
  allPass = (await checkOverflow(page, 'Pilot_Tablet_768_Light')) && allPass;
  allPass = (await runAxe(page, 'Pilot_Tablet_768_Light')) && allPass;

  await page.setViewportSize({ width: 375, height: 812 });
  await page.waitForTimeout(120);
  await page.screenshot({ path: path.join(outDir, '06-pilot-mobile-375.png'), fullPage: true });
  allPass = (await checkOverflow(page, 'Pilot_Mobile_375_Light')) && allPass;
  allPass = (await runAxe(page, 'Pilot_Mobile_375_Light')) && allPass;

  await page.click('#openSidebarBtn');
  await page.waitForTimeout(180);
  await page.screenshot({ path: path.join(outDir, '07-pilot-mobile-drawer-375.png'), fullPage: false });
  await page.keyboard.press('Escape');

  await page.setViewportSize({ width: 320, height: 640 });
  await page.waitForTimeout(100);
  allPass = (await checkOverflow(page, 'Pilot_Mobile_320_Reflow')) && allPass;

  log(`CONSOLE_ERRORS | count=${consoleErrors.length}`);
  if (consoleErrors.length > 0) allPass = false;
  log(`OVERALL_PHASE3_PILOT_VERIFY | PASS=${allPass}`);
} finally {
  if (browser) await browser.close();
  previewProc.kill();
}

fs.writeFileSync(reportPath, lines.join('\n') + '\n', 'utf8');
if (!allPass) process.exit(1);
