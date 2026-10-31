import { expect, test } from '@playwright/test';
import { isPhone, reset, shot, useTheme } from './helpers';

test.beforeEach(async ({ page }) => reset(page));

test.describe('form template', () => {
  test('Q3: field types map to controls; child grid; smoke + screenshots', async ({ page }, ti) => {
    await page.goto('/orders/1');
    await expect(page.getByTestId('record-title')).toHaveText('SO-1001');
    await expect(page.getByTestId('field-number')).toHaveAttribute('type', 'text');
    await expect(page.getByTestId('field-customer')).toHaveAttribute('role', 'combobox');
    await expect(page.getByTestId('field-status')).toHaveJSProperty('tagName', 'SELECT');
    await expect(page.getByTestId('field-status')).toBeDisabled(); // changes only through commands
    await expect(page.getByTestId('field-orderDate')).toHaveAttribute('type', 'date');
    await expect(page.getByTestId('field-orderDate')).toHaveValue('2026-10-01');
    await expect(page.getByTestId('field-priority')).toHaveAttribute('type', 'number');
    await expect(page.getByTestId('field-discount')).toHaveAttribute('inputmode', 'decimal');
    await expect(page.getByTestId('field-discount')).toHaveValue('0.00');
    await expect(page.getByTestId('field-rush')).toHaveAttribute('type', 'checkbox');
    await expect(page.getByTestId('field-total')).toHaveJSProperty('tagName', 'OUTPUT');
    // Review section: visibleWhen { status ne Draft } -> visible for a Submitted order
    await expect(page.getByTestId('section-Review')).toBeVisible();
    await expect(page.getByTestId('section-Lines')).toContainText('Noise-cancelling headphones');
    if (!isPhone(ti)) await expect(page.getByTestId('child-grid-lines').locator('th')).toHaveText(['Product', 'Quantity', 'Unit Price', 'Line Total']);
    await shot(page, ti, 'form-default');
    await useTheme(page, 'ocean');
    await shot(page, ti, 'form-ocean');
  });

  test('Q3: field rules run in the browser and block the save', async ({ page }) => {
    const puts: string[] = [];
    page.on('request', (r) => r.method() === 'PUT' && puts.push(r.url()));
    await page.goto('/orders/1');
    const num = page.getByTestId('field-number');
    await num.fill('');
    await num.blur();
    await expect(page.getByTestId('error-number')).toHaveText('Number is required.');
    await num.fill('X-1');
    await expect(page.getByTestId('error-number')).toHaveText('Use the form SO-1234'); // pattern
    await num.fill('SO-' + '1'.repeat(18));
    await expect(page.getByTestId('error-number')).toHaveText('Number must be at most 20 characters.'); // max (length)
    await num.fill('SO-1001');
    await expect(page.getByTestId('error-number')).toBeHidden();

    const prio = page.getByTestId('field-priority');
    await prio.fill('9');
    await prio.blur();
    await expect(page.getByTestId('error-priority')).toHaveText('Priority must be at most 5.');
    await prio.fill('0');
    await expect(page.getByTestId('error-priority')).toHaveText('Priority must be at least 1.');
    await prio.fill('2.5');
    await expect(page.getByTestId('error-priority')).toHaveText('Priority must be a whole number.');
    await prio.fill('3');

    const disc = page.getByTestId('field-discount');
    await disc.fill('60');
    await disc.blur();
    await expect(page.getByTestId('error-discount')).toHaveText('Discount must be at most 50.');
    await disc.fill('1.234');
    await expect(page.getByTestId('error-discount')).toHaveText('Discount must be a number with at most 2 decimals.');
    await page.getByTestId('save').click();
    await expect(page.getByTestId('error-discount')).toBeVisible();
    expect(puts).toEqual([]); // invalid form never reached the server
    await disc.fill('7.50');

    const cust = page.getByTestId('field-customer');
    await cust.fill('');
    await page.getByTestId('field-priority').focus();
    await expect(page.getByTestId('error-customer')).toHaveText('Customer is required.');
  });

  test('Q3: server-side field error maps back to the field; lookup saves', async ({ page }, ti) => {
    await page.goto('/orders/1');
    await page.getByTestId('field-number').fill('SO-1002'); // passes browser rules, duplicate on the server
    await page.getByTestId('save').click();
    await expect(page.getByTestId('error-number')).toHaveText('Order number SO-1002 is already used by another order.');
    await shot(page, ti, 'form-server-error');
    await page.getByTestId('field-number').fill('SO-1001');
    await expect(page.getByTestId('error-number')).toBeHidden(); // editing clears the server error

    await page.getByTestId('field-customer').fill('hel');
    await page.getByRole('option', { name: 'Helix Hi-Fi' }).click();
    await page.getByTestId('save').click();
    await expect(page.getByTestId('saved')).toBeVisible();
    await page.reload();
    await expect(page.getByTestId('field-customer')).toHaveValue('Helix Hi-Fi');
  });

  test('Q4: SubmitOrder on the form follows state, role and the server rule', async ({ page }) => {
    await page.goto('/orders/1'); // Submitted
    await expect(page.getByTestId('field-number')).toBeVisible();
    await expect(page.getByTestId('action-SubmitOrder')).toHaveCount(0);

    await page.goto('/orders/3'); // Draft, no lines
    await expect(page.getByTestId('section-Review')).toHaveCount(0); // visibleWhen status ne Draft
    await page.getByTestId('action-SubmitOrder').click();
    await expect(page.getByTestId('error-lines')).toHaveText('An order needs at least one line before it can be submitted.');
    await page.getByTestId('role').selectOption('Manager');
    await expect(page.getByTestId('action-SubmitOrder')).toHaveCount(0);
    await page.getByTestId('role').selectOption('Sales');

    await page.goto('/orders/6'); // Draft with lines
    await page.getByTestId('action-SubmitOrder').click();
    await expect(page.getByTestId('field-status')).toHaveValue('Submitted');
    await expect(page.getByTestId('action-SubmitOrder')).toHaveCount(0);
    await expect(page.getByTestId('section-Review')).toBeVisible();
  });
});
