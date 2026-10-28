import { expect } from '@playwright/test';
import { COMMIT, mockApi, product, test } from './fixtures';

const isPhone = (ti: { project: { name: string } }) => ti.project.name === 'phone';

test.describe('start and metadata', () => {
  test('start page shows Products and navigation', async ({ page }) => {
    await mockApi(page, [product(1, 'Alpha')]);
    await page.goto('/');
    await expect(page).toHaveURL(/\/catalogue\/product$/);
    await expect(page.getByTestId('page-title')).toHaveText('Products');
    await expect(page.getByTestId('nav-group')).toHaveText('Catalogue');
    await expect(page.getByTestId('nav').getByRole('link', { name: 'Products' })).toBeVisible();
  });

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
  test('shows 12 characters with the full value as tooltip', async ({ page }) => {
    await mockApi(page, []);
    await page.goto('/');
    const f = page.getByTestId('footer-commit');
    await expect(f).toHaveText('model 3f9c2a1b7d4e');
    await expect(f).toHaveAttribute('title', COMMIT);
  });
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
  async function fill(page: import('@playwright/test').Page, sku: string) {
    await page.getByTestId('field-sku').fill(sku);
    await page.getByTestId('field-name').fill('55" OLED TV');
    await page.getByTestId('field-brand').fill('Lumina');
    await page.getByTestId('field-category').selectOption('Televisions');
    await page.getByTestId('field-price').fill('1299.00');
    await page.getByTestId('field-warrantyMonths').fill('24');
  }

  test('valid create posts and returns to the list with the new product', async ({ page }) => {
    const mock = await mockApi(page, []);
    await page.goto('/');
    await page.getByTestId('action-create').click();
    await expect(page).toHaveURL(/\/catalogue\/product\/new$/);
    await fill(page, 'TV-55-OLED');
    await page.getByTestId('save').click();
    await expect(page).toHaveURL(/\/catalogue\/product$/);
    await expect(page.getByTestId('row-count')).toHaveText('1 rows');
    expect(mock.posts[0]).toMatchObject({ sku: 'TV-55-OLED', price: '1299.00', warrantyMonths: 24 });
  });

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

  test('duplicate SKU from the server shows under Sku and clears on edit', async ({ page }) => {
    await mockApi(page, [product(1, 'Existing', '10.00', 'TV-55-OLED')]);
    await page.goto('/catalogue/product/new');
    await fill(page, 'TV-55-OLED');
    await page.getByTestId('save').click();
    await expect(page.getByTestId('error-sku')).toHaveText('Sku is already used.');
    await page.getByTestId('field-sku').fill('TV-55-OLED2');
    await expect(page.getByTestId('error-sku')).toBeHidden();
  });
});
