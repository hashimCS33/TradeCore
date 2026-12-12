// Visits every application screen and dialog with sample data, in both themes.
//   TRADECORE_UI_URL=http://127.0.0.1:4399 node tests/app-ui.mjs [screenshot-dir]
import AxeBuilder from '@axe-core/playwright';
import { chromium } from 'playwright';
import { sampleBody } from './sample-api.mjs';

const BASE = process.env.TRADECORE_UI_URL ?? 'http://127.0.0.1:4399';
const SHOTS = process.argv[2];
const results = [];
const check = (name, ok, detail = '') => results.push({ name, ok: Boolean(ok), detail });
const browser = await chromium.launch();

const click = (page, name) => page.getByRole('button', { name }).first().click();
const text = (page, value) => page.getByText(value, { exact: true }).first().click();
const nav = async (page, id) => {
  const desktop = page.locator(`[data-view="${id}"]`);
  if (await desktop.isVisible()) return desktop.click();
  await page.click('#openSidebarBtn');
  await page.click(`[data-view-mobile="${id}"]`);
};

const SCREENS = [
  ['dashboard', async (p) => nav(p, 'dashboard')],
  ['invoices', async (p) => { await nav(p, 'sales'); await text(p, 'سجل فواتير البيع'); }],
  ['new-sale', async (p) => { await nav(p, 'sales'); await text(p, '+ فاتورة بيع جديدة'); }],
  ['debts', async (p) => { await nav(p, 'sales'); await text(p, 'ذمم العملاء والتحصيل'); }],
  ['customer-form', async (p) => { await nav(p, 'sales'); await text(p, 'ذمم العملاء والتحصيل'); await click(p, '+ إضافة عميل'); }],
  ['purchases', async (p) => nav(p, 'purchases')],
  ['new-purchase', async (p) => { await nav(p, 'purchases'); await p.getByRole('button', { name: /\+.*(شراء|مشتريات)/ }).first().click(); }],
  ['supplier-form', async (p) => { await nav(p, 'purchases'); await p.getByRole('button', { name: /\+.*مورد/ }).first().click(); }],
  ['inventory', async (p) => nav(p, 'inventory')],
  ['product-form', async (p) => { await nav(p, 'inventory'); await click(p, '+ إضافة صنف'); }],
  ['reports', async (p) => nav(p, 'reports')],
  ['invoice-print', async (p) => { await nav(p, 'sales'); await text(p, 'سجل فواتير البيع'); await click(p, 'معاينة طباعة فاتورة A4'); }],
  ['statement', async (p) => { await nav(p, 'sales'); await text(p, 'ذمم العملاء والتحصيل'); await p.getByRole('button', { name: 'كشف حساب', exact: true }).first().click(); }],
  ['archive-confirm', async (p) => { await nav(p, 'sales'); await text(p, 'ذمم العملاء والتحصيل'); await p.getByRole('button', { name: 'أرشفة' }).first().click(); }],
  ['transfer', async (p) => { await nav(p, 'inventory'); await click(p, '+ تحويل بين المخازن'); }],
  ['supplier-payment', async (p) => { await nav(p, 'purchases'); await click(p, '+ دفعة لمورد'); }],
  ['mobile-menu', async (p) => { if (await p.locator('#openSidebarBtn').isVisible()) await p.click('#openSidebarBtn'); }],
  ['receipt', async (p) => { await nav(p, 'dashboard'); await p.click('#openReceiptBtn'); }],
];

async function open(theme, width, path = '/app', signedIn = true) {
  const context = await browser.newContext({ viewport: { width, height: 900 }, reducedMotion: 'reduce' });
  const page = await context.newPage();
  const errors = [];
  page.on('pageerror', (e) => errors.push(e.message));
  await page.route('**/api/**', (route) => {
    const p = new URL(route.request().url()).pathname.replace('/api/v1', '');
    if (!signedIn && p === '/auth/me') return route.fulfill({ status: 401, contentType: 'application/json', body: '{}' });
    return route.fulfill({ contentType: 'application/json', body: JSON.stringify(sampleBody(p)) });
  });
  await page.goto(`${BASE}${path}`, { waitUntil: 'networkidle' });
  const dark = await page.evaluate(() => document.documentElement.classList.contains('dark'));
  if (dark !== (theme === 'dark') && (await page.locator('#themeToggle').isVisible())) await page.click('#themeToggle');
  if (!signedIn) await page.evaluate((d) => document.documentElement.classList.toggle('dark', d), theme === 'dark');
  await page.evaluate(() => document.fonts.ready);
  return { context, page, errors };
}

async function inspect(page, errors, label, shot) {
  await page.waitForTimeout(400);
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  check(`${label}: no horizontal overflow`, overflow <= 0, `${overflow}px`);
  const axe = await new AxeBuilder({ page }).analyze();
  const bad = axe.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical');
  check(`${label}: accessible`, bad.length === 0, bad.map((v) => `${v.id}(${v.nodes.length}): ${v.nodes[0]?.target}`).join('; '));
  check(`${label}: no page errors`, errors.length === 0, errors[0]);
  if (SHOTS) await page.screenshot({ path: `${SHOTS}/${shot}.png` });
}

for (const [theme, width] of [['dark', 1440], ['light', 1440], ['dark', 375], ['light', 768], ['dark', 1024]]) {
  const login = await open(theme, width, '/login', false);
  await inspect(login.page, login.errors, `${theme} ${width} login`, `${theme}-${width}-login`);
  await login.context.close();
  for (const [name, go] of SCREENS) {
    const { context, page, errors } = await open(theme, width);
    const label = `${theme} ${width} ${name}`;
    try {
      page.setDefaultTimeout(4000);
      if (name === 'receipt' && width < 640) { await context.close(); continue; }
      await go(page);
      await inspect(page, errors, label, `${theme}-${width}-${name}`);
    } catch (error) {
      check(`${label}: reachable`, false, error.message.split('\n')[0]);
    }
    await context.close();
  }
}

await browser.close();
const failed = results.filter((r) => !r.ok);
for (const r of failed) console.log(`FAIL  ${r.name} [${r.detail}]`);
console.log(`${results.length - failed.length}/${results.length} passed`);
process.exitCode = failed.length ? 1 : 0;
