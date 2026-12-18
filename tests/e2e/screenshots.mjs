// Takes the screenshots shown in the README, using the local demo data.
// Usage: node screenshots.mjs [baseUrl=http://localhost:5080] [outDir=../../docs/screenshots]
// Use a freshly seeded database so only the demo communities appear (e.g. the e2e server on :5090).
import { chromium } from 'playwright-core';
import { mkdirSync } from 'node:fs';

const BASE = process.argv[2] ?? 'http://localhost:5080';
const OUT = process.argv[3] ?? '../../docs/screenshots';
const CHROME = process.env.CHROME_PATH ?? (process.platform === 'win32'
  ? 'C:/Program Files/Google/Chrome/Application/chrome.exe'
  : '/usr/bin/google-chrome');
mkdirSync(OUT, { recursive: true });

const browser = await chromium.launch({ executablePath: CHROME, headless: true });
const settle = page => page.waitForTimeout(900); // let fonts, fades and live data finish

async function open(theme, viewport) {
  const ctx = await browser.newContext({ viewport, deviceScaleFactor: 1.5, colorScheme: theme });
  await ctx.addInitScript(t => localStorage.setItem('np-theme', t), theme);
  return ctx.newPage();
}
async function signIn(page, email) {
  await page.goto(`${BASE}/login`);
  await page.getByLabel('Email').fill(email);
  await page.getByLabel('Password', { exact: true }).fill('DemoPass123!');
  await page.getByRole('button', { name: /sign in/i }).click();
  await page.waitForURL(u => !u.pathname.startsWith('/login'));
  await page.goto(`${BASE}/`); // fresh load: no "Welcome back" toast in the shots
}

try {
  // Sign-in page (signed out)
  const anon = await open('light', { width: 1440, height: 1180 });
  await anon.goto(`${BASE}/login`);
  await settle(anon);
  await anon.screenshot({ path: `${OUT}/sign-in.png` });

  // Owner: dashboard, live map, designer, activity
  const owner = await open('light', { width: 1440, height: 1180 });
  await signIn(owner, 'owner@demo.local');
  await owner.getByText('Lakeview Residency').first().waitFor();
  await settle(owner);
  await owner.screenshot({ path: `${OUT}/dashboard.png` });

  await owner.getByRole('link', { name: /Lakeview Residency/ }).first().click();
  await owner.waitForURL(/\/map$/);
  await owner.locator('.pgrid .pcell').first().waitFor();
  await settle(owner);
  await owner.screenshot({ path: `${OUT}/live-map.png` });
  const community = owner.url().replace(/\/map$/, '');

  await owner.goto(`${community}/designer`);
  await owner.locator('.pgrid, .dgrid, [class*=grid]').first().waitFor();
  await settle(owner);
  await owner.screenshot({ path: `${OUT}/layout-designer.png` });

  await owner.goto(`${community}/activity`);
  await settle(owner);
  await owner.screenshot({ path: `${OUT}/activity.png` });

  // Dark theme map
  const dark = await open('dark', { width: 1440, height: 1180 });
  await signIn(dark, 'member@demo.local');
  await dark.goto(`${community}/map`);
  await dark.locator('.pgrid .pcell').first().waitFor();
  await settle(dark);
  await dark.screenshot({ path: `${OUT}/live-map-dark.png` });

  // Phone
  const phone = await open('light', { width: 390, height: 844 });
  await signIn(phone, 'member@demo.local');
  await phone.goto(`${community}/map`);
  await phone.locator('.pgrid .pcell').first().waitFor();
  await settle(phone);
  await phone.screenshot({ path: `${OUT}/mobile-map.png` });

  console.log('Saved screenshots to', OUT);
} finally {
  await browser.close();
}
