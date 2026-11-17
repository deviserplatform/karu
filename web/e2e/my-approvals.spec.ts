// Mock-only cases for the My approvals page (web-renderer: My approvals page, Record links on My approvals).
import { expect } from '@playwright/test';
import type { Page } from '@playwright/test';
import { BRANDS, PRODUCT_APPROVAL, approvalRequests, mockApi, mockPending, pendingItem, product, test } from './fixtures';
import { clickNav, navLink } from './navigation-helpers';

type TI = { project: { name: string } };
const isPhone = (ti: TI) => ti.project.name === 'phone';
const tv55 = () => product(7, '55" OLED TV', '1299.00', 'TV-55-OLED', BRANDS[0]);
/** The item rows: cards below `md`, table rows from `md`. */
const rows = (page: Page, ti: TI) => (isPhone(ti) ? page.getByTestId('approval-card') : page.getByTestId('approval-row'));
const unauthenticated = { status: 401, json: { errors: [{ field: null, code: 'unauthenticated', message: 'Sign in to use this application.' }] } };
const failed = { status: 500, json: { errors: [{ field: null, code: 'approvalFailed', message: 'Approval work failed; nothing was committed.' }] } };

test.describe('my approvals', () => {
  test('metadata without approvals: no approvals request and no Approvals group', async ({ page }) => {
    const seen = approvalRequests(page);
    await mockApi(page, [tv55()]);
    await page.goto('/catalogue/product');
    await expect(page.getByTestId('page-title')).toHaveText('Products');
    await expect(page.getByTestId('nav-group')).toHaveText(['Catalogue']);
    await expect(page.getByTestId('nav').getByRole('link', { name: 'My approvals', exact: true })).toHaveCount(0);
    await page.goto('/catalogue/product/7');
    await expect(page.getByTestId('field-sku')).toHaveValue('TV-55-OLED');
    expect(seen).toEqual([]);
  });

  test('pending items: display text, approval and step labels, total, current nav item', async ({ page }, ti) => {
    await mockApi(page, [tv55()], { approvals: true });
    const pending = await mockPending(page, [pendingItem(12, 7, '55" OLED TV')]);
    await page.goto('/catalogue/product');
    await expect(page.getByTestId('nav-group')).toHaveText(['Catalogue', 'Approvals']);
    await clickNav(page, 'My approvals', 'Approvals');
    await expect(page).toHaveURL(/\/approvals$/);
    await expect(page.getByTestId('page-title')).toHaveText('My approvals');
    await expect(page.getByTestId('approvals-total')).toHaveText('1 waiting');
    await expect(rows(page, ti)).toHaveCount(1);
    const row = rows(page, ti).first();
    await expect(row.getByTestId('approval-record-link')).toHaveText('55" OLED TV');
    await expect(row.locator('[data-col="definition"]')).toContainText('Product approval');
    await expect(row.locator('[data-col="stepName"]')).toContainText('Manager review');
    await expect(row.locator('[data-col="requestedAt"]')).toContainText('2026');
    await expect(await navLink(page, 'My approvals', 'Approvals')).toHaveAttribute('aria-current', 'page');
    await expect(await navLink(page, 'Products', 'Catalogue')).not.toHaveAttribute('aria-current', 'page');
    expect(pending.requests).toHaveLength(1);
    expect(pending.requests[0].searchParams.get('page')).toBe('1');
    expect(pending.requests[0].searchParams.get('size')).toBe('25');
    if (isPhone(ti)) await expect(page.getByTestId('approval-row')).toBeHidden();
    else await expect(page.getByTestId('approval-card')).toBeHidden();
  });

  test('nothing waiting', async ({ page }, ti) => {
    await mockApi(page, [], { approvals: true });
    await mockPending(page, []);
    await page.goto('/approvals');
    await expect(page.getByTestId('approvals-empty')).toHaveText('No approvals are waiting for you.');
    await expect(page.getByTestId('approvals-total')).toHaveText('0 waiting');
    await expect(rows(page, ti)).toHaveCount(0);
    await expect(page.getByTestId('approvals-next')).toBeDisabled();
    await expect(page.getByTestId('approvals-prev')).toBeDisabled();
  });

  test('next page requests page=2&size=25', async ({ page }, ti) => {
    await mockApi(page, [], { approvals: true });
    const items = Array.from({ length: 30 }, (_, i) => pendingItem(i + 1, i + 1, `Product ${i + 1}`));
    const pending = await mockPending(page, items);
    await page.goto('/approvals');
    await expect(page.getByTestId('approvals-total')).toHaveText('30 waiting');
    await expect(rows(page, ti)).toHaveCount(25);
    await expect(page.getByTestId('approvals-pager-status')).toHaveText('Approvals 1–25 of 30');
    await page.getByTestId('approvals-next').click();
    await expect(rows(page, ti)).toHaveCount(5);
    await expect(rows(page, ti).first().getByTestId('approval-record-link')).toHaveText('Product 26');
    await expect(page.getByTestId('approvals-pager-status')).toHaveText('Approvals 26–30 of 30');
    await expect(page.getByTestId('approvals-next')).toBeDisabled();
    const second = pending.requests[pending.requests.length - 1];
    expect(second.search).toBe('?page=2&size=25');
    await page.getByTestId('approvals-prev').click();
    await expect(rows(page, ti)).toHaveCount(25);
    expect(pending.requests[pending.requests.length - 1].search).toBe('?page=1&size=25');
  });

  test('open the record', async ({ page }, ti) => {
    await mockApi(page, [tv55()], { approvals: true });
    await mockPending(page, [pendingItem(12, 7, '55" OLED TV')]);
    await page.goto('/approvals');
    const link = rows(page, ti).first().getByTestId('approval-record-link');
    await expect(link).toHaveAttribute('href', '/catalogue/product/7');
    await link.click();
    await expect(page).toHaveURL(/\/catalogue\/product\/7$/);
    await expect(page.getByTestId('field-sku')).toHaveValue('TV-55-OLED');
  });

  test('unknown definition and a definition without a detail page show raw names and no link', async ({ page }, ti) => {
    const unreadable = { ...PRODUCT_APPROVAL, name: 'Catalogue.NoDetail', detailPage: undefined };
    await mockApi(page, [tv55()], { approvals: true, approvalDefinitions: [PRODUCT_APPROVAL, unreadable] });
    await mockPending(page, [
      pendingItem(12, 7, '55" OLED TV'),
      pendingItem(13, 9, 'Retired item', { definition: 'Catalogue.OldReview', stepName: 'LegacyCheck' }),
      pendingItem(14, 10, 'Hidden product', { definition: 'Catalogue.NoDetail' }),
    ]);
    await page.goto('/approvals');
    await expect(rows(page, ti)).toHaveCount(3);
    const [known, old, hidden] = [rows(page, ti).nth(0), rows(page, ti).nth(1), rows(page, ti).nth(2)];
    await expect(known.getByTestId('approval-record-link')).toHaveCount(1);
    await expect(old.getByTestId('approval-record-link')).toHaveCount(0);
    await expect(old.locator('[data-col="record"]')).toContainText('Retired item');
    await expect(old.locator('[data-col="definition"]')).toContainText('Catalogue.OldReview');
    await expect(old.locator('[data-col="stepName"]')).toContainText('LegacyCheck');
    await expect(hidden.getByTestId('approval-record-link')).toHaveCount(0);
    await expect(hidden.locator('[data-col="record"]')).toContainText('Hidden product');
    await expect(hidden.locator('[data-col="definition"]')).toContainText('Product approval');
  });

  for (const [name, failure, message] of [
    ['401', unauthenticated, 'Sign in to use this application.'],
    ['500', failed, 'Approval work failed; nothing was committed.'],
  ] as const) {
    test(`a ${name} from the pending endpoint shows its message`, async ({ page }, ti) => {
      await mockApi(page, [], { approvals: true });
      const pending = await mockPending(page, [pendingItem(12, 7, '55" OLED TV')]);
      pending.failures.push(failure);
      await page.goto('/approvals');
      await expect(page.getByTestId('approvals-errors')).toHaveText(message);
      await expect(page.getByTestId('page-title')).toHaveText('My approvals');
      await expect(rows(page, ti)).toHaveCount(0);
      await expect(page.getByTestId('approvals-empty')).toHaveCount(0);
    });
  }

  test('phone layout has no horizontal scroll', async ({ page }, ti) => {
    test.skip(!isPhone(ti), 'phone viewport only');
    await mockApi(page, [], { approvals: true });
    await mockPending(page, [
      pendingItem(12, 7, 'A very long product display text that must wrap inside its card instead of overflowing the page'),
      pendingItem(13, 8, 'Supercalifragilisticexpialidocious-UnbrokenProductDisplayTextWithoutAnySpaces'),
    ]);
    await page.goto('/approvals');
    await expect(page.getByTestId('approval-card')).toHaveCount(2);
    const { scroll, client } = await page.evaluate(() => ({ scroll: document.documentElement.scrollWidth, client: document.documentElement.clientWidth }));
    expect(scroll).toBeLessThanOrEqual(client);
  });
});
