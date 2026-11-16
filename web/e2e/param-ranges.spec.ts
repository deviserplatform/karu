import { expect } from '@playwright/test';
import { mockApi, ParamMeta, product, test } from './fixtures';

// The form must refuse values the server's Int64/Decimal/DateOnly parsers reject, before issuing a request.
test('parameter numeric and calendar ranges match the server', async ({ page }, ti) => {
  const params: ParamMeta[] = [
    { field: 'count', label: { key: 'k', text: 'Count' }, type: 'int' },
    { field: 'amount', label: { key: 'k', text: 'Amount' }, type: 'decimal' },
    { field: 'brand', label: { key: 'k', text: 'Supplier' }, type: 'ref', targetLabel: { key: 'catalogue.Brand', text: 'Brand' } },
    { field: 'day', label: { key: 'k', text: 'Day' }, type: 'date' },
  ];
  const mock = await mockApi(page, [product(1, 'Alpha', '10.00')], { queryList: true, params });
  await page.goto('/catalogue/product');
  await expect(page.getByTestId('param-form')).toBeVisible();
  await expect(page.getByTestId(ti.project.name === 'phone' ? 'card' : 'grid-row')).toHaveCount(1);
  const before = mock.listRequests.length;
  await page.getByTestId('param-count').fill('9223372036854775808');
  await page.getByTestId('param-amount').fill('79228162514264337593543950336');
  await page.getByTestId('param-brand').fill('9223372036854775808');
  await page.getByTestId('param-apply').click();
  await expect(page.getByTestId('param-error-count')).toHaveText('Count needs a whole number.');
  await expect(page.getByTestId('param-error-amount')).toHaveText('Amount needs a number such as 12.50.');
  await expect(page.getByTestId('param-error-brand')).toHaveText('Supplier needs the id of a brand.');
  await page.waitForTimeout(300);
  expect(mock.listRequests.length).toBe(before);

  await page.getByTestId('param-count').fill('-9223372036854775808');
  await page.getByTestId('param-amount').fill('79228162514264337593543950335');
  await page.getByTestId('param-brand').fill('9223372036854775807');
  await page.getByTestId('param-day').fill('0001-01-01');
  await page.getByTestId('param-apply').click();
  await expect.poll(() => mock.listRequests.length).toBe(before + 1);
  const sent = mock.listRequests.at(-1)!;
  expect(sent.searchParams.get('p.count')).toBe('-9223372036854775808');
  expect(sent.searchParams.get('p.amount')).toBe('79228162514264337593543950335');
  expect(sent.searchParams.get('p.brand')).toBe('9223372036854775807');
  expect(sent.searchParams.get('p.day')).toBe('0001-01-01');
});

test('datetime calendar validation and UTC year edges', async ({ page }) => {
  const params: ParamMeta[] = [{ field: 'since', label: { key: 'k', text: 'Since' }, type: 'datetime' }];
  const mock = await mockApi(page, [product(1, 'Alpha', '10.00')], { queryList: true, params });
  await page.goto('/catalogue/product');
  await expect(page.getByTestId('param-form')).toBeVisible();
  const before = mock.listRequests.length;
  const since = page.getByTestId('param-since');
  const setRaw = (value: string) => since.evaluate((el, v) => {
    (el as HTMLInputElement).type = 'text';
    (el as HTMLInputElement).value = v;
    el.dispatchEvent(new Event('input', { bubbles: true }));
  }, value);
  for (const bad of [
    '1900-02-29T12:00:00Z', '2100-02-29T12:00:00Z', '2026-02-29T12:00:00Z',
    '2026-04-31T12:00:00Z', '2026-13-01T12:00:00Z', '2026-03-01T24:00:00Z',
    '2026-03-01T12:60:00Z', '2026-03-01T12:00:60Z', '2026-03-01T12:00:00+24:00',
    '9999-12-31T23:59:59.999-01:00',
  ]) {
    await setRaw(bad);
    await page.getByTestId('param-apply').click();
    await expect(page.getByTestId('param-error-since'), bad).toHaveText('Since needs a date and time such as 2026-01-31T09:30:00Z.');
  }
  await page.waitForTimeout(300);
  expect(mock.listRequests.length).toBe(before);
  for (const good of ['2000-02-29T12:00:00.000Z', '2024-02-29T12:00:00.000Z', '0001-01-01T00:00:00.000Z', '9999-12-31T23:59:59.999Z']) {
    const count = mock.listRequests.length;
    await setRaw(good);
    await page.getByTestId('param-apply').click();
    await expect.poll(() => mock.listRequests.length, good).toBe(count + 1);
    expect(mock.listRequests.at(-1)!.searchParams.get('p.since')).toBe(good);
  }
});

// A JS Date drops everything past milliseconds, so the form reads the raw text; a UTC-ahead zone or year 0 never reaches the wire.
test('datetime and date parameters refuse what the server refuses', async ({ page }) => {
  const params: ParamMeta[] = [
    { field: 'since', label: { key: 'k', text: 'Since' }, type: 'datetime' },
    { field: 'day', label: { key: 'k', text: 'Day' }, type: 'date' },
  ];
  const mock = await mockApi(page, [product(1, 'Alpha', '10.00')], { queryList: true, params });
  await page.goto('/catalogue/product');
  await expect(page.getByTestId('param-form')).toBeVisible();
  const before = mock.listRequests.length;
  const since = page.getByTestId('param-since');
  const message = 'Since needs a date and time such as 2026-01-31T09:30:00Z.';
  for (const bad of ['2026-03-01T00:00:00.0005', '2026-03-01T00:00:00.0000001', '0000-06-01T00:00', '2026-03-01T00:00:00.0010001+01:00', '0001-01-01T00:00:00+01:00']) {
    await since.evaluate((el, v) => {
      (el as HTMLInputElement).type = 'text'; // bypass the control's own sanitising: the handler reads the raw text
      (el as HTMLInputElement).value = v;
      el.dispatchEvent(new Event('input', { bubbles: true }));
    }, bad);
    await page.getByTestId('param-apply').click();
    await expect(page.getByTestId('param-error-since'), bad).toHaveText(message);
  }
  await since.evaluate((el) => { (el as HTMLInputElement).type = 'text'; el.dispatchEvent(new Event('input', { bubbles: true })); });
  await page.getByTestId('param-day').evaluate((el) => { (el as HTMLInputElement).type = 'text'; (el as HTMLInputElement).value = '0000-01-01'; el.dispatchEvent(new Event('input', { bubbles: true })); });
  await since.evaluate((el, v) => { (el as HTMLInputElement).value = v; el.dispatchEvent(new Event('input', { bubbles: true })); }, '2026-03-01T00:00:00');
  await page.getByTestId('param-apply').click();
  await expect(page.getByTestId('param-error-day')).toHaveText('Day needs a date such as 2026-01-31.');
  await page.waitForTimeout(300);
  expect(mock.listRequests.length).toBe(before);

  await page.getByTestId('param-day').evaluate((el) => { (el as HTMLInputElement).value = ''; el.dispatchEvent(new Event('input', { bubbles: true })); });
  await since.evaluate((el, v) => { (el as HTMLInputElement).value = v; el.dispatchEvent(new Event('input', { bubbles: true })); }, '2026-03-01T01:00:00.0010000+01:00');
  await page.getByTestId('param-apply').click();
  await expect.poll(() => mock.listRequests.length).toBe(before + 1);
  expect(mock.listRequests.at(-1)!.searchParams.get('p.since')).toBe('2026-03-01T00:00:00.001Z');
});
