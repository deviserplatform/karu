import { expect, test } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';
import { evidence, isPhone, primary600, reset, shot, useTheme } from './helpers';

test.beforeEach(async ({ page }) => reset(page));

test.describe('list template', () => {
  test('Q1: navigation and routes come from metadata; unknown template fails visibly', async ({ page }) => {
    await page.goto('/');
    await expect(page).toHaveURL(/\/orders$/); // first navigation entry
    const nav = page.getByTestId('nav').getByRole('link');
    await expect(nav).toHaveText(['Orders', 'Customer List', 'Draft Orders', 'Order Board']);
    await nav.filter({ hasText: 'Draft Orders' }).click();
    await expect(page).toHaveURL(/\/draft-orders$/);
    await expect(page.getByTestId('page-title')).toHaveText('Draft Orders');
    await nav.filter({ hasText: 'Order Board' }).click();
    await expect(page.getByTestId('unknown-template')).toContainText('kanban');
  });

  test('Q2: grid columns, sort, paging, decimal precision (smoke + screenshots)', async ({ page }, ti) => {
    await page.goto('/orders');
    await expect(page.getByTestId('page-title')).toHaveText('Order List');
    await expect(page.getByTestId('row-count')).toHaveText('15 rows');
    await expect(page.getByTestId('pager-status')).toHaveText('Rows 1–10 of 15');

    if (!isPhone(ti)) {
      const grid = page.getByTestId('grid');
      await expect(grid.locator('th')).toHaveText([/Number/, /Customer/, /Status/, /Total/, /Actions/]);
      await expect(page.getByTestId('grid-row')).toHaveCount(10);
      // Server-side sort on total, descending: the >2^53 decimal comes first, digits intact.
      await page.getByTestId('sort-total').click();
      await expect(grid.locator('th').nth(3)).toHaveAttribute('aria-sort', 'ascending');
      await page.getByTestId('sort-total').click();
      await expect(grid.locator('th').nth(3)).toHaveAttribute('aria-sort', 'descending');
      const first = page.getByTestId('grid-row').first();
      await expect(first.locator('[data-col=number]')).toHaveText('SO-1004');
      await expect(first.locator('[data-col=total]')).toHaveText('12,345,678,901,234,567.89');
      await page.getByTestId('sort-number').click();
    } else {
      await expect(page.getByTestId('grid')).toBeHidden();
      await expect(page.getByTestId('card')).toHaveCount(10);
    }
    await shot(page, ti, 'list-default');

    await page.getByTestId('next').click();
    await expect(page.getByTestId('pager-status')).toHaveText('Rows 11–15 of 15');
    await page.getByTestId('prev').click();
    await expect(page.getByTestId('pager-status')).toHaveText('Rows 1–10 of 15');

    await useTheme(page, 'ocean');
    await shot(page, ti, 'list-ocean');
  });

  test('Q2: user filters only on allowed columns; the server rejects others', async ({ page }) => {
    await page.goto('/orders');
    await expect(page.getByTestId('filter-field').locator('option')).toHaveText(['Number', 'Customer', 'Status']);
    await page.getByTestId('filter-field').selectOption('customer');
    await expect(page.getByTestId('filter-op').locator('option')).toHaveText(['contains', 'starts with', '=']);
    await page.getByTestId('filter-value').fill('delta');
    await page.getByTestId('filter-add').click();
    await expect(page.getByTestId('filter-chips')).toContainText('Customer contains "delta"');
    const r = await page.request.get('/api/queries/OpenOrders?f=customer:contains:delta');
    const expected = (await r.json()).total;
    expect(expected).toBeGreaterThan(0);
    await expect(page.getByTestId('row-count')).toHaveText(`${expected} rows`);
    // Not an allowed filter column -> 400 with errors[{field, message}]
    const bad = await page.request.get('/api/queries/OpenOrders?f=total:gt:100');
    expect(bad.status()).toBe(400);
    expect(await bad.json()).toEqual({ errors: [{ field: 'total', message: 'Filtering on total is not allowed' }] });
  });

  test('Q4: command buttons follow state and role flags', async ({ page }) => {
    await page.goto('/orders');
    await expect(page.getByTestId('row-count')).toHaveText('15 rows');
    // OpenOrders only holds Submitted orders, so SubmitOrder (from Draft) is never allowed there.
    await expect(page.getByTestId('action-SubmitOrder')).toHaveCount(0);

    await page.goto('/draft-orders');
    await expect(page.getByTestId('default-badge')).toBeHidden(); // has a UI override, but columns are defaults
    await expect(page.getByTestId('row-count')).toHaveText('8 rows');
    await expect(page.locator('[data-testid=action-SubmitOrder]:visible')).toHaveCount(8);
    await page.getByTestId('role').selectOption('Manager');
    await expect(page.locator('[data-testid=action-SubmitOrder]:visible')).toHaveCount(0);
    await page.getByTestId('role').selectOption('Sales');
    await expect(page.locator('[data-testid=action-SubmitOrder]:visible')).toHaveCount(8);
    // Submitting a draft without lines returns the rule error; with lines it leaves the list.
    await page.locator('[data-testid=action-SubmitOrder]:visible').first().click(); // SO-1003 has no lines
    await expect(page.getByTestId('list-errors')).toContainText('SO-1003: An order needs at least one line');
    await page.locator('[data-testid=action-SubmitOrder]:visible').nth(1).click(); // SO-1006
    await expect(page.getByTestId('row-count')).toHaveText('7 rows');
  });

  test('Q5: a class that appears only in metadata is not styled; a safelisted one is', async ({ page }, ti) => {
    test.skip(isPhone(ti), 'desktop table is enough for this check');
    await page.goto('/orders');
    const row = page.getByTestId('grid-row').first();
    const total = row.locator('[data-col=total]');
    const status = row.locator('[data-col=status]');
    await expect(total).toHaveClass(/bg-fuchsia-200/); // class is on the element ...
    await expect(total).toHaveCSS('background-color', 'rgba(0, 0, 0, 0)'); // ... but has no CSS rule
    await expect(status).toHaveClass(/bg-lime-200/);
    await expect(status).not.toHaveCSS('background-color', 'rgba(0, 0, 0, 0)'); // safelisted via @source inline()
    await page.getByTestId('grid').screenshot({ path: evidence('metadata-only-class-desktop.png') });
  });

  test('Q6: theme from a CSS file written at runtime, no rebuild', async ({ page }) => {
    const probe = path.resolve(__dirname, '..', 'themes', 'probe.css');
    fs.writeFileSync(probe, ':root{--color-primary-700: rgb(200, 30, 90); --font-sans: "DejaVu Sans Mono", monospace;}');
    try {
      await page.goto('/orders');
      const header = page.locator('header');
      const compiledDefault = await header.evaluate((e) => getComputedStyle(e).backgroundColor);
      await useTheme(page, 'ocean');
      await expect(header).toHaveCSS('background-color', 'rgb(15, 118, 110)');
      await expect(page.locator('body')).toHaveCSS('font-family', /DejaVu Serif/);
      await expect.poll(() => primary600(page)).toBe('#0d9488');
      await page.getByTestId('theme').selectOption('probe'); // listed from the themes/ folder at runtime
      await expect(header).toHaveCSS('background-color', 'rgb(200, 30, 90)');
      await expect(page.locator('body')).toHaveCSS('font-family', /DejaVu Sans Mono/);
      await page.getByTestId('theme').selectOption('default');
      await expect(header).toHaveCSS('background-color', compiledDefault);
    } finally {
      fs.rmSync(probe, { force: true });
    }
  });

  test('ADR-0018: labels are keys with fallback text', async ({ page }) => {
    await page.goto('/orders');
    await page.getByTestId('lang').selectOption('de');
    await expect(page.getByTestId('nav').getByRole('link').first()).toHaveText('Aufträge');
    await expect(page.getByTestId('page-title')).toHaveText('Offene Aufträge');
    await expect(page.getByTestId('filter-field').locator('option')).toHaveText(['Nummer', 'Kunde', 'Status']); // Status: fallback
    await expect(page.getByTestId('nav').getByRole('link').nth(1)).toHaveText('Customer List'); // no key -> fallback
  });

  test('ADR-0007: an entity with no UI override gets a computed default list', async ({ page }, ti) => {
    await page.goto('/customers');
    await expect(page.getByTestId('default-badge')).toBeVisible();
    await expect(page.getByTestId('row-count')).toHaveText('8 rows');
    if (!isPhone(ti)) await expect(page.getByTestId('grid').locator('th')).toHaveText([/Name/, /City/, /Vip/]);
  });
});
