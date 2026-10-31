import { HttpClient } from '@angular/common/http';
import { Component, ElementRef, inject, input, signal } from '@angular/core';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { FieldMeta, SessionService } from '../core/metadata';

interface Ref {
  id: number;
  display: string;
}

/** Reference lookup: type to search /api/lookups/<Entity>, pick one; value is {id, display}. */
@Component({
  selector: 'karu-lookup',
  imports: [ReactiveFormsModule],
  host: { class: 'relative block', '(focusout)': 'onFocusOut($event)' },
  template: `
    <input
      type="text"
      role="combobox"
      autocomplete="off"
      [id]="inputId()"
      [attr.aria-expanded]="open()"
      [attr.aria-controls]="inputId() + '-list'"
      [attr.aria-invalid]="control().invalid && control().touched"
      [attr.data-testid]="'field-' + field().field"
      [value]="text()"
      [disabled]="control().disabled"
      (input)="search($any($event.target).value)"
      (focus)="search(text())"
      (keydown.escape)="open.set(false)"
      class="w-full rounded border border-line bg-surface px-3 py-2 text-ink focus:border-primary-500 focus:outline-none focus:ring-2 focus:ring-primary-100"
    />
    @if (open() && options().length) {
      <ul role="listbox" [id]="inputId() + '-list'" class="absolute z-10 mt-1 max-h-56 w-full overflow-auto rounded border border-line bg-surface shadow-lg">
        @for (o of options(); track o.id) {
          <li role="option" tabindex="-1" [attr.aria-selected]="o.id === control().value?.id"
              class="cursor-pointer px-3 py-2 hover:bg-primary-50" (mousedown)="pick(o)">{{ o.display }}</li>
        }
      </ul>
    }
  `,
})
export class LookupControl {
  private http = inject(HttpClient);
  private el = inject(ElementRef<HTMLElement>);
  protected s = inject(SessionService);
  readonly field = input.required<FieldMeta>();
  readonly control = input.required<FormControl<Ref | null>>();
  readonly inputId = input.required<string>();
  protected open = signal(false);
  protected options = signal<Ref[]>([]);
  protected typed = signal<string | null>(null);
  protected text = () => this.typed() ?? this.control().value?.display ?? '';

  protected search(q: string) {
    this.typed.set(q);
    this.http.get<Ref[]>(this.field().ref!.lookup, { params: { q } }).subscribe((r) => {
      this.options.set(r);
      this.open.set(true);
    });
  }
  protected pick(o: Ref) {
    this.control().setValue(o);
    this.control().markAsDirty();
    this.typed.set(null);
    this.open.set(false);
  }
  protected onFocusOut(ev: FocusEvent) {
    if (this.el.nativeElement.contains(ev.relatedTarget as Node)) return;
    this.open.set(false);
    this.control().markAsTouched();
    // Typed text that was not picked: clear the reference if the box is empty.
    if (this.typed() === '') this.control().setValue(null);
    this.typed.set(null);
  }
}
