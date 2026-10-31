import { ChangeDetectorRef, Component, DestroyRef, computed, inject, input, linkedSignal, output, signal } from '@angular/core';
import { FormControl } from '@angular/forms';
import { Subscription } from 'rxjs';
import { FilterMeta, FilterOp } from '../core/metadata';
import { LookupControl, RefValue } from './lookup';

/** One applied user filter: sent as `f=<field>:<op>:<value>`, shown as a chip `<label> <op> <display>`. */
export interface ActiveFilter {
  field: string;
  op: FilterOp;
  /** The value sent: text read by the field's type; a reference sends its id, `isNull` sends true or false. */
  value: string;
  /** The value shown on the chip: the enum label or the reference's display text. */
  display: string;
}

/** The `f` parameter value of a filter (data-api: User filter parameters). */
export const filterParam = (f: ActiveFilter) => `${f.field}:${f.op}:${f.value}`;

const CONTROL_CLASS =
  'mt-1 w-full rounded border border-line bg-surface px-2 py-1.5 text-sm text-ink focus:border-primary-500 focus:outline-none focus:ring-2 focus:ring-primary-100';

/**
 * User filter bar of a list page (design D10): only the page's `filters`, each field's `ops`, a value control by type
 * (a lookup for a reference, a select for an enum, bool and `isNull`), and the applied filters as removable chips.
 * The list owns the applied filters; the bar emits the new list on add and remove.
 */
@Component({
  selector: 'karu-filter-bar',
  imports: [LookupControl],
  template: `
    <form class="mt-4 flex flex-col gap-2 rounded-card border border-line bg-surface p-3 sm:flex-row sm:flex-wrap sm:items-end" data-testid="filter-bar" (submit)="$event.preventDefault(); add()">
      <label class="flex min-w-0 flex-col text-xs text-muted">
        Field
        <select data-testid="filter-field" [class]="controlClass" (change)="pickField($any($event.target).value)">
          @for (f of filters(); track f.field) {
            <option [value]="f.field" [selected]="f.field === field()?.field">{{ f.label.text }}</option>
          }
        </select>
      </label>
      <label class="flex min-w-0 flex-col text-xs text-muted">
        Operator
        <select data-testid="filter-op" [class]="controlClass" (change)="pickOp($any($event.target).value)">
          @for (o of field()?.ops ?? []; track o) {
            <option [value]="o" [selected]="o === op()">{{ o }}</option>
          }
        </select>
      </label>
      <div class="flex min-w-0 flex-col text-xs text-muted sm:flex-1">
        <label for="filter-value">Value</label>
        @let f = field();
        @if (f) {
          @switch (kind()) {
            @case ('lookup') {
              <karu-lookup class="mt-1" [field]="f" [control]="ref()" inputId="filter-value" [inputClass]="lookupClass" />
            }
            @case ('select') {
              <select id="filter-value" data-testid="filter-value" [class]="controlClass" (change)="value.set($any($event.target).value)">
                @for (o of choices(); track o.value) {
                  <option [value]="o.value" [selected]="o.value === value()">{{ o.text }}</option>
                }
              </select>
            }
            @default {
              <input
                id="filter-value"
                data-testid="filter-value"
                [type]="f.type === 'date' ? 'date' : f.type === 'datetime' ? 'datetime-local' : 'text'"
                [attr.inputmode]="f.type === 'int' ? 'numeric' : f.type === 'decimal' ? 'decimal' : null"
                [class]="controlClass"
                [value]="value()"
                (input)="value.set($any($event.target).value)"
              />
            }
          }
        }
      </div>
      <button type="submit" data-testid="filter-add" class="rounded bg-primary-600 px-3 py-1.5 text-sm font-medium text-on-primary hover:bg-primary-700 disabled:opacity-40" [disabled]="!draft()">Add filter</button>
    </form>
    @if (active().length) {
      <ul class="mt-2 flex flex-wrap gap-2" data-testid="filter-chips">
        @for (a of active(); track $index) {
          <li class="flex max-w-full items-center gap-1 rounded-full bg-primary-100 px-3 py-1 text-xs text-primary-700" data-testid="filter-chip">
            <span class="min-w-0 break-words">{{ chipText(a) }}</span>
            <button type="button" class="ml-1 font-bold" data-testid="filter-remove" [attr.aria-label]="'Remove filter ' + chipText(a)" (click)="remove($index)">×</button>
          </li>
        }
      </ul>
    }
  `,
})
export class FilterBar {
  private cdr = inject(ChangeDetectorRef);

