// Mock-only cases for the detail template, sections and row links (web-renderer spec).
import { expect } from '@playwright/test';
import type { Page } from '@playwright/test';
import { BRANDS, mockApi, product, test } from './fixtures';

const isPhone = (ti: { project: { name: string } }) => ti.project.name === 'phone';
const tv55 = () => product(7, '55" OLED TV', '1299.00', 'TV-55-OLED', BRANDS[0]);
const tv65 = () => product(8, '65" OLED TV', '1899.00', 'TV-65-OLED', BRANDS[1]);
const rows = (page: Page, ti: { project: { name: string } }) => (isPhone(ti) ? page.getByTestId('card') : page.getByTestId('grid-row'));

test.describe('detail template', () => {
  test('open and save sends a PUT of every field and shows Saved', async ({ page }) => {
    const mock = await mockApi(page, [tv55()]);
    await page.goto('/catalogue/product/7');
    await expect(page.getByTestId('detail-page')).toBeVisible();
    await expect(page.getByTestId('field-sku')).toHaveValue('TV-55-OLED');
    await expect(page.getByTestId('field-price')).toHaveValue('1299.00');
    await expect(page.getByTestId('field-brand')).toHaveValue('Lumina');
    await expect(page.getByTestId('field-status')).toHaveValue('Active');
    await expect(page.getByTestId('saved')).toHaveCount(0);

    await page.getByTestId('field-price').fill('1199.00');
    await page.getByTestId('save').click();
    await expect(page.getByTestId('saved')).toHaveText('Saved');
    await expect(page).toHaveURL(/\/catalogue\/product\/7$/);
    expect(mock.puts).toHaveLength(1);
    const { id, body } = mock.puts[0];
    expect(id).toBe('7');
    expect(body['price']).toBe('1199.00');
    expect(body['brand']).toBe(3);
    expect(Object.keys(body).sort()).toEqual(['brand', 'category', 'name', 'price', 'sku', 'status', 'warrantyMonths']);
    expect(body).toMatchObject({ sku: 'TV-55-OLED', category: 8, warrantyMonths: 24, status: 'Active' });
    // The stored values are shown, and editing again hides the saved message.
    await expect(page.getByTestId('field-price')).toHaveValue('1199.00');
    await page.getByTestId('field-name').fill('55" OLED TV (2026)');
    await expect(page.getByTestId('saved')).toHaveCount(0);
  });

  test('a cleared optional field is sent as null', async ({ page }) => {
    const mock = await mockApi(page, [tv55()]);
    await page.goto('/catalogue/product/7');
    await expect(page.getByTestId('field-warrantyMonths')).toHaveValue('24');
    await page.getByTestId('field-warrantyMonths').fill('');
    await page.getByTestId('field-status').selectOption('');
    await page.getByTestId('save').click();
    await expect(page.getByTestId('saved')).toBeVisible();
    expect(mock.puts[0].body['warrantyMonths']).toBeNull();
    expect(mock.puts[0].body['status']).toBeNull();
  });

  test('browser rules apply before any PUT', async ({ page }) => {
    const mock = await mockApi(page, [tv55()]);
    await page.goto('/catalogue/product/7');
    await expect(page.getByTestId('field-sku')).toHaveValue('TV-55-OLED');
    await page.getByTestId('field-sku').fill('');
    await page.getByTestId('save').click();
    await expect(page.getByTestId('error-sku')).toHaveText('Sku is required.');
    expect(mock.puts).toHaveLength(0);
  });

  test('duplicate SKU shows the server message under Sku and clears on edit', async ({ page }) => {
    const mock = await mockApi(page, [tv55(), tv65()]);
    await page.goto('/catalogue/product/7');
    await expect(page.getByTestId('field-sku')).toHaveValue('TV-55-OLED');
    await page.getByTestId('field-sku').fill('TV-65-OLED');
    await page.getByTestId('save').click();
    await expect(page.getByTestId('error-sku')).toHaveText('Sku is already used.');
    await expect(page.getByTestId('field-sku')).toHaveAttribute('aria-invalid', 'true');
    await expect(page.getByTestId('saved')).toHaveCount(0);
    expect(mock.puts).toHaveLength(1);
    expect(mock.products[0].sku).toBe('TV-55-OLED');
    await page.getByTestId('field-sku').fill('TV-55-OLED-B');
    await expect(page.getByTestId('error-sku')).toBeHidden();
  });

  test('server reference error shows under the lookup', async ({ page }) => {
    const mock = await mockApi(page, [tv55()]);
    await page.goto('/catalogue/product/7');
    await expect(page.getByTestId('field-brand')).toHaveValue('Lumina');
    mock.brands.splice(0, 1); // Lumina deleted while the page was open
    await page.getByTestId('save').click();
    await expect(page.getByTestId('error-brand')).toHaveText('Brand 3 does not exist.');
  });

  test('404 shows not found and a link back to the Products list', async ({ page }) => {
    const mock = await mockApi(page, [tv55()]);
    await page.goto('/catalogue/product/999');
    await expect(page.getByTestId('not-found')).toContainText('Product 999 was not found.');
    await expect(page.getByTestId('field-sku')).toHaveCount(0);
    expect(mock.reads).toEqual(['999']);
    const back = page.getByTestId('back-to-list');
    await expect(back).toHaveText('Back to Products');
    await back.click();
    await expect(page).toHaveURL(/\/catalogue\/product$/);
    await expect(page.getByTestId('page-title')).toHaveText('Products');
  });

  test('/catalogue/product/new shows the create form, not the detail page', async ({ page }) => {
    const mock = await mockApi(page, [tv55()]);
    await page.goto('/catalogue/product/new');
    await expect(page.getByTestId('page-title')).toHaveText('New product');
    await expect(page.getByTestId('field-sku')).toHaveValue('');
    await expect(page.getByTestId('detail-page')).toHaveCount(0);
    expect(mock.reads).toHaveLength(0);
  });
});

