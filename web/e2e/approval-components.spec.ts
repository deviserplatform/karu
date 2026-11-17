import { expect } from '@playwright/test';
import { approvalRequest, mockApi, mockRecordApprovals, product, test } from './fixtures';
import { expectTextContrast } from './contrast-helpers';

const statuses = ['Pending', 'Active', 'Approved', 'Rejected', 'Waiting', 'Skipped', 'Cancelled', 'constructor', '__proto__', 'toString'];
const variants = ['primary', 'primary', 'success', 'danger', 'neutral', 'neutral', 'neutral', 'neutral', 'neutral', 'neutral'];
for (const mode of ['light', 'dark'] as const) {
  test(`approval badge semantics include unknown prototype names and remain readable in ${mode}`, async ({ page }) => {
    await page.emulateMedia({ colorScheme: mode });
    await mockApi(page, [product(7, 'Approval product')], { approvals: true });
    await mockRecordApprovals(page, { 7: statuses.map((status, i) => approvalRequest(i + 1, [], { status })) });
    await page.goto('/catalogue/product/7');
    const requests = page.getByTestId('approval-request');
    await expect(requests).toHaveCount(statuses.length);
    for (const [i, status] of statuses.entries()) {
      const badge = requests.nth(i).getByTestId('approval-status').first();
      await expect(badge).toHaveText(status);
      await expect(badge).toHaveClass(`badge badge-${variants[i]}`);
      await expectTextContrast(badge, 4.5, `${status} badge ${mode}`);
    }
  });
}
