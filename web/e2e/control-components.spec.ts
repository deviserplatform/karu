import { expect } from '@playwright/test';
import { mockApi, product, test } from './fixtures';
import { expectTextContrast } from './contrast-helpers';

for (const mode of ['light', 'dark'] as const) {
  test(`shared fields, invalid state and lookup use component styles in ${mode}`, async ({ page }) => {
    await page.emulateMedia({ colorScheme: mode });
    await mockApi(page, [product(1, 'Alpha')]);
    await page.goto('/catalogue/product/new');
    await expect(page.getByTestId('field-name')).toHaveClass(/\binput\b/);
    await expect(page.locator('label[for="f-name"]')).toHaveClass('field-label');
    await expect(page.getByTestId('field-price')).toHaveClass(/\bnumeric-value\b/);
    await page.getByTestId('save').click();
    await expect(page.getByTestId('error-name')).toBeVisible();
    await expect(page.getByTestId('error-name')).toHaveClass('field-error');
    await expect(page.getByTestId('field-name')).toHaveAttribute('aria-invalid', 'true');
    await expectTextContrast(page.getByTestId('error-name'), 4.5, `field error ${mode}`);
    await page.getByTestId('field-name').fill('Valid name');
    await expect(page.getByTestId('error-name')).toHaveCount(0);
    const lookup = page.getByTestId('field-brand');
    await lookup.fill('Lu');
    const option = page.getByRole('option', { name: 'Lumina', exact: true });
    await expect(option).toHaveClass('lookup-option');
    await expect(page.getByTestId('options-brand')).toHaveClass(/\blookup-options\b/);
    await expectTextContrast(option, 4.5, `lookup option ${mode}`);
    await lookup.press('Enter');
    await expect(lookup).toHaveValue('Lumina');
    await expect(page.getByTestId('options-brand')).toHaveCount(0);
  });
}
