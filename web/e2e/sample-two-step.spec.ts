import { expect, test } from '@playwright/test';

test('Manager leaves Draft; Finance finds its review and completes publication with read-only product access', async ({ page }, ti) => {
  const sku = `TWO-${ti.project.name}-${Date.now()}`;
  const request = page.request;
  async function signIn(user: string) {
    const r = await request.post('/api/session', { data: { user } });
    expect(r.status(), await r.text()).toBe(200);
  }
  async function create(entity: string, data: object) {
    const r = await request.post(`/api/data/catalogue/${entity}`, { data });
    expect(r.status(), await r.text()).toBe(201); return (await r.json()).id as number;
  }
  await signIn('finance.dev'); // persisted before its step activates
  await signIn('manager.dev');
  const brand = await create('Brand', { name: `Brand ${sku}` });
  const category = await create('Category', { name: `Category ${sku}` });
  const id = await create('Product', { sku, name: `Product ${sku}`, brand, category, price: '100.00', warrantyMonths: 12 });
  await page.goto(`/catalogue/product/${id}`);
  const steps = page.getByTestId('approval-step');
  await expect(steps).toHaveCount(2);
  await expect(steps.nth(1).getByTestId('approval-step-label')).toHaveText('Finance review');
  await expect(steps.nth(1).getByTestId('approval-status').first()).toHaveText('Waiting');
  await page.locator('[data-testid="approval-assignment"]:visible').filter({ hasText: 'manager.dev' }).getByTestId('decision-Approved').click();
  await page.getByTestId('field-comment').fill('Manager reviewed');
  await page.getByTestId('input-submit').click();
  await expect(page.getByTestId('field-status')).toHaveValue('Draft');
  await expect(steps.nth(0).getByTestId('approval-status').first()).toHaveText('Approved');
  await expect(steps.nth(1).getByTestId('approval-status').first()).toHaveText('Active');

  await signIn('finance.dev');
  await page.goto('/approvals');
  await expect(page.getByTestId('user-name')).toHaveText('finance.dev');
  const rows = page.locator('[data-testid="approval-row"]:visible, [data-testid="approval-card"]:visible');
  // The server database is shared: find this unique SKU without assuming a global list count.
  await expect(page.getByTestId('approvals-pager-status')).toContainText('Approvals');
  const total = Number((await page.getByTestId('approvals-total').innerText()).split(' ')[0]);
  for (let n = 0; n < Math.max(1, Math.ceil(total / 25)); n++) {
    if (await rows.filter({ hasText: sku }).count()) break;
    await page.getByTestId('approvals-next').click();
  }
  const own = rows.filter({ hasText: sku });
  await expect(own).toHaveCount(1);
  await expect(own).toContainText('Finance review');
  await own.getByTestId('decision-Approved').click();
  await page.getByTestId('field-comment').fill('Finance confirmed');
  await page.getByTestId('input-submit').click();
  await expect(own).toHaveCount(0);
  await page.goto(`/catalogue/product/${id}`);
  await expect(page.getByTestId('field-sku')).toHaveValue(sku);
  await expect(page.getByTestId('field-status')).toHaveValue('Active');
  await expect(page.getByTestId('save')).toHaveCount(0);
  await expect(page.getByTestId('decision-buttons')).toHaveCount(0);
  const history = await (await request.get(`/api/approvals/record/catalogue/Product/${id}`)).json();
  expect(history.items[0].status).toBe('Approved');
  expect(history.items[0].steps.map((s: { status: string }) => s.status)).toEqual(['Approved', 'Approved']);
});
