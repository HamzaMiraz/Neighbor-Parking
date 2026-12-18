// Browser smoke test against a running app with the demo data loaded (Database__SeedDemoData=true).
// Usage: node smoke.mjs [baseUrl=http://localhost:5080] [screenshotDir=.]
// Uses an installed Chrome (override with CHROME_PATH, e.g. Edge or /usr/bin/chromium).
// Note: it checks in/out and publishes a layout change, so run it against a dev database only.
import { chromium } from 'playwright-core';

const BASE = process.argv[2] ?? 'http://localhost:5080';
const SHOTS = process.argv[3] ?? '.';
const CHROME = process.env.CHROME_PATH ?? (process.platform === 'win32'
  ? 'C:/Program Files/Google/Chrome/Application/chrome.exe'
  : process.platform === 'darwin' ? '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome' : '/usr/bin/google-chrome');
const PASSWORD = 'DemoPass123!';

const problems = [];
const log = (...a) => console.log('•', ...a);
function watch(page, who) {
  page.on('console', m => { if (m.type() === 'error') problems.push(`[${who}] console: ${m.text()}`); });
  page.on('pageerror', e => problems.push(`[${who}] pageerror: ${e.message}`));
  page.on('response', r => { if (r.status() >= 500) problems.push(`[${who}] ${r.status()} ${r.url()}`); });
}
async function login(browser, email, who) {
  const ctx = await browser.newContext({ viewport: { width: 1360, height: 900 } });
  const page = await ctx.newPage();
  watch(page, who);
  await page.goto(`${BASE}/login`);
  await page.getByLabel('Email').fill(email);
  await page.getByLabel('Password', { exact: true }).fill(PASSWORD);
  await page.getByRole('button', { name: /sign in/i }).click();
  await page.waitForURL(u => !u.pathname.startsWith('/login'), { timeout: 10000 });
  return page;
}
const expectVisible = async (locator, what) => {
  await locator.first().waitFor({ state: 'visible', timeout: 10000 }).catch(() => { throw new Error(`Not visible: ${what}`); });
  log('ok:', what);
};

