import { expect } from '@playwright/test';
import { mockApi, product, test } from './fixtures';
import { expectTextContrast } from './contrast-helpers';

for (const mode of ['light', 'dark'] as const) {
  test(`list component surfaces and numeric cells remain readable in ${mode}`, async ({ page }, info) => {
    await page.emulateMedia({ colorScheme: mode });
    await mockApi(page, [product(1, 'Alpha', '1234567890123.45')]);
    await page.goto('/catalogue/product');
    await expect(page.getByTestId('page-title')).toHaveClass('page-heading');
    await expect(page.getByTestId('action-create')).toHaveClass(/\bbtn-primary\b/);
    const phone = info.project.name === 'phone';
    const row = page.getByTestId(phone ? 'card' : 'grid-row');
    await expect(row).toContainText('1,234,567,890,123.45');
    const numeric = phone ? row.locator('.numeric-value').filter({ hasText: '1,234,567,890,123.45' }) : row.locator('[data-col="price"]');
    await expect(numeric).toHaveClass(/\bnumeric-value\b/);
    expect(await numeric.evaluate((el) => getComputedStyle(el).textAlign)).toBe('right');
    await expectTextContrast(page.getByTestId('page-title'), 4.5, `list heading ${mode}`);
    await expectTextContrast(numeric, 4.5, `list price ${mode}`);
    await expectTextContrast(page.getByTestId('row-count'), 4.5, `list count ${mode}`);
  });
}
