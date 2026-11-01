// Mock-only cases for record action buttons, the confirm and input dialogs and action errors (web-renderer: Record
// action buttons, Confirm and input dialogs, Action errors shown). Run in both viewport projects.
import { expect } from '@playwright/test';
import type { Page } from '@playwright/test';
import { BRANDS, Product, Status, actionsFor, forbidden, mockApi, order, product, reply, test, withActions } from './fixtures';

type Ti = { project: { name: string } };
const isPhone = (ti: Ti) => ti.project.name === 'phone';
/** The list's rows as the viewport shows them: cards below md, grid rows from md. */
const rows = (page: Page, ti: Ti) => (isPhone(ti) ? page.getByTestId('card') : page.getByTestId('grid-row'));
const header = (page: Page) => page.getByTestId('detail-page').getByTestId('record-actions');
const inState = (id: number, name: string, status: Status, actions = actionsFor(status)): Product =>
  withActions({ ...product(id, name, '1299.00', `TV-${id}`, BRANDS[0]), status }, actions);
const noHorizontalScroll = (page: Page) => page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth);

test.describe('record action buttons', () => {
  test('row button by state', async ({ page }, ti) => {
    await mockApi(page, [inState(1, 'Draft TV', 'Draft', ['update', 'PublishProduct']), inState(2, 'Active TV', 'Active', ['update', 'DiscontinueProduct'])], { lifecycle: true });
    await page.goto('/catalogue/product');
    const draft = rows(page, ti).nth(0), active = rows(page, ti).nth(1);
    await expect(draft).toContainText('Draft TV');
    await expect(draft.getByTestId('record-action-PublishProduct')).toHaveText('Publish product');
    await expect(draft.getByTestId('record-action-PublishProduct')).toHaveAttribute('data-intent', 'primary');
    await expect(draft.getByTestId('record-action-DiscontinueProduct')).toHaveCount(0);
    await expect(active.getByTestId('record-action-DiscontinueProduct')).toHaveText('Discontinue product');
    await expect(active.getByTestId('record-action-DiscontinueProduct')).toHaveAttribute('data-intent', 'danger');
    await expect(active.getByTestId('record-action-PublishProduct')).toHaveCount(0);
    // No `update` button on rows: the row itself opens the detail page.
    await expect(page.getByTestId('record-action-update')).toHaveCount(0);
  });

  test('hidden hint', async ({ page }, ti) => {
    await mockApi(page, [inState(1, 'Draft TV', 'Draft')], { lifecycle: true, hiddenActions: ['PublishProduct'] });
    await page.goto('/catalogue/product');
    const row = rows(page, ti).first();
    await expect(row.getByTestId('record-action-delete')).toBeVisible();
    await expect(row.getByTestId('record-action-PublishProduct')).toHaveCount(0);
  });

  test('rows and records without _actions, and pages without recordActions, show no buttons', async ({ page }, ti) => {
    await mockApi(page, [product(1, 'Plain TV')], { lifecycle: true });
    await page.goto('/catalogue/product');
    await expect(rows(page, ti).first()).toContainText('Plain TV');
    await expect(page.locator('[data-testid^="record-action-"]')).toHaveCount(0);
    await page.goto('/catalogue/product/1');
    await expect(page.getByTestId('field-name')).toHaveValue('Plain TV');
    await expect(page.locator('[data-testid^="record-action-"]')).toHaveCount(0);
    await expect(page.getByTestId('save')).toBeVisible();
  });

  test('run a command from the detail page', async ({ page }) => {
    const mock = await mockApi(page, [inState(7, '55" OLED TV', 'Draft')], { lifecycle: true });
    await page.goto('/catalogue/product/7');
    await expect(page.locator('[data-testid="state-step"][aria-current="step"]')).toHaveAttribute('data-value', 'Draft');
    await expect(header(page).getByTestId('record-action-update')).toHaveCount(0);
    await header(page).getByTestId('record-action-PublishProduct').click();
    await expect(page.locator('[data-testid="state-step"][aria-current="step"]')).toHaveAttribute('data-value', 'Active');
    expect(mock.commands).toHaveLength(1);
    expect(mock.commands[0].path).toBe('/api/command/catalogue/PublishProduct/7');
    expect(mock.commands[0].body).toEqual({});
    await expect(page.getByTestId('field-status')).toHaveValue('Active');
    await expect(header(page).getByTestId('record-action-PublishProduct')).toHaveCount(0);
    await expect(header(page).getByTestId('record-action-DiscontinueProduct')).toBeVisible();
    await expect(page).toHaveURL(/\/catalogue\/product\/7$/);
  });
});

