// Takes the three screenshots shown in the README.
// Usage: node screenshots.mjs [baseUrl=http://localhost:5090] [outDir=../../docs/screenshots]
// Use a freshly seeded database (demo + sample communities), e.g. the e2e server on :5090.
import { chromium } from 'playwright-core';
import { mkdirSync } from 'node:fs';

const BASE = process.argv[2] ?? 'http://localhost:5090';
const OUT = process.argv[3] ?? '../../docs/screenshots';
const MAP_COMMUNITY = 'Banani Lake View Apartments';
const CHROME = process.env.CHROME_PATH ?? (process.platform === 'win32'
  ? 'C:/Program Files/Google/Chrome/Application/chrome.exe'
  : '/usr/bin/google-chrome');
mkdirSync(OUT, { recursive: true });

const browser = await chromium.launch({ executablePath: CHROME, headless: true });
const settle = page => page.waitForTimeout(900); // let fonts, fades and live data finish
// Toasts and the "Sample" tag are noise in a README picture.
const tidy = page => page.addStyleTag({ content: '.toast, .toasts, [class*=toast] { display: none !important; } .badge.warn { display: none !important; }' });

async function signIn(email) {
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 1000 }, deviceScaleFactor: 1.5, colorScheme: 'light' });
  await ctx.addInitScript(() => localStorage.setItem('np-theme', 'light'));
  const page = await ctx.newPage();
  await page.goto(`${BASE}/login`);
  await page.getByLabel('Email').fill(email);
  await page.getByLabel('Password', { exact: true }).fill('DemoPass123!');
  await page.getByRole('button', { name: /sign in/i }).click();
  await page.waitForURL(u => !u.pathname.startsWith('/login'));
  return page;
}

try {
  const member = await signIn('member@demo.local');

  // 1. Find a community: random open and approval-only communities
  await member.goto(`${BASE}/discover`);
  await member.locator('.result').nth(4).waitFor();
  await tidy(member);
  await member.evaluate(() => document.activeElement?.blur());
  await settle(member);
  await member.screenshot({ path: `${OUT}/find-community.png` });

  // 2. Live map of a busy community, with one taken spot selected
  await member.getByLabel('Community name or code').fill(MAP_COMMUNITY);
  await member.locator('.result', { hasText: MAP_COMMUNITY }).getByRole('button', { name: /Join now/ }).click();
  await member.waitForURL(/\/map$/);
  await member.locator('.pgrid .pcell.s-OCCUPIED').first().waitFor();
  await tidy(member);
  await member.locator('.pgrid .pcell.s-OCCUPIED').nth(2).click();
  await settle(member);
  await member.screenshot({ path: `${OUT}/live-map.png` });

  // 3. Layout designer (owner of the demo community)
  const owner = await signIn('owner@demo.local');
  await owner.getByRole('link', { name: /Lakeview Residency/ }).first().click();
  await owner.waitForURL(/\/map$/);
  await owner.goto(owner.url().replace(/\/map$/, '/designer'));
  await owner.locator('.pgrid').first().waitFor();
  await tidy(owner);
  await settle(owner);
  await owner.screenshot({ path: `${OUT}/layout-designer.png` });

  console.log('Saved screenshots to', OUT);
} finally {
  await browser.close();
}
