// Mock-only cases for the decision buttons and dialog (web-renderer: Decision buttons, Decision dialog, Lists follow a
// decision) on My approvals and on the record's Approvals list.
import { expect } from '@playwright/test';
import type { Page } from '@playwright/test';
import {
  BRANDS, actionsFor, approvalAssignment, approvalNotPending, approvalRequest, approvalStep, decisionForbidden, invalidComment,
  mockApi, mockDecisions, mockPending, mockRecordApprovals, modelChanged, pendingItem, product, test, withActions,
} from './fixtures';

type TI = { project: { name: string } };
const isPhone = (ti: TI) => ti.project.name === 'phone';
const tv55 = () => product(7, '55" OLED TV', '1299.00', 'TV-55-OLED', BRANDS[0]);
/** My approvals rows of the viewport: cards below `md`, table rows from `md`. */
const rows = (page: Page, ti: TI) => (isPhone(ti) ? page.getByTestId('approval-card') : page.getByTestId('approval-row'));
const row = (page: Page, ti: TI, assignment: number) => rows(page, ti).and(page.locator(`[data-assignment="${assignment}"]`));
/** A record assignment of the viewport (the table and the cards each hold one copy; one is hidden). */
const assignment = (page: Page, id: number) => page.locator(`[data-testid="approval-assignment"][data-assignment="${id}"]:visible`);
const dialog = (page: Page) => page.getByTestId('input-dialog');

async function openMyApprovals(page: Page, items = [pendingItem(12, 7, '55" OLED TV')]) {
  await mockApi(page, [tv55()], { approvals: true });
  const pending = await mockPending(page, items);
  return { pending };
}

