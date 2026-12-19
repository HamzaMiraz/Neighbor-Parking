// Full feature walkthrough in a real browser, against a FRESH database with demo data.
// Usage: node full.mjs [baseUrl=http://localhost:5090] [screenshotDir=.]
// Each section is independent where possible; failures are collected and reported at the end.
import { chromium } from 'playwright-core';

const BASE = process.argv[2] ?? 'http://localhost:5090';
const SHOTS = process.argv[3] ?? '.';
const CHROME = process.env.CHROME_PATH ?? (process.platform === 'win32'
  ? 'C:/Program Files/Google/Chrome/Application/chrome.exe'
  : process.platform === 'darwin' ? '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome' : '/usr/bin/google-chrome');
const PW = 'DemoPass123!';
const stamp = Date.now().toString(36);

const results = [];
const openPages = [];
const consoleErrors = [];
let shot = 0;

const browser = await chromium.launch({ executablePath: CHROME, headless: true });

async function newUser(who, viewport = { width: 1400, height: 900 }) {
  const ctx = await browser.newContext({ viewport });
  const page = await ctx.newPage();
  page.setDefaultTimeout(10000);
  page.on('console', m => { if (m.type() === 'error' && !/status of 4\d\d/.test(m.text())) consoleErrors.push(`[${who}] ${m.text()}`); });
  page.on('pageerror', e => consoleErrors.push(`[${who}] pageerror: ${e.message}`));
  page.on('dialog', d => d.accept()); // unsaved-changes confirm
  page.who = who;
  openPages.push(page);
  return page;
}
async function login(page, email, password = PW) {
  await page.goto(`${BASE}/login`);
  await page.getByLabel('Email').fill(email);
  await page.getByLabel('Password', { exact: true }).fill(password);
  await page.getByRole('button', { name: /^Sign in$/ }).click();
  await page.waitForURL(u => !u.pathname.startsWith('/login'), { timeout: 10000 });
}
async function expectValue(loc, v, what) {
  for (let i = 0; i < 40; i++) { if ((await loc.inputValue()) === v) return; await new Promise(r => setTimeout(r, 100)); }
  throw new Error(`${what}: expected "${v}", got "${await loc.inputValue()}"`);
}
/** Polls a locator count until the predicate holds (rendering is asynchronous). */
async function expectCount(loc, pred, what) {
  let n = 0;
  for (let i = 0; i < 40; i++) { n = await loc.count(); if (pred(n)) return n; await new Promise(r => setTimeout(r, 100)); }
  throw new Error(`${what} (count was ${n})`);
}
const visible = (loc, t = 10000) => loc.first().waitFor({ state: 'visible', timeout: t });
const toast = (page, re) => visible(page.locator('.toast', { hasText: re }));
const dialog = page => page.locator('.dialog');
async function confirmDialog(page, buttonName, typeText) {
  const d = dialog(page);
  await visible(d);
  if (typeText) await d.locator('input').first().fill(typeText);
  await d.getByRole('button', { name: buttonName }).click();
  await d.waitFor({ state: 'detached', timeout: 10000 });
}
async function snap(page, name) {
  await page.screenshot({ path: `${SHOTS}/${String(++shot).padStart(2, '0')}-${name}.png`, fullPage: true });
}
async function section(name, fn) {
  const t0 = Date.now();
  try {
    await fn();
    results.push({ name, ok: true, ms: Date.now() - t0 });
    console.log(`✔ ${name}`);
  } catch (e) {
    results.push({ name, ok: false, error: e.message.split('\n')[0] });
    for (const pg of openPages) {
      if (!pg.isClosed()) await pg.screenshot({ path: `${SHOTS}/FAIL-${results.length}-${pg.who}.png`, fullPage: true }).catch(() => {});
    }
    console.log(`✘ ${name}\n    ${e.message.split('\n').slice(0, 3).join('\n    ')}`);
  }
}
async function tab(page, name) {
  await page.locator('nav.tabs a', { hasText: name }).first().click();
}
async function openCommunity(page, name) {
  await page.goto(BASE + '/');
  await page.locator('a.community-card', { hasText: name }).first().click();
  await page.waitForURL(/\/map$/);
  await visible(page.locator('.pgrid'));
}

