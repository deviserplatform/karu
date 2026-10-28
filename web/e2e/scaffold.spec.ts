import { test, expect } from '@playwright/test';

test('scaffold page has the app title', async ({ page }) => {
  await page.goto('/');
  await expect(page).toHaveTitle('KaruWeb');
});