test.describe('decision dialog', () => {
  test('only own assignment has decision buttons on the record', async ({ page }) => {
    await mockApi(page, [tv55()], { approvals: true });
    await mockRecordApprovals(page, { 7: [approvalRequest(9, [approvalStep([
      approvalAssignment(21, 'manager.dev', { canDecide: true }),
      approvalAssignment(22, 'admin.dev', { canDecide: false }),
    ])])] });
    await page.goto('/catalogue/product/7');
    await expect(assignment(page, 21).getByTestId('decision-Approved')).toHaveText('Approve');
    await expect(assignment(page, 21).getByTestId('decision-Rejected')).toHaveText('Reject');
    await expect(assignment(page, 21).getByTestId('decision-Approved')).toHaveAttribute('data-intent', 'primary');
    await expect(assignment(page, 21).getByTestId('decision-Rejected')).toHaveAttribute('data-intent', 'danger');
    await expect(assignment(page, 22)).toBeVisible();
    await expect(assignment(page, 22).getByTestId('decision-buttons')).toHaveCount(0);
  });

  test('approve with a comment posts { decision, comment }', async ({ page }, ti) => {
    await openMyApprovals(page);
    const decisions = await mockDecisions(page);
    await page.goto('/approvals');
    await row(page, ti, 12).getByTestId('decision-Approved').click();
    await expect(dialog(page)).toBeVisible();
    await expect(page.getByTestId('input-title')).toHaveText('Approve');
    await expect(page.getByTestId('field-comment')).toBeVisible();
    await page.getByTestId('field-comment').fill('Looks good');
    await page.getByTestId('input-submit').click();
    await expect(dialog(page)).toHaveCount(0);
    expect(decisions.posts).toEqual([{ assignmentId: 12, body: { decision: 'Approved', comment: 'Looks good' } }]);
  });

  test('reject without a comment posts an empty comment', async ({ page }, ti) => {
    await openMyApprovals(page);
    const decisions = await mockDecisions(page);
    await page.goto('/approvals');
    await row(page, ti, 12).getByTestId('decision-Rejected').click();
    await expect(page.getByTestId('input-title')).toHaveText('Reject');
    await page.getByTestId('input-submit').click();
    await expect(dialog(page)).toHaveCount(0);
    expect(decisions.posts).toEqual([{ assignmentId: 12, body: { decision: 'Rejected', comment: '' } }]);
  });

  test('comment too long shows the max-length message and sends nothing', async ({ page }, ti) => {
    await openMyApprovals(page);
    const decisions = await mockDecisions(page);
    await page.goto('/approvals');
    await row(page, ti, 12).getByTestId('decision-Approved').click();
    await page.getByTestId('field-comment').fill('x'.repeat(2001));
    await page.getByTestId('input-submit').click();
    await expect(page.getByTestId('error-comment')).toHaveText('Comment must be at most 2000 characters.');
    await expect(dialog(page)).toBeVisible();
    expect(decisions.posts).toEqual([]);
  });

  test('cancel by button and by Escape sends nothing', async ({ page }, ti) => {
    const { pending } = await openMyApprovals(page);
    const decisions = await mockDecisions(page);
    await page.goto('/approvals');
    await expect(rows(page, ti)).toHaveCount(1);
    const loads = pending.requests.length;
    await row(page, ti, 12).getByTestId('decision-Approved').click();
    await page.getByTestId('field-comment').fill('not sent');
    await page.getByTestId('input-cancel').click();
    await expect(dialog(page)).toHaveCount(0);
    await row(page, ti, 12).getByTestId('decision-Rejected').click();
    await expect(dialog(page)).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(dialog(page)).toHaveCount(0);
    expect(decisions.posts).toEqual([]);
    expect(pending.requests.length).toBe(loads); // a plain cancel needs no reload
    await expect(rows(page, ti)).toHaveCount(1);
  });

  test('keyboard only: Tab to the button, Enter, type, Enter submits', async ({ page }, ti) => {
    await openMyApprovals(page);
    const decisions = await mockDecisions(page);
    await page.goto('/approvals');
    await row(page, ti, 12).getByTestId('approval-record-link').focus();
    await page.keyboard.press('Tab');
    await expect(row(page, ti, 12).getByTestId('decision-Approved')).toBeFocused();
    await page.keyboard.press('Enter');
    await expect(dialog(page)).toBeVisible();
    await expect(page.getByTestId('field-comment')).toBeFocused();
    await page.keyboard.type('Fine by me');
    await page.keyboard.press('Enter');
    await expect(dialog(page)).toHaveCount(0);
    expect(decisions.posts).toEqual([{ assignmentId: 12, body: { decision: 'Approved', comment: 'Fine by me' } }]);
  });

  test('approved row leaves My approvals', async ({ page }, ti) => {
    const { pending } = await openMyApprovals(page);
    await mockDecisions(page, (id) => { pending.items = pending.items.filter((i) => i.assignmentId !== id); });
    await page.goto('/approvals');
    await expect(rows(page, ti)).toHaveCount(1);
    const loads = pending.requests.length;
    await row(page, ti, 12).getByTestId('decision-Approved').click();
    await page.getByTestId('input-submit').click();
    await expect(page.getByTestId('approvals-empty')).toHaveText('No approvals are waiting for you.');
    expect(pending.requests.length).toBe(loads + 1);
    expect(pending.requests[pending.requests.length - 1].search).toBe('?page=1&size=25');
  });

  test('deciding the last row of page 2 goes back a page', async ({ page }, ti) => {
    const { pending } = await openMyApprovals(page, Array.from({ length: 26 }, (_, i) => pendingItem(i + 1, i + 1, `Product ${i + 1}`)));
    await mockDecisions(page, (id) => { pending.items = pending.items.filter((i) => i.assignmentId !== id); });
    await page.goto('/approvals');
    await page.getByTestId('approvals-next').click();
    await expect(rows(page, ti)).toHaveCount(1);
    await row(page, ti, 26).getByTestId('decision-Approved').click();
    await page.getByTestId('input-submit').click();
    await expect(rows(page, ti)).toHaveCount(25);
    await expect(page.getByTestId('approvals-pager-status')).toHaveText('Approvals 1–25 of 25');
    expect(pending.requests.slice(-2).map((u) => u.search)).toEqual(['?page=2&size=25', '?page=1&size=25']);
  });

  test('no optimistic removal while the decision is in flight', async ({ page }, ti) => {
    const { pending } = await openMyApprovals(page);
    const decisions = await mockDecisions(page, (id) => { pending.items = pending.items.filter((i) => i.assignmentId !== id); });
    decisions.hold = true;
    await page.goto('/approvals');
    await row(page, ti, 12).getByTestId('decision-Approved').click();
    await page.getByTestId('input-submit').click();
    await expect.poll(() => decisions.posts.length).toBe(1);
    await expect(page.getByTestId('input-submit')).toBeDisabled();
    await expect(row(page, ti, 12)).toBeVisible();
    await expect(page.getByTestId('approvals-total')).toHaveText('1 waiting');
    decisions.release();
    await expect(page.getByTestId('approvals-empty')).toBeVisible();
  });

  test('record follows the approval: record, progress and Approvals list reload', async ({ page }) => {
    const mock = await mockApi(page, [withActions({ ...tv55(), status: 'Draft' }, actionsFor('Draft'))], { approvals: true, lifecycle: true });
    const runs = await mockRecordApprovals(page, { 7: [approvalRequest(9, [approvalStep([approvalAssignment(21, 'manager.dev', { canDecide: true })])])] });
    await mockDecisions(page, () => {
      mock.products[0] = withActions({ ...mock.products[0], status: 'Active' }, actionsFor('Active'));
      runs.records.set(7, [approvalRequest(9, [approvalStep([approvalAssignment(21, 'manager.dev', {
        status: 'Approved', comment: 'Ready', decidedAt: '2026-11-08T10:30:00.000Z',
      })], { status: 'Approved' })], { status: 'Approved' })]);
    });
    await page.goto('/catalogue/product/7');
    await expect(page.locator('[data-testid="state-step"][aria-current="step"]')).toHaveAttribute('data-value', 'Draft');
    const reads = mock.reads.length;
    const lists = runs.requests.length;
    await assignment(page, 21).getByTestId('decision-Approved').click();
    await page.getByTestId('field-comment').fill('Ready');
    await page.getByTestId('input-submit').click();
    await expect(page.locator('[data-testid="state-step"][aria-current="step"]')).toHaveAttribute('data-value', 'Active');
    await expect(assignment(page, 21).locator('[data-col="status"]')).toContainText('Approved');
    await expect(assignment(page, 21).locator('[data-col="comment"]')).toContainText('Ready');
    await expect(assignment(page, 21).getByTestId('decision-buttons')).toHaveCount(0);
    expect(mock.reads.length).toBe(reads + 1);
    expect(runs.requests.length).toBe(lists + 1);
  });

  const refusals = [
    ['409 approvalNotPending', approvalNotPending(), 'This approval is no longer pending.'],
    ['403 forbidden', decisionForbidden(), 'You may not decide this approval.'],
    ['409 modelChanged', modelChanged(), 'The model has changed since this approval was requested; cancel this run before starting another.'],
  ] as const;
  for (const [name, reply, message] of refusals) {
    test(`${name} on My approvals: message in the dialog, list reloads after closing`, async ({ page }, ti) => {
      const { pending } = await openMyApprovals(page);
      const decisions = await mockDecisions(page);
      decisions.answers.set(12, reply);
      await page.goto('/approvals');
      await expect(rows(page, ti)).toHaveCount(1);
      const loads = pending.requests.length;
      await row(page, ti, 12).getByTestId('decision-Approved').click();
      await page.getByTestId('input-submit').click();
      await expect(page.getByTestId('input-errors')).toHaveText(message);
      await expect(dialog(page)).toBeVisible();
      expect(pending.requests.length).toBe(loads); // nothing removed or reloaded while the dialog is open
      await page.getByTestId('input-cancel').click();
      await expect(dialog(page)).toHaveCount(0);
      await expect.poll(() => pending.requests.length).toBe(loads + 1);
    });
  }

  test('409 on the record: message in the dialog, the Approvals list reloads after closing', async ({ page }) => {
    await mockApi(page, [tv55()], { approvals: true });
    const runs = await mockRecordApprovals(page, { 7: [approvalRequest(9, [approvalStep([approvalAssignment(21, 'manager.dev', { canDecide: true })])])] });
    const decisions = await mockDecisions(page);
    decisions.answers.set(21, approvalNotPending());
    await page.goto('/catalogue/product/7');
    await expect(assignment(page, 21)).toBeVisible();
    const lists = runs.requests.length;
    await assignment(page, 21).getByTestId('decision-Rejected').click();
    await page.getByTestId('input-submit').click();
    await expect(page.getByTestId('input-errors')).toHaveText('This approval is no longer pending.');
    await page.keyboard.press('Escape');
    await expect(dialog(page)).toHaveCount(0);
    await expect.poll(() => runs.requests.length).toBe(lists + 1);
  });

  test('422 invalidComment is placed under the comment', async ({ page }, ti) => {
    await openMyApprovals(page);
    const decisions = await mockDecisions(page);
    decisions.answers.set(12, invalidComment());
    await page.goto('/approvals');
    await row(page, ti, 12).getByTestId('decision-Approved').click();
    await page.getByTestId('field-comment').fill('short');
    await page.getByTestId('input-submit').click();
    await expect(page.getByTestId('error-comment')).toHaveText('Comment must be a string of at most 2000 characters.');
    await expect(page.getByTestId('input-errors')).toHaveCount(0);
    await expect(dialog(page)).toBeVisible();
  });
});
