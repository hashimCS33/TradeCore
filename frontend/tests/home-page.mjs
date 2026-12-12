// Homepage check. Run against a built preview; the API is mocked.
//   TRADECORE_UI_URL=http://127.0.0.1:4399 node tests/home-page.mjs [screenshot-dir]
import AxeBuilder from '@axe-core/playwright';
import { chromium } from 'playwright';

const BASE = process.env.TRADECORE_UI_URL ?? 'http://127.0.0.1:4399';
const SHOTS = process.argv[2];
const results = [];
const check = (name, ok, detail = '') => results.push({ name, ok: Boolean(ok), detail });
const browser = await chromium.launch();

async function open({ width = 1440, height = 810, reducedMotion = 'no-preference' } = {}) {
  const context = await browser.newContext({ viewport: { width, height }, reducedMotion });
  const page = await context.newPage();
  const log = { demo: [], errors: [] };
  page.on('pageerror', (e) => log.errors.push(e.message));
  page.on('console', (m) => m.type() === 'error' && !m.text().includes('401') && log.errors.push(m.text()));
  await page.route('**/api/**', (route) => {
    const request = route.request();
    const send = (status, body) => route.fulfill({ status, contentType: 'application/json', body: JSON.stringify(body) });
    if (request.url().includes('/public/demo-requests')) {
      log.demo.push(request.postDataJSON());
      return send(200, { requestId: 'REF-1', message: 'تم استلام طلبك' });
    }
    if (request.url().includes('/auth/csrf')) return send(200, { csrfToken: 'x' });
    return send(401, {});
  });
  await page.goto(`${BASE}/`, { waitUntil: 'networkidle' });
  await page.waitForSelector('#view-landing');
  await page.evaluate(() => document.fonts.ready);
  return { context, page, log };
}

const transformOf = (page, selector) => page.locator(selector).evaluate((el) => getComputedStyle(el).transform);
const overflow = (page) => page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);

