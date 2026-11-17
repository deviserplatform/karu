// Shell navigation for the e2e suites (add-backoffice-shell, D4/D5). The renderer shows one group's links at a time:
// a group is chosen on the activity bar, and on a phone the panel is an overlay that closes after every navigation.
// These helpers only open what a test needs; they never navigate by URL and never make hidden links.
import { Locator, Page, expect } from '@playwright/test';

/** The activity button of a group, found by its metadata label (its accessible name). */
export const activityGroup = (page: Page, label: string): Locator =>
  page.getByTestId('activity-bar').getByTestId('activity-group').filter({ has: page.getByTestId('nav-group').filter({ hasText: new RegExp(`^${escapeRegExp(label)}$`) }) });

/** The activity button of the currently selected group. */
export const selectedGroup = (page: Page): Locator => page.getByTestId('activity-group').and(page.locator('[aria-pressed="true"]'));

/** The page links of the sidebar (the selected group's only). Needs an open panel to be visible. */
export const sidebarLinks = (page: Page): Locator => page.getByTestId('nav').getByRole('link');

function escapeRegExp(s: string): string {
  return s.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
}

/**
 * Opens the panel of `label` (default: the selected group): selects the group when another one is selected, opens a
 * collapsed or closed panel, and leaves an open one alone. Afterwards the sidebar's links are visible.
 */
export async function openGroup(page: Page, label?: string): Promise<void> {
  const button = label === undefined ? selectedGroup(page) : activityGroup(page, label);
  await expect(button).toHaveCount(1);
  if ((await button.getAttribute('aria-expanded')) !== 'true') {
    // An open phone overlay makes the activity bar inert: dismiss it first, as a user would.
    await closePanel(page);
    await button.click();
  }
  await expect(button).toHaveAttribute('aria-expanded', 'true');
  await expect(page.getByTestId('sidebar-panel')).toBeVisible();
}

/** Dismisses an open phone overlay with Escape (the activity bar and the page are inert while it is open). No-op otherwise. */
export async function closePanel(page: Page): Promise<void> {
  const backdrop = page.getByTestId('sidebar-backdrop');
  if ((await backdrop.count()) === 0) return;
  await page.keyboard.press('Escape');
  await expect(backdrop).toHaveCount(0);
}

/** The sidebar link `name` of `group` (default: the selected group), with that group's panel opened first. */
export async function navLink(page: Page, name: string, group?: string): Promise<Locator> {
  await openGroup(page, group);
  return page.getByTestId('nav').getByRole('link', { name, exact: true });
}

/** Opens `group`'s panel and clicks its link `name`. */
export async function clickNav(page: Page, name: string, group?: string): Promise<void> {
  await (await navLink(page, name, group)).click();
}