// ---------------------------------------------------------------------------------------------
const founderEmail = `founder-${stamp}@test.local`;
const neighborEmail = `neighbor-${stamp}@test.local`;
const communityName = `Maple Court ${stamp}`;
let founder, neighbor, communityUrl, communityCode;

await section('Register: validation errors, then a new account', async () => {
  founder = await newUser('founder');
  await founder.goto(`${BASE}/register`);
  await founder.getByLabel('Full name').fill('Farzana Founder');
  await founder.getByLabel('Email').fill(founderEmail);
  await founder.getByLabel('Phone').fill('12');
  await founder.getByLabel('Password', { exact: true }).fill('short');
  await founder.getByLabel('Vehicle model').fill('Honda Civic');
  await founder.getByLabel('License plate').fill('DHA-11-2233');
  await founder.getByRole('button', { name: /^Create account$/ }).click();
  await visible(founder.locator('.error, .error-text'));
  await founder.getByLabel('Phone').fill('+8801711000111');
  await founder.getByLabel('Password', { exact: true }).fill('MapleCourt2026');
  await founder.getByRole('button', { name: /^Create account$/ }).click();
  await founder.waitForURL(u => !u.pathname.startsWith('/register'), { timeout: 10000 });
  await visible(founder.getByText(/Good (morning|afternoon|evening), Farzana/));
});

await section('Create community: custom 10×14 grid with the Basement template', async () => {
  await founder.getByRole('button', { name: /Create community/ }).first().click();
  const d = dialog(founder);
  await d.getByLabel('Community name').fill(communityName);
  await d.getByLabel(/Private address/).fill('House 5, Road 3, Banani');
  await d.getByRole('button', { name: /Next: parking grid/ }).click();
  await d.getByRole('radio', { name: /Large/ }).click();
  await expectValue(d.getByRole('spinbutton', { name: 'Rows' }), '14', 'Large preset rows');
  await d.getByRole('spinbutton', { name: 'Rows' }).fill('10');
  await d.getByRole('spinbutton', { name: 'Columns' }).fill('14');
  await d.getByRole('button', { name: 'More columns' }).click();
  await d.getByRole('button', { name: 'Fewer columns' }).click();
  await d.getByRole('radio', { name: /Basement/ }).click();
  await visible(d.locator('figcaption', { hasText: '10 × 14' }));
  const caption = await d.locator('figcaption').innerText();
  if (!/\d+ spots/.test(caption)) throw new Error(`Preview shows no spots: ${caption}`);
  await snap(founder, 'create-dialog');
  await d.getByRole('button', { name: /^Create community$/ }).click();
  await founder.waitForURL(/\/designer$/, { timeout: 15000 });
  await visible(founder.locator('.dim-chip', { hasText: '10 × 14' }));
  const spots = await founder.locator('.pgrid.design .pcell.t-PARKING').count();
  if (spots < 10) await expectCount(founder.locator('.pgrid.design .pcell.t-PARKING'), n => n >= 10, 'Template spots');
  communityUrl = founder.url().replace(/\/designer$/, '');
  communityCode = (await founder.locator('.code-chip, [class*="code"]').first().innerText()).replace(/[^A-Z0-9]/g, '');
  await snap(founder, 'designer-template');
});

