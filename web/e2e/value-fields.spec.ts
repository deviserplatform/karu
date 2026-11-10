import { expect } from '@playwright/test';
import { mockApi, test } from './fixtures';

test('create nested billing, keyboard through parts, and send optional empty value as null', async ({ page }) => {
  const mock = await mockApi(page, [], { customers: true });
  await page.goto('/customers/customer/new');
  await expect(page.getByTestId('value-billing').locator('legend')).toHaveText('Billing');
  const parts = ['line1', 'line2', 'city', 'postalCode', 'country'];
  for (const part of parts) await expect(page.getByTestId(`field-billing.${part}`)).toBeVisible();
  // A part keeps the control of its type: an enum part is a select, labelled by its part label.
  await expect(page.getByTestId('field-shipping.kind')).toHaveJSProperty('tagName', 'SELECT');
  await expect(page.getByLabel('Kind')).toHaveAttribute('data-testid', 'field-shipping.kind');
  await page.getByTestId('field-name').fill('Acme');
  await page.getByTestId('field-billing.line1').focus();
  for (const part of parts.slice(1)) {
    await page.keyboard.press('Tab');
    await expect(page.getByTestId(`field-billing.${part}`)).toBeFocused();
  }
  await page.getByTestId('field-billing.line1').fill('1 Main');
  await page.getByTestId('field-billing.city').fill('Berlin');
  await page.getByTestId('field-billing.postalCode').fill('10115');
  await page.getByTestId('field-billing.country').fill('DE');
  await page.getByTestId('save').click();
  await expect.poll(() => mock.posts.length).toBe(1);
  expect(mock.posts[0]).toMatchObject({ billing: { line1: '1 Main', city: 'Berlin', postalCode: '10115', country: 'DE' }, shipping: null });
});

test('part rule blocks submit and nested server error renders on the part; detail edits nested value', async ({ page }) => {
  const mock = await mockApi(page, [], { customers: true });
  await page.goto('/customers/customer/new');
  await page.getByTestId('field-name').fill('Acme');
  await page.getByTestId('field-billing.line1').fill('1 Main');
  await page.getByTestId('field-billing.postalCode').fill('10115');
  await page.getByTestId('field-billing.country').fill('XX');
  await page.getByTestId('save').click();
  await expect(page.getByTestId('error-billing.city')).toContainText('City is required.');
  expect(mock.posts).toHaveLength(0);
  await page.getByTestId('field-billing.city').fill('Berlin');
  await page.getByTestId('save').click();
  await expect(page.getByTestId('error-billing.country')).toContainText('Country is invalid.');
  // Editing the part removes the server message.
  await page.getByTestId('field-billing.country').fill('DE');
  await expect(page.getByTestId('error-billing.country')).toHaveCount(0);
  await page.goto('/customers/customer/4');
  await expect(page.getByTestId('field-billing.city')).toHaveValue('Berlin');
  await page.getByTestId('field-billing.city').fill('Hamburg');
  await page.getByTestId('save').click();
  await expect(page.getByTestId('saved')).toBeVisible();
  expect(mock.puts.at(-1)?.body).toMatchObject({ billing: { city: 'Hamburg' } });
});
