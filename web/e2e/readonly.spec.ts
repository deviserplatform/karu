// Mock-only cases for read-only fields, read-only records and the state progress (web-renderer: Detail template,
// State progress). Run in both viewport projects.
import { expect } from '@playwright/test';
import { BRANDS, actionsFor, mockApi, product, test, withActions } from './fixtures';

const tv55 = () => product(7, '55" OLED TV', '1299.00', 'TV-55-OLED', BRANDS[0]);
const FIELDS = ['sku', 'name', 'brand', 'category', 'price', 'warrantyMonths', 'status'];

test.describe('read-only fields and records', () => {
  test('read-only state field not sent', async ({ page }) => {
    const mock = await mockApi(page, [withActions(tv55(), actionsFor('Active'))], { lifecycle: true });
    await page.goto('/catalogue/product/7');
    await expect(page.getByTestId('field-status')).toHaveValue('Active');
    await expect(page.getByTestId('field-status')).toBeDisabled();
    await expect(page.getByTestId('field-price')).toBeEditable();

    await page.getByTestId('field-price').fill('1199.00');
    await page.getByTestId('save').click();
    await expect(page.getByTestId('saved')).toHaveText('Saved');
    expect(mock.puts).toHaveLength(1);
    const body = mock.puts[0].body;
    expect(body).not.toHaveProperty('status');
    expect(Object.keys(body).sort()).toEqual(['brand', 'category', 'name', 'price', 'sku', 'warrantyMonths']);
    expect(body['price']).toBe('1199.00');
    // The stored state is kept and still shown, still not editable.
    await expect(page.getByTestId('field-status')).toHaveValue('Active');
    await expect(page.getByTestId('field-status')).toBeDisabled();
    await expect(page.getByTestId('field-price')).toHaveValue('1199.00');
  });

  test('record that cannot be edited', async ({ page }) => {
    const mock = await mockApi(page, [withActions(product(8, '65" OLED TV', '1899.00', 'TV-65-OLED'), ['delete'])], { lifecycle: true });
    await page.goto('/catalogue/product/8');
    await expect(page.getByTestId('field-sku')).toHaveValue('TV-65-OLED');
    await expect(page.getByTestId('detail-page')).toHaveAttribute('data-readonly', 'true');
    for (const f of FIELDS) await expect(page.getByTestId('field-' + f)).toBeDisabled();
    await expect(page.getByTestId('save')).toHaveCount(0);
    await expect(page.getByTestId('cancel')).toBeVisible();
    expect(mock.puts).toHaveLength(0);
  });

  test('a read-only record and then an editable one: the edit mode follows each record', async ({ page }) => {
    await mockApi(page, [withActions(tv55(), ['update', 'delete']), withActions(product(8, 'Old TV'), ['delete'])], { lifecycle: true });
    await page.goto('/catalogue/product/8');
    await expect(page.getByTestId('field-name')).toHaveValue('Old TV');
    await expect(page.getByTestId('field-name')).toBeDisabled();
    await page.goto('/catalogue/product/7');
    await expect(page.getByTestId('field-name')).toHaveValue('55" OLED TV');
    await expect(page.getByTestId('field-name')).toBeEditable();
    await expect(page.getByTestId('field-brand')).toBeEditable();
    await expect(page.getByTestId('field-status')).toBeDisabled();
    await expect(page.getByTestId('save')).toBeVisible();
  });

  test('records without actions can be edited and saved as before', async ({ page }) => {
    const mock = await mockApi(page, [tv55()]);
    await page.goto('/catalogue/product/7');
    await expect(page.getByTestId('field-sku')).toHaveValue('TV-55-OLED');
    await expect(page.getByTestId('detail-page')).toHaveAttribute('data-readonly', 'false');
    for (const f of FIELDS) await expect(page.getByTestId('field-' + f)).toBeEnabled();
    await expect(page.getByTestId('state-progress')).toHaveCount(0);
    await page.getByTestId('field-name').fill('55" OLED TV (2026)');
    await page.getByTestId('save').click();
    await expect(page.getByTestId('saved')).toBeVisible();
    expect(mock.puts[0].body).toMatchObject({ name: '55" OLED TV (2026)', status: 'Active' });
  });
});

test.describe('state progress', () => {
  test('active product: Draft, Active, Discontinued with Active current', async ({ page }) => {
    await mockApi(page, [withActions(tv55(), actionsFor('Active'))], { lifecycle: true });
    await page.goto('/catalogue/product/7');
    const progress = page.getByRole('list', { name: 'Status' });
    await expect(progress).toBeVisible();
    await expect(progress.getByTestId('state-step-label')).toHaveText(['Draft', 'Active', 'Discontinued']);
    const current = progress.locator('[aria-current="step"]');
    await expect(current).toHaveCount(1);
    await expect(current).toHaveAttribute('data-value', 'Active');
    await expect(current.getByTestId('state-step-label')).toHaveText('Active');
    await expect(progress.getByTestId('state-step').nth(0)).not.toHaveAttribute('aria-current', /.*/);
  });

  test('a draft product marks Draft as current', async ({ page }) => {
    await mockApi(page, [withActions({ ...tv55(), status: 'Draft' }, actionsFor('Draft'))], { lifecycle: true });
    await page.goto('/catalogue/product/7');
    await expect(page.locator('[data-testid="state-progress"] [aria-current="step"]')).toHaveAttribute('data-value', 'Draft');
  });
});
