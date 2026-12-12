// /story prototype (scenes 0-1). Run against a built preview; no backend needed.
//   TRADECORE_UI_URL=http://127.0.0.1:4399 node tests/story-page.mjs [screenshot-dir]
import AxeBuilder from '@axe-core/playwright';
import { chromium } from 'playwright';

const BASE = process.env.TRADECORE_UI_URL ?? 'http://127.0.0.1:4399';
const SHOTS = process.argv[2];
const results = [];
const check = (name, ok, detail = '') => results.push({ name, ok: Boolean(ok), detail });
const browser = await chromium.launch();

async function open(path, { width = 1280, height = 800, reducedMotion = 'no-preference' } = {}) {
  const context = await browser.newContext({ viewport: { width, height }, reducedMotion });
  const page = await context.newPage();
  const log = { api: [], errors: [], scripts: [] };
  page.on('request', (r) => {
    const url = new URL(r.url());
    if (url.pathname.startsWith('/api/')) log.api.push(url.pathname);
    if (url.pathname.endsWith('.js')) log.scripts.push(url.pathname);
  });
  page.on('pageerror', (e) => log.errors.push(e.message));
  page.on('console', (m) => m.type() === 'error' && log.errors.push(m.text()));
  await page.route('**/api/**', (route) => route.fulfill({ status: 401, contentType: 'application/json', body: '{}' }));
  await page.goto(`${BASE}${path}`, { waitUntil: 'networkidle' });
  return { context, page, log };
}

async function overflow(page) {
  return page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
}

try {
  const landing = await open('/');
  check('landing: / still renders the current landing page', await landing.page.locator('#view-landing').count());
  check('landing: / does not load the story chunk', !landing.log.scripts.some((s) => /Story/i.test(s)));
  await landing.context.close();

  for (const [width, height] of [[375, 740], [768, 900], [1280, 800]]) {
    const { context, page, log } = await open('/story', { width, height });
    const at = `${width}px`;
    check(`${at}: headline visible on first screen`, await page.locator('h1').isVisible());
    check(`${at}: sample data is labelled`, await page.getByText('بيانات تجريبية').count());
    check(`${at}: no horizontal overflow`, (await overflow(page)) <= 0, `${await overflow(page)}`);
    check(`${at}: opening is ${width >= 900 ? '' : 'not '}pinned`, (await page.locator('.pin-spacer').count()) > 0 === width >= 900);

    if (SHOTS) {
      for (const y of [0, 0.5, 1.0, 1.9, 2.6]) {
        await page.evaluate((v) => window.scrollTo(0, v), y * height);
        await page.waitForTimeout(900);
        await page.screenshot({ path: `${SHOTS}/story-${width}-${y * 10}.png` });
      }
    }

    const stock = page.locator('#storyStock');
    await page.locator('#storyReceive').scrollIntoViewIfNeeded();
    await page.waitForTimeout(600);
    check(`${at}: starting stock is 120`, (await stock.textContent())?.trim() === '120');
    await page.locator('#storyReceive').click();
    await page.waitForTimeout(1200);
    check(`${at}: receiving adds 48`, (await stock.textContent())?.trim() === '168', await stock.textContent());
    check(`${at}: the same shipment cannot be received twice`, await page.locator('#storyReceive').isDisabled());
    await page.getByRole('radio', { name: 'مخزن الكرادة' }).check();
    check(`${at}: other warehouse keeps its own stock`, (await stock.textContent())?.trim() === '36', await stock.textContent());
    await page.getByRole('radio', { name: 'المخزن الرئيسي' }).check();
    check(`${at}: received stock is remembered`, (await stock.textContent())?.trim() === '168');
    await page.locator('#storyReset').click();
    check(`${at}: reset restores 120`, (await stock.textContent())?.trim() === '120');

    const axe = await new AxeBuilder({ page }).analyze();
    const serious = axe.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical');
    check(`${at}: no serious accessibility violations`, serious.length === 0, serious.map((v) => `${v.id}: ${v.nodes[0]?.target}`).join('; '));
    check(`${at}: no API calls`, log.api.length === 0, log.api.join(','));
    check(`${at}: no console errors`, log.errors.length === 0, log.errors[0]);
    await context.close();
  }

  const calm = await open('/story', { reducedMotion: 'reduce' });
  check('reduced motion: nothing pinned', (await calm.page.locator('.pin-spacer').count()) === 0);
  check('reduced motion: no video', (await calm.page.locator('video').count()) === 0);
  check('reduced motion: shutter is not covering the scene', !(await calm.page.locator('.story-shutter').isVisible()));
  await calm.page.locator('#storyReceive').click();
  check('reduced motion: demo still works', (await calm.page.locator('#storyStock').textContent())?.trim() === '168');
  await calm.context.close();
} catch (error) {
  check('flow', false, error.message.split('\n')[0]);
}

await browser.close();
for (const r of results) console.log(`${r.ok ? 'PASS' : 'FAIL'}  ${r.name}${r.detail && !r.ok ? ` [${r.detail}]` : ''}`);
console.log(`${results.filter((r) => r.ok).length}/${results.length} passed`);
process.exitCode = results.every((r) => r.ok) ? 0 : 1;
