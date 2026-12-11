import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, ElementRef, effect, inject, input, signal } from '@angular/core';
import { FormControl } from '@angular/forms';
import { Subject, debounceTime, merge, switchMap } from 'rxjs';
import { FieldMeta } from '../core/metadata';

/** A chosen reference: the form holds this, the create request posts `id`. */
export interface RefValue {
  id: number | string;
  display: string;
}
interface LookupResult {
  items: RefValue[];
  total: number;
}

const DEBOUNCE_MS = 250;
const SIZE = 10;

/**
 * Reference lookup (design D8): a text input that searches `GET {lookup}?q=&size=10` as the user types
 * (debounced) and offers the matches in a listbox. Mouse click or Enter picks one; the control value is
 * `{ id, display }` or null. Typed text that was not picked never becomes the value.
 */
@Component({
  selector: 'karu-lookup',
  host: { class: 'relative block', '(focusout)': 'onFocusOut($event)' },
  template: `
    <input
      type="text"
      role="combobox"
      autocomplete="off"
      aria-autocomplete="list"
      [id]="inputId()"
      [attr.aria-expanded]="open()"
      [attr.aria-controls]="inputId() + '-list'"
      [attr.aria-invalid]="invalid()"
      [attr.data-testid]="'field-' + field().field"
      [value]="text()"
      [disabled]="disabled()"
      (input)="onInput($any($event.target).value)"
      (focus)="query(text())"
      (keydown.enter)="onEnter($event)"
      (keydown.escape)="open.set(false)"
      [class]="inputClass()"
    />
    @if (open() && options().length) {
      <ul role="listbox" [id]="inputId() + '-list'" [attr.data-testid]="'options-' + field().field" class="lookup-options absolute z-10 mt-1 max-h-56 w-full overflow-auto">
        @for (o of options(); track o.id) {
          <li role="option" tabindex="-1" [attr.aria-selected]="isSelected(o)" class="lookup-option" (click)="pick(o)" (keydown.enter)="$event.preventDefault(); pick(o)">{{ o.display }}</li>
        }
      </ul>
    }
  `,
})
export class LookupControl {
  private http = inject(HttpClient);
  private el = inject<ElementRef<HTMLElement>>(ElementRef);

  readonly field = input.required<FieldMeta>();
  readonly control = input.required<FormControl<RefValue | null>>();
  readonly inputId = input.required<string>();
  readonly invalid = input(false);
  /** Native input classes; callers may still supply their own layout/semantic class string. */
  readonly inputClass = input('input');

  protected open = signal(false);
  protected options = signal<RefValue[]>([]);
  /** Text typed since the last pick; null shows the chosen display text. */
  protected typed = signal<string | null>(null);
  protected text = () => this.typed() ?? this.control().value?.display ?? '';

  private queries = new Subject<string>();

  /** The control's disabled state as a signal. `setEditable` disables controls without events and then emits a status
   * event on the form, so the form's status changes are followed too; reading `control().disabled` in the template
   * alone would not re-render this view when a command makes the record read-only (zoneless change detection). */
  protected disabled = signal(false);

  constructor() {
    effect((onCleanup) => {
      const c = this.control();
      this.disabled.set(c.disabled);
      const s = merge(c.statusChanges, c.root.statusChanges).subscribe(() => this.disabled.set(c.disabled));
      onCleanup(() => s.unsubscribe());
    });
    const sub = this.queries
      .pipe(
        debounceTime(DEBOUNCE_MS),
        switchMap((q) => this.http.get<LookupResult>(this.field().lookup!, { params: { q, size: SIZE } })),
      )
      .subscribe({
        next: (r) => {
          this.options.set(r.items ?? []);
          this.open.set(true);
        },
        error: () => this.options.set([]),
      });
    inject(DestroyRef).onDestroy(() => sub.unsubscribe());
  }

  protected query(q: string) {
    this.queries.next(q.trim());
  }

  protected onInput(q: string) {
    this.typed.set(q);
    // Editing the text drops the previous choice: the value is only what was picked.
    if (this.control().value !== null) {
      this.control().setValue(null);
      this.control().markAsDirty();
    }
    this.query(q);
  }

  /** Enter picks the first offered option and never submits the form while the list is open. */
  protected onEnter(ev: Event) {
    if (!this.open() || !this.options().length) return;
    ev.preventDefault();
    this.pick(this.options()[0]);
  }

  protected isSelected = (o: RefValue) => {
    const cur = this.control().value?.id;
    return cur !== undefined && cur !== null && String(o.id) === String(cur);
  };

  protected pick(o: RefValue) {
    this.control().setValue({ id: o.id, display: o.display });
    this.control().markAsDirty();
    this.typed.set(null);
    this.open.set(false);
  }

  protected onFocusOut(ev: FocusEvent) {
    if (this.el.nativeElement.contains(ev.relatedTarget as Node | null)) return;
    this.open.set(false);
    this.control().markAsTouched();
    // Unpicked text does not stay in the box: it shows the chosen display text (or nothing).
    this.typed.set(null);
  }
}
