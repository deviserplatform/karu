import { expect, test } from '@playwright/test';
import { BRANDS, PRODUCT_APPROVAL, approvalAssignment, approvalRequest, approvalStep, mockApi,
  mockDecisions, mockRecordApprovals, mockSession, product } from './fixtures';

// This owned fixture keeps the existing one-step mocks intact before the real sample switches.
test('separate Manager and Finance reviews keep Draft until the final decision', async ({ page }) => {
  const definitions = [{ ...PRODUCT_APPROVAL, steps: [...PRODUCT_APPROVAL.steps,
    { name: 'FinanceReview', label: { key: 'finance', text: 'Finance review' } }] }];
  const p = product(7, 'Compatibility product', '100.00', 'COMPAT', BRANDS[0]);
  p.status = 'Draft';
  const api = await mockApi(page, [p], { approvals: true, approvalDefinitions: definitions });
  const session = await mockSession(page, { user: 'manager.dev', metadata: { approvals: true, approvalDefinitions: definitions },
    devUsers: [{ name: 'manager.dev', roles: ['Manager'] }, { name: 'finance.dev', roles: ['Finance'] }] });
  const manager = approvalStep([approvalAssignment(21, 'manager.dev', { canDecide: true })]);
  const finance = approvalStep([], { stepNo: 2, stepName: 'FinanceReview', status: 'Waiting', activatedAt: null });
  const run = approvalRequest(9, [manager, finance]);
  const history = await mockRecordApprovals(page, { 7: [run] });
  const actors: string[] = [];
  const decisions = await mockDecisions(page, (id) => {
    actors.push(session.user!);
    if (id === 21) {
      expect(session.user).toBe('manager.dev');
      manager.status = 'Approved'; manager.assignments[0].status = 'Approved'; manager.assignments[0].canDecide = false;
      finance.status = 'Active'; finance.assignments = [approvalAssignment(31, 'finance.dev')];
      return 'Pending';
    } else {
      expect(id).toBe(31); expect(session.user).toBe('finance.dev');
      finance.status = 'Approved'; finance.assignments[0].status = 'Approved'; finance.assignments[0].canDecide = false;
      run.status = 'Approved'; api.products[0].status = 'Active';
      return 'Approved';
    }
  });
  await page.goto('/catalogue/product/7');
  const steps = page.getByTestId('approval-step');
  await expect(steps.nth(1).getByTestId('approval-status').first()).toHaveText('Waiting');
  await page.locator('[data-assignment="21"]:visible').getByTestId('decision-Approved').click();
  await page.getByTestId('input-submit').click();
  await expect(steps.nth(1).getByTestId('approval-status').first()).toHaveText('Active');
  await expect(page.getByTestId('field-status')).toHaveValue('Draft');
  expect(api.products[0].status).toBe('Draft');
  session.user = 'finance.dev'; finance.assignments[0].canDecide = true;
  await page.reload();
  await page.locator('[data-assignment="31"]:visible').getByTestId('decision-Approved').click();
  await page.getByTestId('input-submit').click();
  await expect(page.getByTestId('field-status')).toHaveValue('Active');
  expect(actors).toEqual(['manager.dev', 'finance.dev']);
  expect(decisions.posts.map((x) => x.assignmentId)).toEqual([21, 31]);
  expect(history.requests.every((u) => u.pathname.endsWith('/7'))).toBe(true);
});