await section('Designer: resize from every edge, + handles, popover presets', async () => {
  const p = founder;
  // The left panel button opens the size popover
  await p.getByRole('button', { name: /Resize grid/ }).click();
  const pop = p.locator('.size-pop');
  await visible(pop);
  await pop.getByRole('button', { name: '+ Row on top' }).click();
  await visible(pop.locator('.dim-chip', { hasText: '11 × 14' }));
  await pop.getByRole('button', { name: '+ Column on left' }).click();
  await visible(pop.locator('.dim-chip', { hasText: '11 × 15' }));
  await p.keyboard.press('Escape');
  await p.locator('h3', { hasText: 'Inspector' }).click(); // outside click closes
  await pop.waitFor({ state: 'detached' });
  await p.locator('.edge-right').click();
  await p.locator('.edge-bottom').click();
  await visible(p.locator('.dim-chip', { hasText: '12 × 16' }));
  await p.locator('.size-pop-wrap > button').click();
  await pop.getByRole('button', { name: '− Top row' }).click();
  await pop.getByRole('button', { name: '− Left column' }).click();
  await visible(pop.locator('.dim-chip', { hasText: '11 × 15' }));
  await pop.getByRole('button', { name: /Remove the bottom row/ }).click();
  await pop.getByRole('button', { name: /Remove the right column/ }).click();
  await visible(pop.locator('.dim-chip', { hasText: '10 × 14' }));
  await snap(p, 'size-popover');
  // shrinking that removes spots asks first; cancelling restores the input
  await pop.getByRole('spinbutton', { name: 'Rows' }).fill('4');
  await pop.getByRole('spinbutton', { name: 'Rows' }).press('Tab');
  await visible(dialog(p).getByText('Shrink the grid?'));
  await dialog(p).getByRole('button', { name: 'Cancel' }).click();
  await expectValue(pop.getByRole('spinbutton', { name: 'Rows' }), '10', 'Rows input after cancelled shrink');
  // presets
  await pop.getByRole('button', { name: /Huge/ }).click();
  await visible(pop.locator('.dim-chip', { hasText: '24 × 32' }));
  await p.getByRole('button', { name: 'Fit' }).click();
  await p.keyboard.press('Control+z');
  await visible(p.locator('.dim-chip', { hasText: '10 × 14' }));
  await p.locator('h3', { hasText: 'Inspector' }).click();
});

await section('Designer: box fill, brush, rename, move, duplicate-name check, undo/redo, renumber, publish', async () => {
  const p = founder;
  // Box fill a 2×3 rectangle with Road in the empty interior? Use No parking on spot area then undo.
  await p.getByRole('radio', { name: 'Box fill' }).click();
  await p.getByRole('radio', { name: /No parking/ }).click();
  const a = p.locator('#d-2-2'), b = p.locator('#d-3-4');
  await a.scrollIntoViewIfNeeded();
  const ba = await a.boundingBox(), bb = await b.boundingBox();
  await p.mouse.move(ba.x + 5, ba.y + 5); await p.mouse.down();
  await p.mouse.move(bb.x + 5, bb.y + 5, { steps: 4 }); await p.mouse.up();
  const np = p.locator('.pgrid.design .pcell.t-NO_PARKING');
  await expectCount(np, n => n >= 6, 'Box fill should paint a 2×3 rectangle');
  await p.keyboard.press('Control+z');
  await expectCount(np, n => n === 0, 'Undo should revert the box fill');
  await p.keyboard.press('Control+y');
  await expectCount(np, n => n >= 6, 'Redo should re-apply the box fill');
  await p.keyboard.press('Control+z');
  await expectCount(np, n => n === 0, 'Undo again');
  await p.getByRole('radio', { name: 'Brush' }).click();
  // Rename a spot through the inspector
  await p.getByRole('radio', { name: /Select/ }).click();
  const firstSpot = p.locator('.pgrid.design .pcell.t-PARKING').first();
  await firstSpot.click();
  const nameInput = p.locator('#cell-label');
  await expectValue(nameInput, (await firstSpot.innerText()).trim().split('\n')[0], 'Inspector shows the first spot');
  const oldName = await nameInput.inputValue();
  await nameInput.fill('VIP-1');
  await nameInput.press('Tab');
  await visible(p.locator('.pgrid.design .pcell', { hasText: 'VIP-1' }));
  // Duplicate name → validation banner, publish disabled
  const second = p.locator('.pgrid.design .pcell.t-PARKING').nth(1);
  const secondName = (await second.innerText()).trim().split('\n')[0];
  await second.click();
  await expectValue(p.locator('#cell-label'), secondName, 'Inspector shows the selected spot');
  await p.locator('#cell-label').fill('VIP-1');
  await p.locator('#cell-label').press('Tab');
  await visible(p.locator('.problems', { hasText: /used more than once/ }));
  if (!(await p.getByRole('button', { name: /Publish layout/ }).isDisabled())) throw new Error('Publish not disabled with duplicate names');
  await p.keyboard.press('Control+z');
  await p.locator('.problems').waitFor({ state: 'detached', timeout: 3000 });
  // Drag a spot onto an empty cell (move)
  const spot = p.locator('.pgrid.design .pcell', { hasText: 'VIP-1' });
  const empty = p.locator('.pgrid.design .pcell.t-EMPTY').first();
  const hasEmpty = await empty.count();
  if (hasEmpty) {
    await spot.scrollIntoViewIfNeeded();
    const s1 = await spot.boundingBox(), e1 = await empty.boundingBox();
    await p.mouse.move(s1.x + 10, s1.y + 10); await p.mouse.down();
    await p.mouse.move(e1.x + 10, e1.y + 10, { steps: 6 }); await p.mouse.up();
  }
  // Renumber
  await p.getByRole('button', { name: /Renumber spots/ }).click();
  await confirmDialog(p, 'Renumber');
  await visible(p.locator('.pgrid.design .pcell', { hasText: 'A-01' }));
  await expectCount(p.locator('.pgrid.design .pcell', { hasText: 'VIP-1' }), n => n === 0, 'Renumber should rename VIP-1');
  void oldName;
  // Paint a gate on the top wall, then publish with Ctrl+S
  await p.getByRole('radio', { name: /Entry gate/ }).click();
  await p.locator('#d-0-6').click();
  await expectCount(p.locator('#d-0-6.t-ENTRY_GATE'), n => n === 1, 'Brush paints an entry gate');
  await p.locator('h3', { hasText: 'Inspector' }).click();
  await p.keyboard.press('Control+s');
  await toast(p, /Layout published/);
  await visible(p.getByText(/All changes saved/));
  await snap(p, 'designer-published');
});