test.describe('sections', () => {
  for (const route of ['/catalogue/product/7', '/catalogue/product/new']) {
    test(`headings in order with an untitled final block on ${route}`, async ({ page }) => {
      await mockApi(page, [tv55()]);
      await page.goto(route);
      const sections = page.getByTestId('section');
      await expect(sections).toHaveCount(3);
      await expect(page.getByTestId('section-title')).toHaveText(['Identity', 'Pricing and warranty']);
      await expect(sections.nth(0).locator('[data-testid^="field-"]')).toHaveCount(4);
      for (const f of ['sku', 'name', 'brand', 'category']) await expect(sections.nth(0).getByTestId('field-' + f)).toBeVisible();
      for (const f of ['price', 'warrantyMonths']) await expect(sections.nth(1).getByTestId('field-' + f)).toBeVisible();
      const last = sections.nth(2);
      await expect(last.getByTestId('section-title')).toHaveCount(0);
      await expect(last.getByText('Status')).toBeVisible();
      await expect(last.getByTestId('field-status')).toBeVisible();
    });
  }

  test('a stacked section shows one field per line in a narrower column', async ({ page }, ti) => {
    await mockApi(page, [tv55()]);
    await page.goto('/catalogue/product/7');
    const sections = page.getByTestId('section');
    await expect(sections.nth(1).locator('[data-layout="stacked"]')).toHaveCount(1);
    await expect(sections.nth(0).locator('[data-layout="grid"]')).toHaveCount(1);
    const price = (await page.getByTestId('field-price').boundingBox())!;
    const warranty = (await page.getByTestId('field-warrantyMonths').boundingBox())!;
    expect(warranty.y).toBeGreaterThan(price.y + price.height);
    expect(Math.abs(warranty.x - price.x)).toBeLessThan(1);
    if (!isPhone(ti)) {
      const sku = (await page.getByTestId('field-sku').boundingBox())!;
      expect(price.width).toBeLessThan(sku.width);
    }
  });

  test('a page without sections shows its fields as one untitled block', async ({ page }) => {
    await mockApi(page, [tv55()], { sections: false });
    for (const route of ['/catalogue/product/7', '/catalogue/product/new']) {
      await page.goto(route);
      await expect(page.getByTestId('section')).toHaveCount(1);
      await expect(page.getByTestId('section-title')).toHaveCount(0);
      await expect(page.getByTestId('section').locator('[data-testid^="field-"]')).toHaveCount(7);
    }
  });
});

test.describe('rows open the detail page', () => {
  test('clicking product 7 opens /catalogue/product/7', async ({ page }, ti) => {
    const mock = await mockApi(page, [product(1, 'Alpha'), tv55()]);
    await page.goto('/');
    await rows(page, ti).filter({ hasText: 'TV-55-OLED' }).click();
    await expect(page).toHaveURL(/\/catalogue\/product\/7$/);
    await expect(page.getByTestId('field-sku')).toHaveValue('TV-55-OLED');
    expect(mock.reads).toEqual(['7']);
  });

  test('Enter on a focused row opens it', async ({ page }, ti) => {
    await mockApi(page, [product(1, 'Alpha'), tv55()]);
    await page.goto('/');
    const row = rows(page, ti).filter({ hasText: 'TV-55-OLED' });
    await expect(row).toHaveAttribute('tabindex', '0');
    await row.focus();
    await page.keyboard.press('Enter');
    await expect(page).toHaveURL(/\/catalogue\/product\/7$/);
    await expect(page.getByTestId('detail-page')).toBeVisible();
  });

  test('rows stay inert without detailPage', async ({ page }, ti) => {
    const mock = await mockApi(page, [tv55()], { detailPage: false });
    await page.goto('/');
    const row = rows(page, ti).first();
    await expect(row).toContainText('TV-55-OLED');
    await expect(row).not.toHaveAttribute('tabindex', /.*/);
    await row.click();
    await expect(page).toHaveURL(/\/catalogue\/product$/);
    expect(mock.reads).toHaveLength(0);
  });
});