  readonly filters = input.required<FilterMeta[]>();
  readonly active = input<ActiveFilter[]>([]);
  /** The applied filters after an add or a remove. */
  readonly activeChange = output<ActiveFilter[]>();

  protected readonly controlClass = CONTROL_CLASS;
  protected readonly lookupClass = CONTROL_CLASS.replace('mt-1 ', '');

  private fieldName = linkedSignal(() => this.filters()[0]?.field ?? '');
  protected field = computed(() => this.filters().find((f) => f.field === this.fieldName()));
  protected op = linkedSignal<FilterOp | undefined>(() => this.field()?.ops[0]);
  protected kind = computed<'lookup' | 'select' | 'text'>(() => {
    const f = this.field();
    if (this.op() === 'isNull' || f?.type === 'enum' || f?.type === 'bool') return 'select';
    return f?.type === 'ref' ? 'lookup' : 'text';
  });
  /** Options of a select value: `isNull` and bool take true/false, an enum its values. */
  protected choices = computed(() => {
    if (this.op() === 'isNull' || this.field()?.type === 'bool')
      return [{ value: 'true', text: 'true' }, { value: 'false', text: 'false' }];
    return (this.field()?.values ?? []).map((v) => ({ value: v.value, text: v.label.text }));
  });
  /** Text or select value; a select starts on its first option. */
  protected value = linkedSignal(() => (this.kind() === 'select' ? this.choices()[0]?.value ?? '' : ''));
  /**
   * The lookup's control. Clearing swaps in a fresh control: the new input refreshes the lookup's view, which a
   * programmatic setValue would not (zoneless, OnPush). Its value is mirrored into `refValue` for the same reason.
   */
  protected ref = signal(new FormControl<RefValue | null>(null));
  private refValue = signal<RefValue | null>(null);
  private refSub?: Subscription;

  /** The filter the form would add, or null while its value is missing. */
  protected draft = computed<ActiveFilter | null>(() => {
    const f = this.field();
    const op = this.op();
    if (!f || !op) return null;
    if (this.kind() === 'lookup') {
      const r = this.refValue();
      return r ? { field: f.field, op, value: String(r.id), display: r.display } : null;
    }
    let v = this.value().trim();
    if (v === '') return null;
    if (f.type === 'datetime' && op !== 'isNull') {
      const d = new Date(v);
      if (isNaN(d.getTime())) return null;
      v = d.toISOString();
    }
    const display = this.choices().find((c) => c.value === v)?.text ?? this.value().trim();
    return { field: f.field, op, value: v, display };
  });

  constructor() {
    this.clearRef();
    inject(DestroyRef).onDestroy(() => this.refSub?.unsubscribe());
  }

  private clearRef() {
    this.refSub?.unsubscribe();
    const c = new FormControl<RefValue | null>(null);
    this.refSub = c.valueChanges.subscribe((v) => {
      this.refValue.set(v);
      this.cdr.markForCheck();
    });
    this.ref.set(c);
    this.refValue.set(null);
  }

  protected pickField(name: string) {
    this.fieldName.set(name);
    this.clearRef();
  }

  protected pickOp(op: string) {
    this.op.set(op as FilterOp);
  }

  protected chipText(a: ActiveFilter) {
    const label = this.filters().find((f) => f.field === a.field)?.label.text ?? a.field;
    return `${label} ${a.op} ${a.display}`;
  }

  protected add() {
    const d = this.draft();
    if (!d) return;
    this.activeChange.emit([...this.active(), d]);
    if (this.kind() === 'text') this.value.set('');
    this.clearRef();
  }

  protected remove(i: number) {
    this.activeChange.emit(this.active().filter((_, j) => j !== i));
  }
}