await section('Designer: apply a template over an existing layout', async () => {
  const p = founder;
  await p.locator('#template').selectOption('aisles');
  await p.getByRole('button', { name: 'Apply', exact: true }).click();
  await confirmDialog(p, 'Apply template');
  await visible(p.locator('.changes'));
  await p.getByRole('button', { name: 'Discard' }).click();
  await confirmDialog(p, 'Discard');
  await visible(p.getByText(/All changes saved/));
});

await section('Map: legend, counts, suggest a spot, find, zoom, keyboard', async () => {
  const p = founder;
  await tab(p, 'Live map');
  await visible(p.locator('.pgrid .pcell.t-PARKING'));
  const total = Number(await p.locator('.stats div').nth(2).locator('strong').innerText());
  if (!total) throw new Error('No spots counted');
  await p.getByRole('button', { name: /Suggest a spot/ }).click();
  await visible(p.locator('.pcell.suggested'));
  await visible(p.getByRole('button', { name: /Check in here/ }));
  await p.getByLabel('Find a spot or driver').fill('A-0');
  await visible(p.locator('.find-count'));
  await expectCount(p.locator('.pcell.match'), n => n > 0, 'Find should highlight spots');
  await p.getByLabel('Find a spot or driver').press('Enter');
  await p.getByLabel('Find a spot or driver').fill('');
  await p.getByRole('button', { name: 'Zoom in' }).click();
  await p.locator('.pgrid .pcell[tabindex="0"]').focus();
  await p.keyboard.press('ArrowRight');
  await p.keyboard.press('ArrowDown');
  await p.keyboard.press('Escape');
});

