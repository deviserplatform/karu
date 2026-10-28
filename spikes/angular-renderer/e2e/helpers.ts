import { Page, TestInfo, expect } from '@playwright/test';
import path from 'node:path';

export const evidence = (name: string) => path.resolve(__dirname, '..', 'evidence', name);

export async function reset(page: Page) {
  const r = await page.request.post('/api/_reset');
  expect(r.ok()).toBeTruthy();
}

export const isPhone = (ti: TestInfo) => ti.project.name === 'phone';

/** Pick a runtime theme from the shell and wait until the CSS variable changed. */
export async function useTheme(page: Page, theme: string) {
  const before = await primary600(page);
  await page.getByTestId('theme').selectOption(theme);
  if (theme !== 'default') await expect.poll(() => primary600(page)).not.toBe(before);
}

export const primary600 = (page: Page) =>
  page.evaluate(() => getComputedStyle(document.documentElement).getPropertyValue('--color-primary-600').trim());

export async function shot(page: Page, ti: TestInfo, name: string) {
  await page.evaluate(() => document.fonts.ready);
  const file = evidence(`${name}-${ti.project.name}.png`);
  await page.screenshot({ path: file, fullPage: true });
  return file;
}
