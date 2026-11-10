import { Page, expect } from '@playwright/test';
import { mockApi, reply, test } from './fixtures';

const rowsOf = (page: Page) => page.getByTestId(/^child-(row|card)$/);
const noHorizontalScroll = (page: Page) => page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth);
const PUT_PATH = '/api/data/customers/Customer/4';

test('grid shows a table from md and cards on a phone, one row per address, without horizontal scroll', async ({ page }, info) => {
  await mockApi(page, [], { customers: true });
  await page.goto('/customers/customer/4');
  const grid = page.getByTestId('child-grid-addresses');
  await expect(grid.locator('h2')).toHaveText('Addresses');
  await expect(rowsOf(page)).toHaveCount(2);
  const phone = (page.viewportSize()?.width ?? 0) < 768;
  expect(info.project.name).toBe(phone ? 'phone' : 'desktop');
  await expect(page.getByTestId(phone ? 'child-card' : 'child-row')).toHaveCount(2);
  await expect(page.getByTestId(phone ? 'child-row' : 'child-card')).toHaveCount(0);
  await expect(grid.locator('table')).toHaveCount(phone ? 0 : 1);
  await expect(page.getByTestId('field-label').nth(0)).toHaveValue('Home');
  await expect(page.getByTestId('field-label').nth(1)).toHaveValue('Office');
  await expect(page.getByTestId('field-address.city').nth(1)).toHaveValue('Köln');
  // The computed field is shown but not editable.
  await expect(page.getByTestId('field-formatted').nth(0)).toBeDisabled();
  expect(await noHorizontalScroll(page)).toBe(true);
  await page.getByTestId('child-add-addresses').click();
  await expect(rowsOf(page)).toHaveCount(3);
  expect(await noHorizontalScroll(page)).toBe(true);
});

test('edit addresses on the detail page: rename, remove, add; PUT keeps ids and omits the removed child', async ({ page }) => {
  const mock = await mockApi(page, [], { customers: true });
  await page.goto('/customers/customer/4');
  await expect(rowsOf(page)).toHaveCount(2);
  await page.getByTestId('field-label').nth(0).fill('Home 2');
  await page.getByTestId('child-remove').nth(1).click();
  await expect(rowsOf(page)).toHaveCount(1);
  await page.getByTestId('child-add-addresses').click();
  await expect(rowsOf(page)).toHaveCount(2);
  await page.getByTestId('field-label').nth(1).fill('Depot');
  await page.getByTestId('field-address.city').nth(1).fill('Essen');
  await page.getByTestId('save').click();
  await expect(page.getByTestId('saved')).toBeVisible();
  const body = mock.puts.at(-1)!.body;
  expect(body['addresses']).toEqual([
    { id: 10, label: 'Home 2', address: { line1: '2 Side St', city: 'Bonn', country: 'DE' } },
    { label: 'Depot', address: { city: 'Essen' } },
  ]);
  expect(JSON.stringify(body['addresses'])).not.toContain('"id":11');
  // The saved record replaces the rows: the new one now carries its server id.
  await expect(rowsOf(page)).toHaveCount(2);
  await expect(page.getByTestId('field-label').nth(1)).toHaveValue('Depot');
  await page.getByTestId('save').click();
  await expect.poll(() => mock.puts.length).toBe(2);
  expect((mock.puts[1].body['addresses'] as { id?: number }[]).map((a) => a.id)).toEqual([10, 100]);
});

test('create page: two address rows are posted without id', async ({ page }) => {
  const mock = await mockApi(page, [], { customers: true });
  await page.goto('/customers/customer/new');
  await expect(page.getByTestId('child-grid-addresses')).toBeVisible();
  await expect(rowsOf(page)).toHaveCount(0);
  await page.getByTestId('field-name').fill('Globex');
  await page.getByTestId('field-billing.line1').fill('1 Main');
  await page.getByTestId('field-billing.city').fill('Berlin');
  await page.getByTestId('field-billing.postalCode').fill('10115');
  await page.getByTestId('field-billing.country').fill('DE');
  for (const [n, label] of ['Home', 'Office'].entries()) {
    await page.getByTestId('child-add-addresses').click();
    await expect(rowsOf(page)).toHaveCount(n + 1);
    await page.getByTestId('field-label').nth(n).fill(label);
  }
  await expect(rowsOf(page)).toHaveCount(2);
  expect(await noHorizontalScroll(page)).toBe(true);
  await page.getByTestId('save').click();
  await expect.poll(() => mock.posts.length).toBe(1);
  const items = mock.posts[0]['addresses'] as Record<string, unknown>[];
  expect(items).toHaveLength(2);
  expect(items.map((i) => i['label'])).toEqual(['Home', 'Office']);
  for (const i of items) expect(i).not.toHaveProperty('id');
});

test('row rule: an address row with no label blocks submit and shows the message in that row', async ({ page }) => {
  const mock = await mockApi(page, [], { customers: true });
  await page.goto('/customers/customer/4');
  await page.getByTestId('child-add-addresses').click();
  await page.getByTestId('save').click();
  await expect(rowsOf(page).nth(2).getByTestId('error-label')).toHaveText('Label is required.');
  await expect(page.getByTestId('error-label')).toHaveCount(1);
  expect(mock.puts).toHaveLength(0);
  await page.getByTestId('field-label').nth(2).fill('Depot');
  await expect(page.getByTestId('error-label')).toHaveCount(0);
  await page.getByTestId('save').click();
  await expect.poll(() => mock.puts.length).toBe(1);
});