await section('Discover + join request appears live for the owner, approve', async () => {
  neighbor = await newUser('neighbor');
  await neighbor.goto(`${BASE}/register`);
  await neighbor.getByLabel('Full name').fill('Nabil Neighbor');
  await neighbor.getByLabel('Email').fill(neighborEmail);
  await neighbor.getByLabel('Phone').fill('+8801811222333');
  await neighbor.getByLabel('Password', { exact: true }).fill('Neighbor2026');
  await neighbor.getByLabel('Vehicle model').fill('Toyota Axio');
  await neighbor.getByLabel('License plate').fill('ঢাকা-গ ১১');
  await neighbor.getByRole('button', { name: /^Create account$/ }).click();
  await neighbor.waitForURL(u => !u.pathname.startsWith('/register'));
  await neighbor.goto(`${BASE}/discover`);
  await neighbor.getByLabel('Community name or code').fill(communityName);
  await visible(neighbor.getByText(communityName));
  await neighbor.getByRole('button', { name: /Withdraw|Request access/ }).first().click();
  await toast(neighbor, /.+/);
  // withdraw and request again
  await visible(neighbor.getByRole('button', { name: 'Withdraw' }));
  await neighbor.getByRole('button', { name: 'Withdraw' }).click();
  await visible(neighbor.getByRole('button', { name: /Request access/ }));
  await neighbor.getByRole('button', { name: /Request access/ }).click();
  await visible(neighbor.getByRole('button', { name: 'Withdraw' }));
  // owner sees the request badge without reloading
  await visible(founder.locator('nav.tabs a', { hasText: 'Requests' }).locator('.count-dot'), 10000);
  await tab(founder, 'Requests');
  await visible(founder.locator('.req', { hasText: 'Nabil Neighbor' }));
  await founder.locator('.req', { hasText: 'Nabil Neighbor' }).getByRole('button', { name: /Approve/ }).click();
  await toast(founder, /joined the community/);
  // neighbour's dashboard shows the community
  await neighbor.goto(BASE + '/');
  await visible(neighbor.locator('a.community-card', { hasText: communityName }));
});

