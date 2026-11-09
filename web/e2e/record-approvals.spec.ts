// Mock-only cases for the record Approvals list on the detail page (web-renderer: Approvals list on the record).
import { expect } from '@playwright/test';
import type { Locator, Page } from '@playwright/test';
import {
  BRANDS, PRODUCT_APPROVAL, approvalAssignment, approvalRequest, approvalRequests, approvalStep, mockApi, mockRecordApprovals, product, test,
} from './fixtures';

type TI = { project: { name: string } };
const isPhone = (ti: TI) => ti.project.name === 'phone';
const tv55 = () => product(7, '55" OLED TV', '1299.00', 'TV-55-OLED', BRANDS[0]);
/** The assignments a viewport shows: cards below `md`, table rows from `md` (the other copy is hidden). */
const assignments = (scope: Page | Locator) => scope.locator('[data-testid="approval-assignment"]:visible');
const status = (scope: Locator) => scope.getByTestId('approval-status').first();

const rejectedThenPending = () => [
  approvalRequest(9, [approvalStep([
    approvalAssignment(21, 'manager.dev', { canDecide: true }),
    approvalAssignment(22, 'admin.dev'),
  ])], { requestedAt: '2026-11-08T11:00:00.000Z' }),
  approvalRequest(8, [approvalStep([
    approvalAssignment(12, 'manager.dev', { status: 'Rejected', comment: 'Not ready', decidedAt: '2026-11-08T10:30:00.000Z' }),
    approvalAssignment(13, 'admin.dev', { status: 'Cancelled' }),
  ], { status: 'Cancelled', completedAt: '2026-11-08T10:30:00.000Z' })], { status: 'Rejected', completedAt: '2026-11-08T10:30:00.000Z' }),
];

