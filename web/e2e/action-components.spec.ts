import { expect } from '@playwright/test';
import { mockApi, product, test, withActions } from './fixtures';
import { expectTextContrast } from './contrast-helpers';

for (const mode of ['light', 'dark'] as const) {
  test(`action intent, native dialog and current/done/unreached progress in ${mode}`, async ({ page }) => {
    await page.emulateMedia({ colorScheme: mode });
    await mockApi(page, [withActions({ ...product(1, 'Active TV'), status: 'Active' }, ['update', 'DiscontinueProduct'])], { lifecycle: true });
    await page.goto('/catalogue/product/1');
    const labels = page.getByTestId('state-step-label');
    await expect(labels).toHaveCount(3);
    await expect(labels.nth(0)).toHaveClass(/\bprogress-step-done\b/);
    await expect(labels.nth(1)).toHaveClass(/\bprogress-step-current\b/);
    await expect(labels.nth(2)).toHaveClass(/\bprogress-step\b/);
    await expect(labels.nth(2)).not.toHaveClass(/progress-step-(current|done)/);
    for (let i = 0; i < 3; i++) await expectTextContrast(labels.nth(i), 4.5, `progress ${i} ${mode}`);
    const action = page.getByTestId('record-action-DiscontinueProduct');
    await expect(action).toHaveClass(/\bbtn-danger\b/);
    await expectTextContrast(action, 4.5, `danger action ${mode}`);
    await action.click();
    const dialog = page.getByTestId('confirm-dialog');
    await expect(dialog).toBeVisible();
    await expect(dialog).toHaveClass('dialog');
    expect(await dialog.evaluate((el) => el instanceof HTMLDialogElement && el.open)).toBe(true);
    await expect(page.getByTestId('confirm-ok')).toHaveClass(/\bbtn-danger\b/);
    await expectTextContrast(page.getByTestId('confirm-ok'), 4.5, `danger confirm ${mode}`);
    await page.keyboard.press('Escape');
    await expect(dialog).toHaveCount(0);
  });
}
