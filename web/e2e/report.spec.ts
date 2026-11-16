// Report template (web-renderer: Report template). Mock-only; group 11 covers the real runtime.
import { expect } from '@playwright/test';
import type { Page } from '@playwright/test';
import { mockApi, mockReport, product, reportRow, test } from './fixtures';

const isPhone = (ti: { project: { name: string } }) => ti.project.name === 'phone';
const rows = (page: Page, phone: boolean) => page.getByTestId(phone ? 'card' : 'grid-row');
const open = async (page: Page, answer: Parameters<typeof mockReport>[1]) => {
  await mockApi(page, [product(1, 'Alpha')], { report: true });
  const report = await mockReport(page, answer);
  await page.goto('/catalogue/brand-summary-report');
  return report;
};

test.describe('report template', () => {
  test('Report rows: values, no links, buttons or sort controls, only p. parameters sent', async ({ page }, ti) => {
    const report = await open(page, { status: 200, json: { items: [reportRow('Lumina', 2, '150.01'), reportRow('Sonora', 10, '7.50')], truncated: false } });
    await page.getByTestId('param-minPrice').fill('0');
    await page.getByTestId('param-apply').click();
    await expect(rows(page, isPhone(ti))).toHaveCount(2);
    const first = rows(page, isPhone(ti)).first();
    await expect(first).toContainText('Lumina');
    await expect(first).toContainText('2');
    await expect(first).toContainText('150.01');
    await expect(rows(page, isPhone(ti)).nth(1)).toContainText('7.50');
    expect(report.requests.map((u) => u.search)).toEqual(['?p.minPrice=0']);
    const region = page.getByTestId(isPhone(ti) ? 'cards' : 'grid');
    await expect(region.locator('a, button, [data-detail], [tabindex]')).toHaveCount(0);
    await expect(page.locator('[data-testid^="sort-"]')).toHaveCount(0);
    await expect(page.getByTestId('pager')).toHaveCount(0);
    await expect(page.getByTestId('action-create')).toHaveCount(0);
    await expect(page.getByTestId('truncated')).toHaveCount(0);
    if (!isPhone(ti)) {
      await expect(page.getByTestId('grid').locator('th')).toHaveText(['Brand', 'Products', 'Average price']);
      await expect(page.getByTestId('grid').locator('th button')).toHaveCount(0);
    }
  });

  test('decimals are shown from their string with the column scale', async ({ page }, ti) => {
    await open(page, { status: 200, json: { items: [reportRow('Lumina', 2, '5.5'), reportRow('Sonora', 1, '0.10')], truncated: false } });
    await page.getByTestId('param-minPrice').fill('0');
    await page.getByTestId('param-apply').click();
    await expect(rows(page, isPhone(ti)).first()).toContainText('5.50');
    await expect(rows(page, isPhone(ti)).nth(1)).toContainText('0.10');
  });

  test('Truncated report', async ({ page }, ti) => {
    await open(page, { status: 200, json: { items: [reportRow('Lumina', 2, '150.01'), reportRow('Sonora', 1, '20.00')], truncated: true } });
    await page.getByTestId('param-minPrice').fill('0');
    await page.getByTestId('param-apply').click();
    await expect(page.getByTestId('truncated')).toHaveText('Showing the first 2 rows.');
    await expect(rows(page, isPhone(ti))).toHaveCount(2);
  });

  test('Empty report', async ({ page }) => {
    await open(page, { status: 200, json: { items: [], truncated: false } });
    await page.getByTestId('param-minPrice').fill('0');
    await page.getByTestId('param-apply').click();
    await expect(page.getByTestId('empty')).toHaveText('No rows.');
    await expect(page.getByTestId('action-create')).toHaveCount(0);
    await expect(page.getByTestId('truncated')).toHaveCount(0);
  });

  test('a server error on the parameter shows at the control, others above the grid', async ({ page }) => {
    await open(page, { status: 422, json: { errors: [{ field: 'p.minPrice', code: 'paramInvalid', message: 'Min price needs a number such as 12.50.' }] } });
    await page.getByTestId('param-minPrice').fill('1');
    await page.getByTestId('param-apply').click();
    await expect(page.getByTestId('param-error-minPrice')).toHaveText('Min price needs a number such as 12.50.');
    await expect(page.getByTestId('list-errors')).toHaveCount(0);
  });

  test('other errors are listed above the grid', async ({ page }) => {
    await open(page, { status: 500, json: { errors: [{ field: null, code: 'sqlQueryFailed', message: 'Query Catalogue.BrandSummary failed.' }] } });
    await page.getByTestId('param-minPrice').fill('1');
    await page.getByTestId('param-apply').click();
    await expect(page.getByTestId('list-errors')).toContainText('Query Catalogue.BrandSummary failed.');
  });

  test('a report without parameters requests at once', async ({ page }) => {
    await mockApi(page, [product(1, 'Alpha')], { report: { params: [] } });
    const report = await mockReport(page, { status: 200, json: { items: [reportRow('Lumina', 2, '150.01')], truncated: false } });
    await page.goto('/catalogue/brand-summary-report');
    await expect(page.getByTestId('param-form')).toHaveCount(0);
    await expect(page.getByTestId('page-title')).toHaveText('Brand summary report');
    await expect.poll(() => report.requests.map((u) => u.search)).toEqual(['']);
  });

  test('an unknown template still shows UnknownTemplate', async ({ page }) => {
    await mockApi(page, [product(1, 'Alpha')], { report: true });
    await page.goto('/catalogue/mystery');
    await expect(page.getByTestId('unknown-template')).toContainText('kanban');
  });
});