test.describe('record approvals list', () => {
  test('rejected then pending: newest first with labels, statuses and the rejection comment', async ({ page }, ti) => {
    await mockApi(page, [tv55()], { approvals: true });
    const approvals = await mockRecordApprovals(page, { 7: rejectedThenPending() });
    await page.goto('/catalogue/product/7');
    const list = page.getByTestId('record-approvals');
    await expect(list.getByRole('heading', { name: 'Approvals' })).toBeVisible();
    const requests = list.getByTestId('approval-request');
    await expect(requests).toHaveCount(2);
    const [pending, rejected] = [requests.nth(0), requests.nth(1)];
    await expect(pending.getByTestId('approval-request-label')).toHaveText('Product approval');
    await expect(status(pending)).toHaveText('Pending');
    await expect(pending.getByTestId('approval-step-label')).toHaveText('Manager review');
    await expect(pending.getByTestId('approval-step').getByTestId('approval-status')).toHaveText('Active');
    await expect(assignments(pending)).toHaveCount(2);
    await expect(assignments(pending).nth(0).locator('[data-col="approver"]')).toContainText('manager.dev');
    await expect(assignments(pending).nth(0).locator('[data-col="status"]')).toContainText('Pending');

    await expect(status(rejected)).toHaveText('Rejected');
    const decided = assignments(rejected).nth(0);
    await expect(decided.locator('[data-col="approver"]')).toContainText('manager.dev');
    await expect(decided.locator('[data-col="status"]')).toContainText('Rejected');
    await expect(decided.locator('[data-col="comment"]')).toContainText('Not ready');
    await expect(decided.locator('[data-col="decidedAt"]')).toContainText('2026');
    await expect(assignments(rejected).nth(1).locator('[data-col="status"]')).toContainText('Cancelled');

    expect(approvals.requests.map((u) => u.pathname + u.search)).toEqual(['/api/approvals/record/catalogue/Product/7']);
    if (isPhone(ti)) await expect(list.locator('table').first()).toBeHidden();
    else await expect(list.locator('table').first()).toBeVisible();
    // The record form is still there and works as before.
    await expect(page.getByTestId('field-sku')).toHaveValue('TV-55-OLED');
  });

  test('two steps, one Skipped without assignments; empty comments are shown empty', async ({ page }) => {
    await mockApi(page, [tv55()], { approvals: true, approvalDefinitions: [{
      ...PRODUCT_APPROVAL,
      steps: [...PRODUCT_APPROVAL.steps, { name: 'FinanceReview', label: { key: 'catalogue.approvals.ProductApproval.steps.FinanceReview', text: 'Finance review' } }],
    }] });
    await mockRecordApprovals(page, { 7: [approvalRequest(9, [
      approvalStep([
        approvalAssignment(21, 'manager.dev', { status: 'Approved', comment: '', decidedAt: '2026-11-08T10:30:00.000Z' }),
        approvalAssignment(22, 'admin.dev', { status: 'Approved', comment: null, decidedAt: '2026-11-08T10:31:00.000Z' }),
      ], { status: 'Approved' }),
      approvalStep([], { stepNo: 2, stepName: 'FinanceReview', status: 'Skipped', activatedAt: null, completedAt: '2026-11-08T10:31:00.000Z' }),
    ], { status: 'Approved' })] });
    await page.goto('/catalogue/product/7');
    const steps = page.getByTestId('approval-step');
    await expect(steps).toHaveCount(2);
    await expect(steps.nth(1).getByTestId('approval-step-label')).toHaveText('Finance review');
    await expect(steps.nth(1).getByTestId('approval-status')).toHaveText('Skipped');
    await expect(steps.nth(1).getByTestId('approval-assignment')).toHaveCount(0);
    for (const a of await assignments(steps.nth(0)).all()) {
      await expect(a.locator('[data-col="comment"]')).not.toContainText('null');
      expect((await a.locator('[data-col="comment"]').innerText()).replace('Comment', '').trim()).toBe('');
    }
    await expect(page.getByTestId('record-approvals')).not.toContainText('null');
  });

  test('no approvals metadata: no request and no list', async ({ page }) => {
    const seen = approvalRequests(page);
    await mockApi(page, [tv55()]);
    await page.goto('/catalogue/product/7');
    await expect(page.getByTestId('field-sku')).toHaveValue('TV-55-OLED');
    await expect(page.getByTestId('record-approvals')).toHaveCount(0);
    expect(seen).toEqual([]);
  });

  test('a record without runs shows the empty state', async ({ page }) => {
    await mockApi(page, [tv55()], { approvals: true });
    await mockRecordApprovals(page, {});
    await page.goto('/catalogue/product/7');
    await expect(page.getByTestId('record-approvals-empty')).toHaveText('No approvals on this record.');
    await expect(page.getByTestId('approval-request')).toHaveCount(0);
  });

  for (const [code, reply, message] of [
    [403, { status: 403, json: { errors: [{ field: null, code: 'forbidden', message: 'Your roles do not allow read on Product.' }] } }, 'Your roles do not allow read on Product.'],
    [404, { status: 404, json: { errors: [{ field: null, code: 'notFound', message: 'catalogue/Product 7 was not found.' }] } }, 'catalogue/Product 7 was not found.'],
  ] as const) {
    test(`a ${code} from the record approvals endpoint shows its message and keeps the record form`, async ({ page }) => {
      const mock = await mockApi(page, [tv55()], { approvals: true });
      const approvals = await mockRecordApprovals(page, { 7: rejectedThenPending() });
      approvals.failures.push(reply);
      await page.goto('/catalogue/product/7');
      await expect(page.getByTestId('record-approvals-errors')).toHaveText(message);
      await expect(page.getByTestId('approval-request')).toHaveCount(0);
      await expect(page.getByTestId('record-approvals-empty')).toHaveCount(0);
      await expect(page.getByTestId('not-found')).toHaveCount(0);
      await page.getByTestId('field-price').fill('1199.00');
      await page.getByTestId('save').click();
      await expect(page.getByTestId('saved')).toHaveText('Saved');
      expect(mock.puts).toHaveLength(1);
    });
  }

  test('a run of a definition metadata does not list shows raw names', async ({ page }) => {
    await mockApi(page, [tv55()], { approvals: true });
    await mockRecordApprovals(page, { 7: [
      approvalRequest(9, [approvalStep([approvalAssignment(21, 'manager.dev')])]),
      approvalRequest(3, [approvalStep([approvalAssignment(5, 'admin.dev', { status: 'Approved', comment: 'Fine', decidedAt: '2026-01-02T03:04:05.000Z' })],
        { stepName: 'LegacyCheck', status: 'Approved' })], { definition: 'Catalogue.OldReview', status: 'Approved' }),
    ] });
    await page.goto('/catalogue/product/7');
    const old = page.getByTestId('approval-request').nth(1);
    await expect(old.getByTestId('approval-request-label')).toHaveText('Catalogue.OldReview');
    await expect(old.getByTestId('approval-step-label')).toHaveText('LegacyCheck');
    await expect(status(old)).toHaveText('Approved');
    await expect(assignments(old).first().locator('[data-col="comment"]')).toContainText('Fine');
    await expect(page.getByTestId('approval-request').nth(0).getByTestId('approval-request-label')).toHaveText('Product approval');
  });

  test('phone layout has no horizontal scroll', async ({ page }, ti) => {
    test.skip(!isPhone(ti), 'phone viewport only');
    await mockApi(page, [tv55()], { approvals: true });
    await mockRecordApprovals(page, { 7: [approvalRequest(9, [approvalStep([approvalAssignment(21, 'a.very.long.approver.name.without.spaces@example.dev',
      { status: 'Rejected', comment: 'A-very-long-comment-without-any-spaces-that-must-wrap-inside-the-card-instead-of-overflowing', decidedAt: '2026-11-08T10:30:00.000Z' })])])] });
    await page.goto('/catalogue/product/7');
    await expect(assignments(page)).toHaveCount(1);
    const { scroll, client } = await page.evaluate(() => ({ scroll: document.documentElement.scrollWidth, client: document.documentElement.clientWidth }));
    expect(scroll).toBeLessThanOrEqual(client);
  });
});
