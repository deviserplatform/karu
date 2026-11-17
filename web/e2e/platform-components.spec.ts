import { expect } from '@playwright/test';
import { mockApi, mockSession, test } from './fixtures';
import { expectTextContrast } from './contrast-helpers';

for (const mode of ['light', 'dark'] as const) {
  test(`sign-in controls and isolated unknown-template error remain readable in ${mode}`, async ({ page }) => {
    await page.emulateMedia({ colorScheme: mode });
    await mockApi(page, []);
    await mockSession(page, { user: null });
    await page.goto('/');
    await expect(page.getByTestId('page-title')).toHaveClass('page-heading');
    const button = page.getByTestId('sign-in-manager.dev');
    await expect(button).toHaveClass(/\bbtn-secondary\b/);
    await expectTextContrast(button.locator('.text-medium'), 4.5, `sign-in user ${mode}`);
    await expectTextContrast(button.getByTestId('dev-user-roles'), 4.5, `sign-in roles ${mode}`);
    const unknown = await page.context().newPage();
    await unknown.emulateMedia({ colorScheme: mode });
    await mockApi(unknown, []);
    await unknown.goto('/catalogue/mystery');
    await expect(unknown.getByTestId('unknown-template')).toHaveClass(/\balert-error\b/);
    await expectTextContrast(unknown.getByTestId('unknown-template'), 4.5, `unknown template ${mode}`);
    await unknown.close();
  });
}