await section('Parking: check in, live update, owner override out, assign member, check out', async () => {
  await openCommunity(neighbor, communityName);
  await founder.goto(communityUrl + '/map');
  await visible(founder.locator('.pgrid'));
  const free = neighbor.locator('.pcell.s-AVAILABLE').first();
  const label = /Spot (\S+),/.exec(await free.getAttribute('aria-label'))[1];
  await free.click();
  await neighbor.getByRole('button', { name: /Check in here/ }).click();
  await confirmDialog(neighbor, /^Check in$/);
  await toast(neighbor, /checked in/);
  await visible(founder.locator(`.pcell[aria-label^="Spot ${label}, occupied by Nabil"]`));
  // find by driver name
  await founder.getByLabel('Find a spot or driver').fill('nabil');
  await expectCount(founder.locator('.pcell.match'), n => n === 1, 'Find by driver should match exactly one spot');
  await founder.getByLabel('Find a spot or driver').fill('');
  // admin sees contact details + force checkout
  await founder.locator(`.pcell[aria-label^="Spot ${label}"]`).click();
  await visible(founder.getByText('+8801811222333'));
  await founder.getByRole('button', { name: /Force check-out/ }).click();
  await confirmDialog(founder, /Force check-out/);
  await visible(neighbor.locator(`.pcell[aria-label="Spot ${label}, available"]`));
  // admin assigns the spot to the neighbour
  await founder.locator(`.pcell[aria-label^="Spot ${label}"]`).click();
  await founder.getByRole('button', { name: /Assign to a member/ }).click();
  await dialog(founder).getByRole('option', { name: /Nabil Neighbor/ }).click();
  await dialog(founder).getByRole('button', { name: /Check Nabil Neighbor in/ }).click();
  await toast(founder, /checked in to/);
  await visible(neighbor.locator('.pcell.mine'));
  await snap(neighbor, 'neighbor-map-parked');
  // dashboard quick checkout
  await neighbor.goto(BASE + '/');
  await visible(neighbor.getByText(/You're parked/));
  await neighbor.getByRole('button', { name: /Check out/ }).first().click();
  await confirmDialog(neighbor, /Check out/);
  await toast(neighbor, /Checked out/i);
});

await section('Designer locks top/left edits while a spot is occupied', async () => {
  await openCommunity(neighbor, communityName);
  await neighbor.locator('.pcell.s-AVAILABLE').first().click();
  await neighbor.getByRole('button', { name: /Check in here/ }).click();
  await confirmDialog(neighbor, /^Check in$/);
  await founder.goto(communityUrl + '/designer');
  await visible(founder.locator('.pgrid.design'));
  await founder.locator('.size-pop-wrap > button').click();
  if (!(await founder.locator('.size-pop').getByRole('button', { name: '+ Row on top' }).isDisabled())) throw new Error('+ Row on top should be disabled');
  await visible(founder.locator('.size-pop').getByText(/wait until no spot is occupied/));
  await founder.keyboard.press('Escape');
  await visible(founder.locator('.pcell.locked'));
});

await section('Members: privacy, promote, demote, remove (live access revoked), ban, unban', async () => {
  await neighbor.goto(communityUrl + '/members');
  await visible(neighbor.locator('.member'));
  const ownerRow = neighbor.locator('.member', { hasText: 'Farzana Founder' });
  if (await ownerRow.locator('a[href^="mailto:"]').count()) throw new Error('Member can see the owner email');
  await founder.goto(communityUrl + '/members');
  const row = founder.locator('.member', { hasText: 'Nabil Neighbor' });
  await visible(row.locator('.badge.parked'));
  await row.getByRole('button', { name: /Actions for/ }).click();
  await founder.getByRole('menuitem', { name: /Make administrator/ }).click();
  await confirmDialog(founder, 'Make administrator');
  await visible(row.locator('.badge.admin'));
  // the promoted user gets admin tabs live
  await neighbor.goto(communityUrl + '/map');
  await visible(neighbor.locator('nav.tabs a', { hasText: 'Grid designer' }));
  await row.getByRole('button', { name: /Actions for/ }).click();
  await founder.getByRole('menuitem', { name: /Remove admin rights/ }).click();
  await confirmDialog(founder, 'Remove admin rights');
  await row.locator('.badge.admin').waitFor({ state: 'detached', timeout: 5000 });
  // remove → neighbour is kicked out live, spot released
  await row.getByRole('button', { name: /Actions for/ }).click();
  await founder.getByRole('menuitem', { name: /Remove from community/ }).click();
  await visible(dialog(founder).getByText(/will be released/));
  await confirmDialog(founder, 'Remove member');
  await neighbor.waitForURL(u => u.pathname === '/', { timeout: 10000 });
  // rejoin, then ban, then unban
  await neighbor.goto(`${BASE}/discover`);
  await neighbor.getByLabel('Community name or code').fill(communityName);
  await neighbor.getByRole('button', { name: /Request access/ }).click();
  await founder.goto(communityUrl + '/requests');
  await founder.locator('.req', { hasText: 'Nabil' }).getByRole('button', { name: /Approve/ }).click();
  await toast(founder, /joined/);
  await founder.goto(communityUrl + '/members');
  await row.getByRole('button', { name: /Actions for/ }).click();
  await founder.getByRole('menuitem', { name: /^Ban/ }).click();
  await dialog(founder).locator('textarea, input').last().fill('Parked across two spots');
  await confirmDialog(founder, 'Ban member');
  await founder.getByRole('tab', { name: 'Banned' }).click();
  const banned = founder.locator('.member', { hasText: 'Nabil' });
  await visible(banned.getByText(/Parked across two spots/));
  await banned.getByRole('button', { name: /Actions for/ }).click();
  await founder.getByRole('menuitem', { name: /Lift ban/ }).click();
  await confirmDialog(founder, 'Lift ban');
  await founder.getByRole('tab', { name: 'Former' }).click();
  await visible(founder.locator('.member', { hasText: 'Nabil' }));
  // rejoin for later sections
  await neighbor.goto(`${BASE}/discover`);
  await neighbor.getByLabel('Community name or code').fill(communityName);
  await neighbor.getByRole('button', { name: /Request access/ }).click();
  await founder.goto(communityUrl + '/requests');
  await founder.locator('.req', { hasText: 'Nabil' }).getByRole('button', { name: /Decline/ }).click();
  await dialog(founder).locator('textarea, input').last().fill('Please use your real name');
  await confirmDialog(founder, 'Decline request');
  await neighbor.goto(BASE + '/');
  await visible(neighbor.getByText(/Please use your real name|Declined|declined/));
  await neighbor.goto(`${BASE}/discover`);
  await neighbor.getByLabel('Community name or code').fill(communityName);
  await neighbor.getByRole('button', { name: /Request access/ }).click();
  await founder.goto(communityUrl + '/requests');
  await founder.locator('.req', { hasText: 'Nabil' }).getByRole('button', { name: /Approve/ }).click();
  await toast(founder, /joined/);
});

await section('Activity: parking history, audit log with filter, member history', async () => {
  await founder.goto(communityUrl + '/activity');
  await visible(founder.locator('table tbody tr'));
  await founder.getByRole('tab', { name: 'Audit log' }).click();
  await visible(founder.locator('.timeline li', { hasText: /banned Nabil/ }));
  await founder.locator('select.filter').selectOption('LAYOUT_UPDATED');
  await visible(founder.locator('.timeline li', { hasText: /published a new layout/ }));
  await snap(founder, 'audit');
  await neighbor.goto(communityUrl + '/activity');
  await visible(neighbor.getByText(/Your parking history/));
});

await section('Settings: edit details, invite code, transfer ownership, member About view, leave', async () => {
  await founder.goto(communityUrl + '/settings');
  await founder.getByLabel('Address').fill('House 7, Road 3, Banani');
  await founder.getByRole('button', { name: 'Save changes' }).click();
  await toast(founder, /saved/);
  await visible(founder.locator('.code-box .code'));
  await neighbor.goto(communityUrl + '/settings');
  await visible(neighbor.getByText(/About Maple Court/));
  await visible(neighbor.getByText('House 7, Road 3, Banani'));
  // transfer to neighbour, then neighbour transfers back
  await founder.locator('select.grow').selectOption({ label: 'Nabil Neighbor' });
  await founder.getByRole('button', { name: 'Transfer', exact: true }).click();
  await confirmDialog(founder, 'Transfer ownership', 'Nabil Neighbor');
  await toast(founder, /now owns/);
  await neighbor.reload();
  await visible(neighbor.locator('.badge', { hasText: /owner/i }));
  await neighbor.locator('select.grow').selectOption({ label: 'Farzana Founder (admin)' });
  await neighbor.getByRole('button', { name: 'Transfer', exact: true }).click();
  await confirmDialog(neighbor, 'Transfer ownership', 'Farzana Founder');
  await toast(neighbor, /now owns/);
});

await section('Two admins edit the layout: conflict is detected', async () => {
  const owner = await newUser('owner');
  const admin = await newUser('admin');
  await login(owner, 'owner@demo.local');
  await login(admin, 'admin@demo.local');
  await openCommunity(owner, 'Lakeview Residency');
  const url = owner.url().replace(/\/map$/, '/designer');
  await owner.goto(url);
  await admin.goto(url);
  await visible(owner.locator('.pgrid.design'));
  await visible(admin.locator('.pgrid.design'));
  await owner.getByRole('radio', { name: /Road/ }).click();
  await owner.locator('.pgrid.design .pcell.t-EMPTY').first().click();
  await admin.getByRole('radio', { name: /Pillar/ }).click();
  await admin.locator('.pgrid.design .pcell.t-EMPTY').last().click();
  await admin.getByRole('button', { name: /Publish layout/ }).click();
  await toast(admin, /Layout published/);
  await visible(owner.getByText(/Another administrator published/), 10000);
  await owner.getByRole('button', { name: /Publish layout/ }).click();
  await toast(owner, /.+/);
  await owner.getByRole('button', { name: 'Reload' }).click();
  await confirmDialog(owner, 'Reload');
  await visible(owner.getByText(/All changes saved/));
  await owner.context().close();
  await admin.context().close();
});

await section('Profile: edit vehicle, wrong password error, change password, theme, sessions', async () => {
  await founder.goto(`${BASE}/profile`);
  await founder.getByLabel('Vehicle model').fill('Honda Civic Hybrid');
  await founder.getByRole('button', { name: 'Save profile' }).click();
  await toast(founder, /Profile saved/);
  await founder.getByLabel('Current password').fill('WrongPass111');
  await founder.getByLabel('New password').fill('MapleCourt2027');
  await founder.getByRole('button', { name: 'Update password' }).click();
  await visible(founder.locator('.field .error'));
  await founder.getByLabel('Current password').fill('MapleCourt2026');
  await founder.getByRole('button', { name: 'Update password' }).click();
  await toast(founder, /Password updated/);
  await founder.getByRole('radio', { name: /Dark/ }).click();
  await founder.waitForFunction(() => document.documentElement.dataset.theme === 'dark', null, { timeout: 3000 });
  await founder.reload();
  await founder.waitForFunction(() => document.documentElement.dataset.theme === 'dark', null, { timeout: 3000 });
  await snap(founder, 'profile-dark');
  await founder.getByRole('radio', { name: /Light/ }).click();
});

await section('Sessions: signing out another device ends it live', async () => {
  const laptop = await newUser('laptop');
  await login(laptop, founderEmail, 'MapleCourt2027');
  await laptop.goto(communityUrl + '/map');
  await visible(laptop.locator('.pgrid'));
  await founder.goto(`${BASE}/profile`);
  await visible(founder.getByRole('button', { name: 'Sign out others' }));
  await founder.getByRole('button', { name: 'Sign out others' }).click();
  await confirmDialog(founder, 'Sign out others');
  await laptop.waitForURL(/\/login/, { timeout: 15000 });
  await laptop.context().close();
});

await section('Leave community (member), archive community (owner)', async () => {
  // neighbour is parked: leaving checks them out
  await neighbor.goto(communityUrl + '/members');
  await neighbor.getByRole('button', { name: /Leave community/ }).click();
  await confirmDialog(neighbor, 'Leave community');
  await neighbor.waitForURL(u => u.pathname === '/');
  await founder.goto(communityUrl + '/settings');
  await founder.getByRole('button', { name: 'Archive community' }).click();
  await confirmDialog(founder, 'Archive permanently', communityName);
  await founder.waitForURL(u => u.pathname === '/');
  await founder.goto(communityUrl + '/map');
  await visible(founder.getByText(/isn't available/));
});

await section('Mobile: dashboard, map bottom sheet, designer usable, no horizontal overflow', async () => {
  const m = await newUser('mobile', { width: 390, height: 844 });
  await login(m, 'owner@demo.local');
  await openCommunity(m, 'Lakeview Residency');
  await m.locator('.pcell.t-PARKING').first().click();
  await visible(m.locator('.panel.open'));
  for (const path of ['/map', '/members', '/designer', '/activity', '/settings']) {
    await m.goto(m.url().replace(/\/(map|members|designer|activity|settings)$/, path));
    await m.waitForTimeout(600);
    const [sw, cw] = await m.evaluate(() => [document.documentElement.scrollWidth, document.documentElement.clientWidth]);
    if (sw > cw + 1) throw new Error(`${path} overflows horizontally (${sw} > ${cw})`);
  }
  await snap(m, 'mobile-designer');
  await m.context().close();
});

await section('Sign out and protected routes', async () => {
  await founder.goto(BASE + '/');
  await founder.getByRole('button', { name: 'Account menu' }).click();
  await founder.getByRole('menuitem', { name: /Sign out/ }).click();
  await founder.waitForURL(/\/login/);
  await founder.goto(communityUrl + '/map');
  await founder.waitForURL(/\/login\?returnUrl=/);
});

await browser.close();

const failed = results.filter(r => !r.ok);
console.log(`\n${results.length - failed.length}/${results.length} sections passed.`);
if (consoleErrors.length) console.log('\nBrowser console errors:\n' + [...new Set(consoleErrors)].map(e => ' - ' + e.slice(0, 300)).join('\n'));
if (failed.length || consoleErrors.length) process.exit(1);
void communityCode;