const browser = await chromium.launch({ executablePath: CHROME, headless: true });
try {
  // Unauthenticated → redirected to login
  {
    const ctx = await browser.newContext();
    const p = await ctx.newPage();
    watch(p, 'anon');
    await p.goto(`${BASE}/communities/00000000-0000-0000-0000-000000000000/map`);
    await p.waitForURL(/\/login/);
    log('ok: anonymous user redirected to /login');
    await ctx.close();
  }

  const owner = await login(browser, 'owner@demo.local', 'owner');
  await expectVisible(owner.getByText('Lakeview Residency'), 'owner dashboard lists Lakeview');
  await owner.screenshot({ path: `${SHOTS}/01-dashboard-owner.png`, fullPage: true });

  const member = await login(browser, 'member2@demo.local', 'member2');
  await expectVisible(member.getByText('Lakeview Residency'), 'member2 dashboard lists Lakeview');

  // Open the Lakeview map for both
  await owner.getByRole('link', { name: /Lakeview Residency/ }).first().click();
  await owner.waitForURL(/\/map$/);
  await expectVisible(owner.locator('.pgrid .pcell.t-PARKING'), 'owner sees parking grid');
  const lakeUrl = owner.url();
  await owner.screenshot({ path: `${SHOTS}/02-map-owner.png`, fullPage: true });

  await member.goto(lakeUrl);
  await expectVisible(member.locator('.pgrid .pcell.t-PARKING'), 'member sees parking grid');

  // member2 is force-parked in B-05 by seed: check out first if parked anywhere
  const mineCell = member.locator('.pcell.mine');
  if (await mineCell.count()) {
    await mineCell.first().click();
    await member.getByRole('button', { name: /^Check out$/ }).click();
    await member.locator('.dialog').getByRole('button', { name: /^Check out$/ }).click();
    await expectVisible(member.getByText(/Checked out of/), 'member checked out of existing spot');
  }

  // Find a free spot and check in
  const freeCell = member.locator('.pcell.s-AVAILABLE').first();
  const label = (await freeCell.getAttribute('aria-label')) ?? '';
  const spot = /Spot (\S+),/.exec(label)?.[1];
  await freeCell.click();
  await member.getByRole('button', { name: /Check in here/ }).click();
  await expectVisible(member.locator('.dialog'), 'check-in confirmation dialog');
  await member.screenshot({ path: `${SHOTS}/03-checkin-dialog.png` });
  await member.locator('.dialog').getByRole('button', { name: /^Check in$/ }).click();
  await expectVisible(member.getByText(/You're checked in to/), `member checked in to ${spot}`);

  // Realtime: owner's map shows the spot occupied without reload
  await owner.locator(`.pcell[aria-label^="Spot ${spot}, occupied"]`).waitFor({ timeout: 8000 })
    .then(() => log(`ok: owner sees ${spot} occupied via realtime (no reload)`))
    .catch(() => problems.push(`realtime: owner did not see ${spot} occupied`));

  // Owner force-checks-out member2
  await owner.locator(`.pcell[aria-label^="Spot ${spot}, occupied"]`).click();
  await expectVisible(owner.getByRole('button', { name: /Force check-out/ }), 'owner sees force check-out');
  await owner.screenshot({ path: `${SHOTS}/04-owner-panel.png` });
  await owner.getByRole('button', { name: /Force check-out/ }).click();
  await owner.locator('.dialog').getByRole('button', { name: /Force check-out/ }).click();
  await expectVisible(owner.getByText(/has been released/), 'force check-out succeeded');
  await member.locator(`.pcell[aria-label^="Spot ${spot}, available"]`).waitFor({ timeout: 8000 })
    .then(() => log(`ok: member sees ${spot} released via realtime`))
    .catch(() => problems.push(`realtime: member did not see ${spot} released`));

  // Members tab (owner) and privacy (member)
  await owner.getByRole('link', { name: /^Members/ }).click();
  await expectVisible(owner.locator('.member'), 'owner sees member list');
  await owner.screenshot({ path: `${SHOTS}/05-members-owner.png`, fullPage: true });
  await member.getByRole('link', { name: /^Members/ }).click();
  await expectVisible(member.locator('.member'), 'member sees member list');
  const leakedEmails = await member.locator('.member a[href^="mailto:"]').count();
  if (leakedEmails > 1) problems.push(`privacy: member sees ${leakedEmails} email links (expected only own)`);
  else log('ok: member cannot see other members\' contact details');

  // Requests (owner) — Rafi is pending in seed
  await owner.getByRole('link', { name: /^Requests/ }).click();
  await expectVisible(owner.locator('.req, .empty'), 'requests page renders');

  // Designer
  await owner.getByRole('link', { name: /designer/i }).click();
  await expectVisible(owner.locator('.pgrid.design .pcell'), 'designer grid renders');
  await owner.getByRole('radio', { name: /Road/ }).click();
  const emptyCell = owner.locator('.pgrid.design .pcell.t-EMPTY').first();
  await emptyCell.click();
  await expectVisible(owner.getByText(/other edits?/), 'designer tracks unsaved change');
  await owner.screenshot({ path: `${SHOTS}/06-designer.png`, fullPage: true });
  await owner.keyboard.press('Control+z');
  await expectVisible(owner.getByText(/All changes saved/), 'undo restores clean state');
  // paint a parking spot and publish
  await owner.getByRole('radio', { name: /Parking spot/ }).click();
  await owner.locator('.pgrid.design .pcell.t-EMPTY').first().click();
  await owner.getByRole('button', { name: /Publish layout/ }).click();
  await expectVisible(owner.getByText(/Layout published/), 'layout published');
  await member.getByRole('link', { name: /Live map/ }).click();
  await expectVisible(member.locator('.pcell.t-PARKING'), 'member map reloads after layout change');

  // Activity
  await owner.getByRole('link', { name: /Activity/ }).click();
  await expectVisible(owner.locator('table, .empty'), 'activity parking history renders');
  await owner.getByRole('tab', { name: /Audit log/ }).click();
  await expectVisible(owner.locator('.timeline li'), 'audit log renders');
  await owner.screenshot({ path: `${SHOTS}/07-audit.png`, fullPage: true });

  // Settings & profile
  await owner.getByRole('link', { name: /Settings/ }).click();
  await expectVisible(owner.getByText('Archive community'), 'owner settings render');
  await owner.goto(`${BASE}/profile`);
  await expectVisible(owner.getByText('Signed-in devices'), 'profile renders');
  await owner.getByRole('radio', { name: /Dark/ }).click();
  await owner.goto(lakeUrl);
  await expectVisible(owner.locator('.pgrid .pcell'), 'map renders in dark mode');
  await owner.screenshot({ path: `${SHOTS}/08-map-dark.png`, fullPage: true });

  // Mobile viewport
  const mctx = await browser.newContext({ viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true });
  const mobile = await mctx.newPage();
  watch(mobile, 'mobile');
  await mobile.goto(`${BASE}/login`);
  await mobile.getByLabel('Email').fill('member@demo.local');
  await mobile.getByLabel('Password', { exact: true }).fill(PASSWORD);
  await mobile.getByRole('button', { name: /sign in/i }).click();
  await mobile.waitForURL(u => !u.pathname.startsWith('/login'));
  await mobile.screenshot({ path: `${SHOTS}/09-mobile-dashboard.png`, fullPage: true });
  await mobile.goto(lakeUrl);
  await expectVisible(mobile.locator('.pgrid .pcell'), 'mobile map renders');
  await mobile.locator('.pcell.t-PARKING').first().tap();
  await mobile.screenshot({ path: `${SHOTS}/10-mobile-sheet.png` });

  // 404
  await owner.goto(`${BASE}/does-not-exist`);
  await expectVisible(owner.getByText('No spot at this address'), 'not-found page');

  // Logout
  await owner.goto(`${BASE}/profile`);
  await owner.getByRole('button', { name: /^Sign out$/ }).last().click();
  await owner.waitForURL(/\/login/);
  log('ok: sign out');
} catch (e) {
  problems.push(`FAILED: ${e.message}`);
} finally {
  await browser.close();
}

if (problems.length) {
  console.log('\nPROBLEMS:\n' + problems.map(p => ' - ' + p).join('\n'));
  process.exit(1);
}
console.log('\nAll smoke checks passed.');
