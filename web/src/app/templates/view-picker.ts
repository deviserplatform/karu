import { Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ViewMeta } from '../core/metadata';

const LINK_CLASS = 'rounded-full border px-3 py-1 text-sm whitespace-nowrap focus-visible:outline-2 focus-visible:outline-primary-500';
const CURRENT_CLASS = 'border-primary-600 bg-primary-100 font-semibold text-primary-700';
const OTHER_CLASS = 'border-line bg-surface hover:bg-primary-50';

/**
 * View picker of a list page (design D10): `All` first, then each view by label. Picking navigates to the page's route
 * with `?view=<View>` (`All` drops it); the list reads the view from the address. The shown view carries
 * `aria-current="page"`; a name the page does not declare marks nothing.
 */
@Component({
  selector: 'karu-view-picker',
  imports: [RouterLink],
  template: `
    <nav aria-label="Views" data-testid="view-picker" class="mt-3 flex flex-wrap gap-2">
      <a
        data-testid="view-all"
        [routerLink]="link()"
        [attr.aria-current]="current() === '' ? 'page' : null"
        [class]="linkClass + ' ' + (current() === '' ? currentClass : otherClass)"
        >All</a
      >
      @for (v of views(); track v.name) {
        <a
          [attr.data-testid]="'view-' + v.name"
          [routerLink]="link()"
          [queryParams]="{ view: v.name }"
          [attr.aria-current]="current() === v.name ? 'page' : null"
          [class]="linkClass + ' ' + (current() === v.name ? currentClass : otherClass)"
          >{{ v.label.text }}</a
        >
      }
    </nav>
  `,
})
export class ViewPicker {
  readonly views = input.required<ViewMeta[]>();
  /** The list page's route, e.g. `catalogue/product`. */
  readonly route = input.required<string>();
  /** The view named in the address; empty or absent means `All`. */
  readonly view = input<string | null | undefined>();

  protected readonly linkClass = LINK_CLASS;
  protected readonly currentClass = CURRENT_CLASS;
  protected readonly otherClass = OTHER_CLASS;
  protected link = computed(() => '/' + this.route());
  /** '' for All, the view name when declared, null for an unknown name (nothing marked). */
  protected current = computed(() => {
    const v = this.view();
    if (!v) return '';
    return this.views().some((x) => x.name === v) ? v : null;
  });
}