try {
  for (const [width, height] of [[375, 740], [768, 900], [1280, 800], [1440, 810], [1920, 1080]]) {
    const { context, page, log } = await open({ width, height });
    const at = `${width}px`;
    const wide = width >= 1024;
    await page.waitForTimeout(2600);
    check(`${at}: headline shown`, (await page.locator('h1').innerText()).includes('تجارتك ومخزونك وديونك'));
    check(`${at}: no horizontal overflow`, (await overflow(page)) <= 0, `${await overflow(page)}`);
    check(`${at}: dashboard is labelled as sample data`, await page.locator('#preview').getByText('بيانات تجريبية').count());
    check(`${at}: dinar total counts up to its value`, (await page.locator('#iqdTotal').textContent())?.includes('1,570,000'));
    if (wide) {
      const top = await page.locator('#featuresTitle').evaluate((el) => el.getBoundingClientRect().top);
      check(`${at}: features peek into the first screen`, top < height, `${Math.round(top)}`);
      const gap = await page.evaluate(() => document.querySelector('.home-title').getBoundingClientRect().left - document.querySelector('.dash').getBoundingClientRect().right);
      check(`${at}: feature panels show in the first screen`, await page.locator('.home-feature').first().evaluate((el) => el.getBoundingClientRect().top < window.innerHeight && getComputedStyle(el).opacity === '1'));
      check(`${at}: headline clear of the dashboard`, gap > 16, `${Math.round(gap)}`);
    }
    check(`${at}: no unreleased version badge`, (await page.getByText('2.0').count()) === 0);
    if (SHOTS) await page.screenshot({ path: `${SHOTS}/home-${width}.png` });

    if (wide) {
      const tilt = await transformOf(page, '#heroTilt');
      await page.mouse.move(width * 0.1, height * 0.3);
      await page.waitForTimeout(700);
      check(`${at}: dashboard tilts with the mouse`, (await transformOf(page, '#heroTilt')) !== tilt);
      const pose = await transformOf(page, '#heroPose');
      await page.mouse.wheel(0, height * 0.3);
      await page.waitForTimeout(1200);
      check(`${at}: scrolling turns the dashboard`, (await transformOf(page, '#heroPose')) !== pose);
      if (SHOTS) await page.screenshot({ path: `${SHOTS}/home-${width}-scrolled.png` });
    }

    await page.locator('#features').scrollIntoViewIfNeeded();
    await page.mouse.wheel(0, height);
    await page.waitForTimeout(1500);
    check(`${at}: three feature panels visible`, (await page.locator('#features h3:visible').count()) === 3);
    check(`${at}: feature panels fully faded in`, await page.locator('#features li').first().evaluate((el) => getComputedStyle(el).opacity === '1'));
    if (SHOTS) await page.screenshot({ path: `${SHOTS}/home-${width}-features.png` });

    const axe = await new AxeBuilder({ page }).analyze();
    const serious = axe.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical');
    check(`${at}: no serious accessibility violations`, serious.length === 0, serious.map((v) => `${v.id}: ${v.nodes[0]?.target}`).join('; '));
    check(`${at}: no console errors`, log.errors.length === 0, log.errors[0]);
    await context.close();
  }

  // Existing functionality.
  const { context, page, log } = await open();
  await page.click('#openDemoModalBtn');
  await page.click('#submitDemoRequestBtn');
  check('demo: empty form shows a field error and sends nothing', (await page.locator('#demoErr').count()) === 1 && log.demo.length === 0);
  await page.fill('#demoFullName', 'حسين علي');
  await page.fill('#demoCompany', 'مكتب النهرين');
  await page.fill('#demoPhone', '٠٧٧١٢٣٤٥٦٧٨');
  await page.click('#submitDemoRequestBtn');
  await page.waitForSelector('#demoSuccessBox', { timeout: 5000 });
  check('demo: one request with normalised digits', log.demo.length === 1 && log.demo[0].phone === '07712345678', JSON.stringify(log.demo[0]));
  await page.keyboard.press('Escape');
  await page.click('#heroStartBtn');
  check('hero start button opens the demo form', await page.locator('#demoDialog').isVisible());
  await page.keyboard.press('Escape');
  await page.click('#landingThemeToggle');
  check('theme toggle switches the page to light', (await page.getAttribute('#view-landing', 'data-theme')) === 'light');
  await page.click('#landingThemeToggle');
  check('theme toggle switches back to dark', (await page.getAttribute('#view-landing', 'data-theme')) === 'dark');
  await page.click('#heroLoginBtn');
  check('hero login opens sign-in', await page.waitForSelector('#view-auth', { timeout: 5000 }).then(() => true));
  await context.close();

  const calm = await open({ reducedMotion: 'reduce' });
  check('reduced motion: totals are final at once', (await calm.page.locator('#iqdTotal').textContent())?.includes('1,570,000'));
  const posed = await transformOf(calm.page, '#heroPose');
  await calm.page.mouse.wheel(0, 400);
  await calm.page.waitForTimeout(500);
  check('reduced motion: scrolling does not move the dashboard', (await transformOf(calm.page, '#heroPose')) === posed);
  await calm.page.evaluate(() => window.scrollTo(0, 0));
  const still = await transformOf(calm.page, '#heroTilt');
  await calm.page.mouse.move(100, 200);
  await calm.page.waitForTimeout(500);
  check('reduced motion: no mouse tilt', (await transformOf(calm.page, '#heroTilt')) === still);
  await calm.context.close();
} catch (error) {
  check('flow', false, error.message.split('\n')[0]);
}

await browser.close();
for (const r of results) console.log(`${r.ok ? 'PASS' : 'FAIL'}  ${r.name}${r.detail && !r.ok ? ` [${r.detail}]` : ''}`);
console.log(`${results.filter((r) => r.ok).length}/${results.length} passed`);
process.exitCode = results.every((r) => r.ok) ? 0 : 1;
