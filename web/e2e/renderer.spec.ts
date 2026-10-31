// Mock-only cases: failures and data shapes the real runtime cannot be made to produce on demand.
// The happy paths run against the real runtime in smoke.spec.ts.
import { expect } from '@playwright/test';
import { COMMIT, mockApi, product, test } from './fixtures';
import type { Page } from '@playwright/test';

const isPhone = (ti: { project: { name: string } }) => ti.project.name === 'phone';

test.describe('start and metadata', () => {
  test('metadata 500 shows a load error, not a blank page', async ({ page }) => {
    await mockApi(page, [], { metadataStatus: 500 });
    await page.goto('/');
    await expect(page.getByTestId('load-error')).toContainText('application model could not be loaded');
  });

  test('unknown template errors on that page only', async ({ page }) => {
    await mockApi(page, [product(1, 'Alpha')]);
    await page.goto('/catalogue/mystery');
    await expect(page.getByTestId('unknown-template')).toContainText('kanban');
    await page.goto('/catalogue/product');
    await expect(page.getByTestId('page-title')).toHaveText('Products');
  });
});

test.describe('footer stamp', () => {
  test('keeps the -dirty suffix', async ({ page }) => {
    await mockApi(page, [], { commit: COMMIT + '-dirty' });
    await page.goto('/');
    await expect(page.getByTestId('footer-commit')).toHaveText('model 3f9c2a1b7d4e-dirty');
  });
});

test.describe('list template', () => {
  test('sort by Name twice requests desc and shows Gamma first', async ({ page }, ti) => {
    const mock = await mockApi(page, [product(1, 'Beta'), product(2, 'Gamma'), product(3, 'Alpha')]);
    await page.goto('/');
    const first = isPhone(ti) ? page.getByTestId('card').first() : page.getByTestId('grid-row').first();
    await expect(first).toContainText('Beta');
    if (isPhone(ti)) return; // header sorting exists from md; phone shows cards
    await page.getByTestId('sort-name').click();
    await expect(first).toContainText('Alpha');
    await page.getByTestId('sort-name').click();
    await expect(first).toContainText('Gamma');
    const last = mock.listRequests.at(-1)!;
    expect(last.searchParams.get('sort')).toBe('name');
    expect(last.searchParams.get('dir')).toBe('desc');
  });

  test('large price is shown exactly', async ({ page }, ti) => {
    await mockApi(page, [product(1, 'Gold', '1234567890123.45')]);
    await page.goto('/');
    const cell = isPhone(ti) ? page.getByTestId('card') : page.locator('td[data-col="price"]');
    await expect(cell).toContainText('1,234,567,890,123.45');
  });

  test('reference cell shows the display text, and nothing when null', async ({ page }, ti) => {
    await mockApi(page, [product(1, 'Gold'), product(2, 'Plain', '5.00', 'SKU-2', null)]);
    await page.goto('/');
    if (isPhone(ti)) {
      const brandRow = (i: number) => page.getByTestId('card').nth(i).locator('div', { hasText: 'Brand' }).locator('span').nth(1);
      await expect(brandRow(0)).toHaveText('Lumina');
      await expect(brandRow(1)).toHaveText('');
    } else {
      const cells = page.locator('td[data-col="brand"]');
      await expect(cells.nth(0)).toHaveText('Lumina');
      await expect(cells.nth(1)).toHaveText('');
      await expect(page.locator('td[data-col="category"]').nth(0)).toHaveText('Televisions');
    }
  });

  test('sorting a reference column sends sort=brand', async ({ page }, ti) => {
    test.skip(isPhone(ti), 'header sorting exists from md');
    const mock = await mockApi(page, [product(1, 'Alpha', '1.00', 'SKU-1', { id: 5, display: 'Sonora' }), product(2, 'Beta')]);
    await page.goto('/');
    await page.getByTestId('sort-brand').click();
    await expect(page.getByTestId('grid-row').first()).toContainText('Beta');
    expect(mock.listRequests.at(-1)!.searchParams.get('sort')).toBe('brand');
  });

  test('empty list shows empty state and create action', async ({ page }) => {
    await mockApi(page, []);
    await page.goto('/');
    await expect(page.getByTestId('empty')).toBeVisible();
    await expect(page.getByTestId('action-create')).toBeVisible();
  });

  test('phone shows cards without horizontal scroll', async ({ page }, ti) => {
    test.skip(!isPhone(ti), 'phone only');
    await mockApi(page, [product(1, 'Gold', '1234567890123.45'), product(2, 'Alpha')]);
    await page.goto('/');
    await expect(page.getByTestId('card')).toHaveCount(2);
    await expect(page.getByTestId('grid')).toBeHidden();
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth)).toBe(true);
  });
});

