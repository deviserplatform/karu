import { expect, type Page } from '@playwright/test';
import { mockApi, mockDecisions, mockPending, order, pendingItem, product, test, withActions } from './fixtures';

type Caller = 'confirmation' | 'command' | 'approval';
async function openCaller(page: Page, caller: Caller) {
  if (caller === 'approval') {
    await mockApi(page, [product(7, 'Approval TV')], { approvals: true });
    await mockPending(page, [pendingItem(12, 7, 'Approval TV')]);
    const decisions = await mockDecisions(page);
    await page.goto('/approvals');
    return { trigger: page.locator('[data-testid="decision-Approved"]:visible'), dialog: 'input-dialog', cancel: 'input-cancel', writes: () => decisions.posts.length };
  }
  const mock = caller === 'confirmation'
    ? await mockApi(page, [withActions({ ...product(7, 'Active TV'), status: 'Active' }, ['update', 'DiscontinueProduct'])], { lifecycle: true })
    : await mockApi(page, [], { orders: true, orderRecords: [order(1, 'Draft')] });
  await page.goto(caller === 'confirmation' ? '/catalogue/product/7' : '/orders/order');
  return {
    trigger: page.locator(`[data-testid="record-action-${caller === 'confirmation' ? 'DiscontinueProduct' : 'CancelOrder'}"]:visible`),
    dialog: caller === 'confirmation' ? 'confirm-dialog' : 'input-dialog',
    cancel: caller === 'confirmation' ? 'confirm-cancel' : 'input-cancel',
    writes: () => mock.commands.length,
  };
}

for (const caller of ['confirmation', 'command', 'approval'] as const) {
  test(`${caller}: Escape and Cancel restore the invoker on repeated opening without writes`, async ({ page }) => {
    const ui = await openCaller(page, caller);
    for (const dismissal of ['Escape', 'Cancel', 'Escape', 'Cancel']) {
      await ui.trigger.focus();
      await ui.trigger.press('Enter');
      await expect(page.getByTestId(ui.dialog)).toBeVisible();
      if (dismissal === 'Escape') await page.keyboard.press('Escape');
      else await page.getByTestId(ui.cancel).click();
      await expect(page.getByTestId(ui.dialog)).toHaveCount(0);
      await expect(ui.trigger).toBeFocused();
      expect(ui.writes()).toBe(0);
    }
  });
}

for (const unavailable of ['removed', 'disabled', 'inert'] as const) {
  test(`dialog teardown tolerates a ${unavailable} invoker`, async ({ page }) => {
    const errors: string[] = [];
    page.on('pageerror', e => errors.push(e.message));
    const ui = await openCaller(page, 'confirmation');
    await ui.trigger.click();
    await expect(page.getByTestId(ui.dialog)).toBeVisible();
    await ui.trigger.evaluate((el, state) => {
      document.documentElement.dataset['unavailableFocusCalls'] = '0';
      (el as HTMLElement).focus = () => {
        document.documentElement.dataset['unavailableFocusCalls'] = String(Number(document.documentElement.dataset['unavailableFocusCalls']) + 1);
      };
      if (state === 'removed') el.remove();
      else if (state === 'disabled') (el as HTMLButtonElement).disabled = true;
      else el.setAttribute('inert', '');
    }, unavailable);
    await page.keyboard.press('Escape');
    await expect(page.getByTestId(ui.dialog)).toHaveCount(0);
    await expect(page.locator('html')).toHaveAttribute('data-unavailable-focus-calls', '0');
    expect(errors).toEqual([]);
    expect(ui.writes()).toBe(0);
    await page.getByTestId('theme-toggle').click();
    await expect(page.getByTestId('theme-options')).toBeVisible();
  });
}

test('teardown does not steal meaningful focus moved elsewhere after native close', async ({ page }) => {
  const ui = await openCaller(page, 'confirmation');
  await ui.trigger.click();
  await expect(page.getByTestId(ui.dialog)).toBeVisible();
  await page.getByTestId(ui.dialog).evaluate(el => (el as HTMLDialogElement).close());
  const elsewhere = page.getByTestId('theme-toggle');
  await elsewhere.focus();
  await page.getByTestId(ui.cancel).evaluate(el => (el as HTMLButtonElement).click());
  await expect(page.getByTestId(ui.dialog)).toHaveCount(0);
  await expect(elsewhere).toBeFocused();
  expect(ui.writes()).toBe(0);
});