test.describe('confirm and input dialogs', () => {
  test('confirm a discontinue: cancel and Escape send nothing, confirm sends the command', async ({ page }) => {
    const mock = await mockApi(page, [inState(7, '55" OLED TV', 'Active')], { lifecycle: true });
    await page.goto('/catalogue/product/7');
    await header(page).getByTestId('record-action-DiscontinueProduct').click();
    const dialog = page.getByTestId('confirm-dialog');
    await expect(dialog).toBeVisible();
    await expect(dialog.getByTestId('confirm-title')).toHaveText('Discontinue product');
    await dialog.getByTestId('confirm-cancel').click();
    await expect(dialog).toHaveCount(0);
    await header(page).getByTestId('record-action-DiscontinueProduct').click();
    await expect(dialog).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(dialog).toHaveCount(0);
    expect(mock.commands).toHaveLength(0);

    await header(page).getByTestId('record-action-DiscontinueProduct').click();
    await dialog.getByTestId('confirm-ok').click();
    await expect(dialog).toHaveCount(0);
    await expect(page.locator('[data-testid="state-step"][aria-current="step"]')).toHaveAttribute('data-value', 'Discontinued');
    expect(mock.commands.map((c) => c.path)).toEqual(['/api/command/catalogue/DiscontinueProduct/7']);
    // Discontinued products are read-only (readonlyWhen): no Save, fields disabled.
    await expect(page.getByTestId('detail-page')).toHaveAttribute('data-readonly', 'true');
    await expect(page.getByTestId('save')).toHaveCount(0);
    await expect(page.getByTestId('field-name')).toBeDisabled();
  });

  test('a row button opens its dialog, not the detail page; cancelling sends nothing', async ({ page }, ti) => {
    const mock = await mockApi(page, [inState(1, 'Active TV', 'Active')], { lifecycle: true });
    await page.goto('/catalogue/product');
    await rows(page, ti).first().getByTestId('record-action-DiscontinueProduct').click();
    await expect(page.getByTestId('confirm-dialog')).toBeVisible();
    await page.getByTestId('confirm-cancel').click();
    await expect(page.getByTestId('confirm-dialog')).toHaveCount(0);
    await expect(page).toHaveURL(/\/catalogue\/product$/);
    expect(mock.commands).toHaveLength(0);
    expect(mock.reads).toHaveLength(0);
  });

  test('input dialog: required message, then the body', async ({ page }, ti) => {
    const mock = await mockApi(page, [], { orders: true, orderRecords: [order(1, 'Draft'), order(2, 'Submitted')] });
    await page.goto('/orders/order');
    const row = rows(page, ti).first();
    await expect(row).toContainText('SO-1001');
    await row.getByTestId('record-action-CancelOrder').click();
    const dialog = page.getByTestId('input-dialog');
    await expect(dialog).toBeVisible();
    await expect(page.getByTestId('confirm-dialog')).toHaveCount(0); // the dialog is the confirmation
    await dialog.getByTestId('input-submit').click();
    await expect(dialog.getByTestId('error-reason')).toHaveText('Reason is required.');
    expect(mock.commands).toHaveLength(0);

    await dialog.getByTestId('field-reason').fill('Customer called');
    await dialog.getByTestId('input-submit').click();
    await expect(dialog).toHaveCount(0);
    expect(mock.commands).toHaveLength(1);
    expect(mock.commands[0].path).toBe('/api/command/orders/CancelOrder/1');
    expect(mock.commands[0].body).toEqual({ reason: 'Customer called' });
    // The list is loaded again and shows the new state; the row has no actions left.
    await expect(row).toContainText('Cancelled');
    await expect(row).toContainText('Customer called');
    await expect(row.locator('[data-testid^="record-action-"]')).toHaveCount(0);
    await expect(page).toHaveURL(/\/orders\/order$/);
  });

  test('input dialog: a 422 from the server shows on the field and keeps the dialog open', async ({ page }, ti) => {
    const mock = await mockApi(page, [], { orders: true, orderRecords: [order(2, 'Submitted')] });
    reply(mock, 'POST', '/api/command/orders/CancelOrder/2', { status: 422, json: { errors: [{ field: 'reason', code: 'maxLength', message: 'Reason must be at most 200 characters.' }] } });
    await page.goto('/orders/order');
    await rows(page, ti).first().getByTestId('record-action-CancelOrder').click();
    const dialog = page.getByTestId('input-dialog');
    await dialog.getByTestId('field-reason').fill('Too long');
    await dialog.getByTestId('input-submit').click();
    await expect(dialog.getByTestId('error-reason')).toHaveText('Reason must be at most 200 characters.');
    await dialog.getByTestId('field-reason').fill('Short');
    await expect(dialog.getByTestId('error-reason')).toHaveCount(0);
    await dialog.getByTestId('input-submit').click();
    await expect(dialog).toHaveCount(0);
    expect(mock.commands.map((c) => c.body)).toEqual([{ reason: 'Too long' }, { reason: 'Short' }]);
    await expect(rows(page, ti).first()).toContainText('Cancelled');
  });

  test('delete from the list', async ({ page }, ti) => {
    const mock = await mockApi(page, [], { lifecycle: true, brands: true });
    await page.goto('/catalogue/brand');
    await expect(rows(page, ti)).toHaveCount(2);
    const loads = mock.listRequests.length;
    const sonora = rows(page, ti).filter({ hasText: 'Sonora' });
    await sonora.getByTestId('record-action-delete').click();
    // Every delete confirms.
    await expect(page.getByTestId('confirm-dialog')).toBeVisible();
    expect(mock.deletes).toHaveLength(0);
    await page.getByTestId('confirm-ok').click();
    await expect(rows(page, ti)).toHaveCount(1);
    expect(mock.deletes).toEqual(['/api/data/catalogue/Brand/5']);
    expect(mock.listRequests.length).toBeGreaterThan(loads);
    await expect(rows(page, ti).first()).toContainText('Lumina');
    await expect(page.getByTestId('list-errors')).toHaveCount(0);
  });

  test('delete from the detail page returns to the list', async ({ page }, ti) => {
    const mock = await mockApi(page, [inState(7, '55" OLED TV', 'Active'), inState(8, 'Other TV', 'Active')], { lifecycle: true });
    await page.goto('/catalogue/product/7');
    await header(page).getByTestId('record-action-delete').click();
    await page.getByTestId('confirm-ok').click();
    await expect(page).toHaveURL(/\/catalogue\/product$/);
    await expect(page.getByTestId('page-title')).toHaveText('Products');
    expect(mock.deletes).toEqual(['/api/data/catalogue/Product/7']);
    await expect(rows(page, ti)).toHaveCount(1);
    await expect(rows(page, ti).first()).toContainText('Other TV');
  });
});