test.describe('form template', () => {
  /** Types into a lookup and clicks the offered option. */
  async function pick(page: Page, field: string, q: string, option: string) {
    await page.getByTestId('field-' + field).fill(q);
    await page.getByTestId('options-' + field).getByRole('option', { name: option, exact: true }).click();
    await expect(page.getByTestId('field-' + field)).toHaveValue(option);
  }

  async function fill(page: Page, sku: string) {
    await page.getByTestId('field-sku').fill(sku);
    await page.getByTestId('field-name').fill('55" OLED TV');
    await pick(page, 'brand', 'lum', 'Lumina');
    await pick(page, 'category', 'tele', 'Televisions');
    await page.getByTestId('field-price').fill('1299.00');
    await page.getByTestId('field-warrantyMonths').fill('24');
  }

  test('empty Sku shows a message and sends no request', async ({ page }) => {
    const mock = await mockApi(page, []);
    await page.goto('/catalogue/product/new');
    await page.getByTestId('field-sku').fill('');
    await page.getByTestId('save').click();
    await expect(page.getByTestId('error-sku')).toHaveText('Sku is required.');
    expect(mock.posts).toHaveLength(0);
  });

  test('decimal scale is checked in the browser', async ({ page }) => {
    const mock = await mockApi(page, []);
    await page.goto('/catalogue/product/new');
    await fill(page, 'X-1');
    await page.getByTestId('field-price').fill('9.999');
    await page.getByTestId('save').click();
    await expect(page.getByTestId('error-price')).toContainText('at most 2 decimal places');
    expect(mock.posts).toHaveLength(0);
  });

  test('lookup search requests q=son and offers only Sonora', async ({ page }) => {
    const mock = await mockApi(page, []);
    await page.goto('/catalogue/product/new');
    const req = page.waitForRequest((r) => r.url().includes('/api/lookup/catalogue/Brand') && new URL(r.url()).searchParams.get('q') === 'son');
    await page.getByTestId('field-brand').fill('son');
    const url = new URL((await req).url());
    expect(url.searchParams.get('size')).toBe('10');
    await expect(page.getByTestId('options-brand').getByRole('option')).toHaveText(['Sonora']);
    // Debounced: typing does not send one request per keystroke.
    expect(mock.lookupRequests.filter((u) => u.pathname.endsWith('/Brand') && u.searchParams.get('q') === 's')).toHaveLength(0);
  });

  test('create posts the chosen brand id (mouse and Enter) and returns to the list', async ({ page }, ti) => {
    const mock = await mockApi(page, []);
    await page.goto('/catalogue/product/new');
    await page.getByTestId('field-sku').fill('TV-1');
    await page.getByTestId('field-name').fill('55" OLED TV');
    await pick(page, 'brand', 'son', 'Sonora');
    await page.getByTestId('field-category').fill('tele');
    await expect(page.getByTestId('options-category').getByRole('option')).toHaveText(['Televisions']);
    await page.getByTestId('field-category').press('Enter');
    await expect(page.getByTestId('field-category')).toHaveValue('Televisions');
    expect(mock.posts).toHaveLength(0); // Enter picked the option and did not submit
    await page.getByTestId('field-price').fill('1299.00');
    await page.getByTestId('save').click();
    await expect(page).toHaveURL(/\/catalogue\/product$/);
    expect(mock.posts).toHaveLength(1);
    expect(mock.posts[0]['brand']).toBe(5);
    expect(mock.posts[0]['category']).toBe(8);
    const brand = isPhone(ti) ? page.getByTestId('card') : page.locator('td[data-col="brand"]');
    await expect(brand).toContainText('Sonora');
  });

  test('optional empty lookup is omitted from the body', async ({ page }) => {
    const mock = await mockApi(page, []);
    await page.goto('/catalogue/product/new');
    await page.getByTestId('field-sku').fill('TV-2');
    await page.getByTestId('field-name').fill('Radio');
    await pick(page, 'brand', 'lum', 'Lumina');
    await page.getByTestId('field-price').fill('10.00');
    await page.getByTestId('save').click();
    await expect(page).toHaveURL(/\/catalogue\/product$/);
    expect(mock.posts[0]['brand']).toBe(3);
    expect('category' in mock.posts[0]).toBe(false);
  });

  test('required empty lookup shows Brand is required. and sends nothing', async ({ page }) => {
    const mock = await mockApi(page, []);
    await page.goto('/catalogue/product/new');
    await page.getByTestId('field-sku').fill('TV-3');
    await page.getByTestId('field-name').fill('TV');
    await page.getByTestId('field-price').fill('10.00');
    await page.getByTestId('save').click();
    await expect(page.getByTestId('error-brand')).toHaveText('Brand is required.');
    // Typed text that was not picked is not a value.
    await page.getByTestId('field-brand').fill('son');
    await expect(page.getByTestId('options-brand')).toBeVisible();
    await page.getByTestId('field-name').click();
    await page.getByTestId('save').click();
    await expect(page.getByTestId('error-brand')).toHaveText('Brand is required.');
    await expect(page.getByTestId('field-brand')).toHaveAttribute('aria-invalid', 'true');
    expect(mock.posts).toHaveLength(0);
  });

  test('server reference error shows under the lookup', async ({ page }) => {
    const mock = await mockApi(page, []);
    await page.goto('/catalogue/product/new');
    await fill(page, 'TV-4');
    mock.brands.splice(0, 1); // Lumina deleted after it was picked
    await page.getByTestId('save').click();
    await expect(page.getByTestId('error-brand')).toHaveText('Brand 3 does not exist.');
    expect(mock.posts).toHaveLength(1);
  });
});
