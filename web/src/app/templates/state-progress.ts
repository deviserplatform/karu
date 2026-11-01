import { Component, computed, input } from '@angular/core';
import { StateFieldMeta } from '../core/metadata';

/**
 * State progress (design D11): the state field's values in declaration order as an ordered list, the record's current
 * value marked `aria-current="step"`. Values before the current one are shown as done.
 */
@Component({
  selector: 'karu-state-progress',
  template: `
    <ol data-testid="state-progress" [attr.aria-label]="label()" [attr.data-field]="stateField().field" class="flex flex-wrap items-center gap-1 text-sm">
      @for (s of steps(); track s.value; let first = $first) {
        <li data-testid="state-step" [attr.data-value]="s.value" [attr.aria-current]="s.current ? 'step' : null" class="flex items-center gap-1">
          @if (!first) {
            <span aria-hidden="true" class="text-muted">›</span>
          }
          <span
            data-testid="state-step-label"
            [class]="
              'rounded-full border px-3 py-1 ' +
              (s.current ? 'border-primary-600 bg-primary-600 font-semibold text-on-primary' : s.done ? 'border-primary-500 bg-primary-50 text-primary-700' : 'border-line bg-surface text-muted')
            "
            >{{ s.label }}</span
          >
        </li>
      }
    </ol>
  `,
})
export class StateProgress {
  readonly stateField = input.required<StateFieldMeta>();
  /** The record's current state value; null or unknown marks no step. */
  readonly value = input<string | null>(null);
  /** Accessible name of the list, e.g. the field's label. */
  readonly label = input<string>('');

  protected steps = computed(() => {
    const v = this.value();
    const values = this.stateField().values;
    const at = values.findIndex((x) => x.value === v);
    return values.map((x, i) => ({ value: x.value, label: x.label.text, current: i === at, done: at >= 0 && i < at }));
  });
}