test.describe('action errors', () => {
  test('referenced brand', async ({ page }, ti) => {
    const mock = await mockApi(page, [product(1, 'A'), product(2, 'B')], { lifecycle: true, brands: true });
    await page.goto('/catalogue/brand');
    await expect(rows(page, ti)).toHaveCount(2);
    const loads = mock.listRequests.length;
    await rows(page, ti).filter({ hasText: 'Lumina' }).getByTestId('record-action-delete').click();
    await page.getByTestId('confirm-ok').click();
    await expect(page.getByTestId('list-errors')).toHaveText('Brand Lumina is used by 2 Products.');
    expect(mock.deletes).toEqual(['/api/data/catalogue/Brand/3']);
    await expect.poll(() => mock.listRequests.length).toBeGreaterThan(loads);
    await expect(rows(page, ti)).toHaveCount(2);
    await expect(rows(page, ti).filter({ hasText: 'Lumina' })).toHaveCount(1);
  });

  test('409 notAvailable on a stale row shows above the list and reloads it', async ({ page }, ti) => {
    // The row still offers Publish, but the product was published meanwhile.
    const mock = await mockApi(page, [inState(1, 'Stale TV', 'Active', ['update', 'PublishProduct'])], { lifecycle: true });
    await page.goto('/catalogue/product');
    await expect(rows(page, ti).first().getByTestId('record-action-PublishProduct')).toBeVisible();
    const loads = mock.listRequests.length;
    mock.products[0]._actions = actionsFor('Active');
    await rows(page, ti).first().getByTestId('record-action-PublishProduct').click();
    await expect(page.getByTestId('list-errors')).toHaveText('Publish product is not available for Product 1 in state Active.');
    await expect.poll(() => mock.listRequests.length).toBeGreaterThan(loads);
    await expect(rows(page, ti).first().getByTestId('record-action-DiscontinueProduct')).toBeVisible();
    await expect(rows(page, ti).first().getByTestId('record-action-PublishProduct')).toHaveCount(0);
  });

  test('403 on the detail page shows at the top and reads the record again', async ({ page }) => {
    const mock = await mockApi(page, [inState(7, '55" OLED TV', 'Draft')], { lifecycle: true });
    reply(mock, 'POST', '/api/command/catalogue/PublishProduct/7', forbidden('Publish product', 'Product'));
    await page.goto('/catalogue/product/7');
    await header(page).getByTestId('record-action-PublishProduct').click();
    await expect(page.getByTestId('action-errors')).toHaveText('Your roles do not allow Publish product on Product.');
    await expect.poll(() => mock.reads.length).toBe(2);
    await expect(page.getByTestId('field-status')).toHaveValue('Draft');
    await expect(page.getByTestId('action-errors')).toBeVisible();
    // A later success clears the message.
    await header(page).getByTestId('record-action-PublishProduct').click();
    await expect(page.getByTestId('field-status')).toHaveValue('Active');
    await expect(page.getByTestId('action-errors')).toHaveCount(0);
  });

  test('409 referenced on a detail delete stays on the page', async ({ page }) => {
    const mock = await mockApi(page, [inState(7, '55" OLED TV', 'Active')], { lifecycle: true });
    reply(mock, 'DELETE', '/api/data/catalogue/Product/7', { status: 409, json: { errors: [{ field: null, code: 'referenced', message: 'Product 55" OLED TV is used by 1 Order lines.' }] } });
    await page.goto('/catalogue/product/7');
    await header(page).getByTestId('record-action-delete').click();
    await page.getByTestId('confirm-ok').click();
    await expect(page.getByTestId('action-errors')).toHaveText('Product 55" OLED TV is used by 1 Order lines.');
    await expect(page).toHaveURL(/\/catalogue\/product\/7$/);
    await expect(page.getByTestId('field-name')).toHaveValue('55" OLED TV');
  });

  test('no horizontal scroll with row buttons', async ({ page }, ti) => {
    const long = 'Ultra wide 85" OLED television with a very long product name that wraps';
    await mockApi(page, [inState(1, long, 'Draft'), inState(2, long, 'Active')], { lifecycle: true, orders: true, orderRecords: [order(1, 'Draft')] });
    await page.goto('/catalogue/product');
    await expect(rows(page, ti).first().getByTestId('record-action-PublishProduct')).toBeVisible();
    expect(await noHorizontalScroll(page)).toBe(true);
    await page.goto('/orders/order');
    await expect(rows(page, ti).first().getByTestId('record-action-CancelOrder')).toBeVisible();
    expect(await noHorizontalScroll(page)).toBe(true);
    await rows(page, ti).first().getByTestId('record-action-CancelOrder').click();
    await expect(page.getByTestId('input-dialog')).toBeVisible();
    expect(await noHorizontalScroll(page)).toBe(true);
    const box = await page.getByTestId('input-dialog').boundingBox();
    const width = page.viewportSize()!.width;
    expect(box!.x).toBeGreaterThanOrEqual(0);
    expect(box!.x + box!.width).toBeLessThanOrEqual(width);
  });
});
