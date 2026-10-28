import { expect, test } from '@playwright/test';
import { reset } from './helpers';

test.beforeEach(async ({ page }) => reset(page));

/** Q5: every class actually rendered by the compiled templates has a rule in the built CSS.
 * The only unstyled classes are the ones that come from metadata JSON. */
test('Q5: every rendered class exists in the built CSS, except metadata-only ones', async ({ page }) => {
  const missing = new Set<string>();
  let checked = 0;
  for (const url of ['/orders', '/draft-orders', '/customers', '/orders/1', '/orders/3', '/order-board']) {
    await page.goto(url);
    await page.waitForLoadState('networkidle');
    await page.getByTestId('field-number').or(page.getByTestId('pager')).or(page.getByTestId('unknown-template')).first().waitFor();
    // Trigger conditional UI: an error state and an open filter chip where possible.
    if (url === '/orders/1') {
      await page.getByTestId('field-number').fill('');
      await page.getByTestId('save').click();
    }
    const r = await page.evaluate(() => {
      const selectors: string[] = [];
      const walk = (rules: CSSRuleList) => {
        for (const rule of Array.from(rules)) {
          if (rule instanceof CSSStyleRule) selectors.push(rule.selectorText);
          if ('cssRules' in rule && (rule as CSSGroupingRule).cssRules) walk((rule as CSSGroupingRule).cssRules);
        }
      };
      for (const sheet of Array.from(document.styleSheets)) walk(sheet.cssRules);
      const all = selectors.join('\n');
      const classes = new Set<string>();
      document.querySelectorAll('[class]').forEach((el) => el.classList.forEach((c) => classes.add(c)));
      const notStyled = [...classes].filter(
        (c) => !c.startsWith('cdk-') && !c.startsWith('ng-') && !all.includes('.' + CSS.escape(c)),
      );
      return { count: classes.size, notStyled };
    });
    checked += r.count;
    r.notStyled.forEach((c) => missing.add(c));
  }
  console.log(`checked ${checked} class usages; unstyled: ${[...missing].join(', ')}`);
  expect(checked).toBeGreaterThan(100);
  expect([...missing].sort()).toEqual(['bg-fuchsia-200', 'text-fuchsia-900']);
});