test('server error in a row: addresses[1].address.city shows in the second row under City', async ({ page }) => {
  const mock = await mockApi(page, [], { customers: true });
  reply(mock, 'PUT', PUT_PATH, { status: 422, json: { errors: [{ field: 'addresses[1].address.city', code: 'required', message: 'City is not served.' }] } });
  await page.goto('/customers/customer/4');
  await page.getByTestId('save').click();
  await expect(rowsOf(page).nth(1).getByTestId('error-address.city')).toHaveText('City is not served.');
  await expect(rowsOf(page).nth(0).getByTestId('error-address.city')).toHaveCount(0);
  await expect(page.getByTestId('form-errors')).toHaveCount(0);
  await page.getByTestId('field-address.city').nth(1).fill('Essen');
  await expect(page.getByTestId('error-address.city')).toHaveCount(0);
});

test('409 at addresses shows its message above the grid', async ({ page }) => {
  const mock = await mockApi(page, [], { customers: true });
  reply(mock, 'PUT', PUT_PATH, { status: 409, json: { errors: [{ field: 'addresses', code: 'notAvailable', message: 'Addresses of customer Acme cannot be changed now.' }] } });
  await page.goto('/customers/customer/4');
  await page.getByTestId('save').click();
  const err = page.getByTestId('child-errors-addresses');
  await expect(err).toContainText('Addresses of customer Acme cannot be changed now.');
  const [e, first] = await Promise.all([err.boundingBox(), rowsOf(page).first().boundingBox()]);
  expect(e!.y + e!.height).toBeLessThanOrEqual(first!.y);
  await expect(page.getByTestId('form-errors')).toHaveCount(0);
  await page.getByTestId('field-label').nth(0).fill('Home 2');
  await expect(err).toHaveCount(0);
});

test("blocked customer's addresses: fields stay editable, the grid is read-only and the PUT has no addresses key", async ({ page }) => {
  const mock = await mockApi(page, [], { customers: true });
  mock.customers[0]['_readOnly'] = ['addresses'];
  await page.goto('/customers/customer/4');
  await expect(rowsOf(page)).toHaveCount(2);
  await expect(page.getByTestId('child-add-addresses')).toHaveCount(0);
  await expect(page.getByTestId('child-remove')).toHaveCount(0);
  for (const f of ['field-label', 'field-address.line1', 'field-address.city', 'field-formatted']) {
    await expect(page.getByTestId(f).first()).toBeDisabled();
    await expect(page.getByTestId(f).last()).toBeDisabled();
  }
  await expect(page.getByTestId('field-name')).toBeEnabled();
  await page.getByTestId('field-name').fill('Acme 2');
  await page.getByTestId('save').click();
  await expect(page.getByTestId('saved')).toBeVisible();
  const body = mock.puts.at(-1)!.body;
  expect(body['name']).toBe('Acme 2');
  expect(body).not.toHaveProperty('addresses');
});

test('a record without update in _actions shows every address control disabled and no Add, Remove or Save', async ({ page }) => {
  const mock = await mockApi(page, [], { customers: true });
  mock.customers[0]['_actions'] = [];
  await page.goto('/customers/customer/4');
  await expect(rowsOf(page)).toHaveCount(2);
  await expect(page.getByTestId('field-name')).toBeDisabled();
  await expect(page.getByTestId('field-label').first()).toBeDisabled();
  await expect(page.getByTestId('field-label').last()).toBeDisabled();
  await expect(page.getByTestId('child-add-addresses')).toHaveCount(0);
  await expect(page.getByTestId('child-remove')).toHaveCount(0);
  await expect(page.getByTestId('save')).toHaveCount(0);
});

test('a runtime without child metadata shows no grid and sends no collection keys', async ({ page }) => {
  const mock = await mockApi(page, [], { customers: true, customerChildren: false });
  await page.goto('/customers/customer/4');
  await expect(page.getByTestId('field-name')).toHaveValue('Acme');
  await expect(page.getByTestId('child-grid-addresses')).toHaveCount(0);
  await page.getByTestId('save').click();
  await expect(page.getByTestId('saved')).toBeVisible();
  expect(Object.keys(mock.puts.at(-1)!.body).sort()).toEqual(['billing', 'name', 'shipping']);
  await page.goto('/customers/customer/new');
  await expect(page.getByTestId('child-grid-addresses')).toHaveCount(0);
  await page.getByTestId('field-name').fill('Globex');
  for (const [k, v] of [['line1', '1 Main'], ['city', 'Berlin'], ['postalCode', '10115'], ['country', 'DE']]) await page.getByTestId(`field-billing.${k}`).fill(v);
  await page.getByTestId('save').click();
  await expect.poll(() => mock.posts.length).toBe(1);
  expect(mock.posts[0]).not.toHaveProperty('addresses');
});
