import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, inject, input, signal } from '@angular/core';
import { AbstractControl, FormControl, FormGroup, ReactiveFormsModule, ValidationErrors, ValidatorFn, Validators } from '@angular/forms';
import { Router } from '@angular/router';
import { compareDecimal, isDecimal } from '../core/decimal';
import { FieldError, FieldMeta, MetadataService, PageMeta } from '../core/metadata';
import { LookupControl, RefValue } from './lookup';

/** Decimal rules on strings: format by scale, min, max. Never converts to number. */
function decimalValidator(f: FieldMeta): ValidatorFn {
  return (c: AbstractControl): ValidationErrors | null => {
    const v = c.value === null || c.value === undefined ? '' : String(c.value).trim();
    if (v === '') return null;
    if (!isDecimal(v, f.scale ?? 2)) return { decimal: { scale: f.scale ?? 2 } };
    if (f.min !== undefined && compareDecimal(v, String(f.min)) < 0) return { min: { min: f.min } };
    if (f.max !== undefined && compareDecimal(v, String(f.max)) > 0) return { max: { max: f.max } };
    return null;
  };
}
const integerValidator: ValidatorFn = (c) => (c.value === null || c.value === '' || Number.isInteger(c.value) ? null : { integer: true });

/** Field rules from metadata -> Angular validators (run in the browser). */
export function validatorsFor(f: FieldMeta): ValidatorFn[] {
  const v: ValidatorFn[] = [];
  if (f.required) v.push(Validators.required);
  if (f.minLength !== undefined) v.push(Validators.minLength(f.minLength));
  if (f.maxLength !== undefined) v.push(Validators.maxLength(f.maxLength));
  if (f.type === 'int') {
    v.push(integerValidator);
    if (f.min !== undefined) v.push(Validators.min(Number(f.min)));
    if (f.max !== undefined) v.push(Validators.max(Number(f.max)));
  }
  if (f.type === 'decimal') v.push(decimalValidator(f));
  return v;
}

const INPUT_CLASS =
  'w-full rounded border border-line bg-surface px-3 py-2 text-ink focus:border-primary-500 focus:outline-none focus:ring-2 focus:ring-primary-100 aria-[invalid=true]:border-danger';

@Component({
  selector: 'karu-form-template',
  imports: [ReactiveFormsModule, LookupControl],
  template: `
    @let p = page();
    @let fg = form();
    <h1 class="text-xl font-semibold md:text-2xl" data-testid="page-title">{{ p.title.text }}</h1>

    @if (formErrors().length) {
      <ul role="alert" data-testid="form-errors" class="mt-3 rounded-card border border-danger bg-danger-soft p-3 text-sm text-danger">
        @for (e of formErrors(); track $index) {
          <li>{{ e }}</li>
        }
      </ul>
    }

    <form [formGroup]="fg" (ngSubmit)="save()" novalidate class="mt-4 flex flex-col gap-4">
      <div class="grid grid-cols-1 gap-4 rounded-card border border-line bg-surface p-4 md:grid-cols-2">
        @for (f of p.fields ?? []; track f.field) {
          @let c = fg.controls[f.field];
          <div class="flex flex-col gap-1">
            @if (f.type === 'bool') {
              <label class="flex items-center gap-2 pt-6">
                <input type="checkbox" [id]="'f-' + f.field" [formControlName]="f.field" [attr.data-testid]="'field-' + f.field" class="size-4 accent-primary-600" />
                <span class="text-sm font-medium">{{ f.label.text }}</span>
              </label>
            } @else {
              <label [for]="'f-' + f.field" class="text-sm font-medium">
                {{ f.label.text }}
                @if (f.required) {
                  <span class="text-danger" aria-hidden="true">*</span>
                }
              </label>
              @switch (f.type) {
                @case ('enum') {
                  <select [id]="'f-' + f.field" [formControlName]="f.field" [attr.data-testid]="'field-' + f.field" [attr.aria-invalid]="c.invalid && (c.touched || submitted())" [class]="inputClass">
                    @if (!f.required) {
                      <option value=""></option>
                    }
                    @for (o of f.values ?? []; track o.value) {
                      <option [value]="o.value">{{ o.label.text }}</option>
                    }
                  </select>
                }
                @case ('date') {
                  <input type="date" [id]="'f-' + f.field" [formControlName]="f.field" [attr.data-testid]="'field-' + f.field" [attr.aria-invalid]="c.invalid && (c.touched || submitted())" [class]="inputClass" />
                }
                @case ('int') {
                  <input type="number" step="1" inputmode="numeric" [id]="'f-' + f.field" [formControlName]="f.field" [attr.data-testid]="'field-' + f.field" [attr.aria-invalid]="c.invalid && (c.touched || submitted())" [class]="inputClass + ' tabular-nums'" />
                }
                @case ('decimal') {
                  <input type="text" inputmode="decimal" [id]="'f-' + f.field" [formControlName]="f.field" [attr.data-testid]="'field-' + f.field" [attr.aria-invalid]="c.invalid && (c.touched || submitted())" [class]="inputClass + ' text-right tabular-nums'" />
                }
                @case ('ref') {
                  <karu-lookup [field]="f" [control]="$any(c)" [inputId]="'f-' + f.field" [invalid]="c.invalid && (c.touched || submitted())" [inputClass]="inputClass" />
                }
                @default {
                  <input type="text" [id]="'f-' + f.field" [formControlName]="f.field" [attr.data-testid]="'field-' + f.field" [attr.aria-invalid]="c.invalid && (c.touched || submitted())" [class]="inputClass" />
                }
              }
            }
            @if (c.invalid && (c.touched || submitted())) {
              <p class="text-xs text-danger" [attr.data-testid]="'error-' + f.field" role="alert">{{ message(f, c.errors) }}</p>
            }
          </div>
        }
      </div>

      <div class="flex flex-wrap gap-2" data-testid="form-actions">
        <button type="submit" data-testid="save" class="rounded bg-primary-600 px-4 py-2 font-medium text-on-primary hover:bg-primary-700">Save</button>
        <button type="button" data-testid="cancel" class="rounded border border-primary-600 px-4 py-2 font-medium text-primary-700 hover:bg-primary-50" (click)="back()">Cancel</button>
      </div>
    </form>
  `,
})
export class FormTemplate {
  private http = inject(HttpClient);
  private router = inject(Router);
  private md = inject(MetadataService);

  readonly page = input.required<PageMeta>();

  protected submitted = signal(false);
  protected formErrors = signal<string[]>([]);
  protected readonly inputClass = INPUT_CLASS;

  /** Built once from the page: route reuse is off for different pages, and the page input is fixed per instance. */
  protected form = (() => {
    let built: FormGroup<Record<string, AbstractControl>> | null = null;
    return () => (built ??= this.build());
  })();

  private build() {
    const controls: Record<string, AbstractControl> = {};
    for (const f of this.page().fields ?? []) {
      const initial = f.type === 'bool' ? false : f.type === 'int' || f.type === 'ref' ? null : '';
      controls[f.field] = new FormControl(initial, validatorsFor(f));
    }
    const fg = new FormGroup(controls);
    fg.valueChanges.subscribe(() => this.formErrors.set([]));
    return fg;
  }

  protected message(f: FieldMeta, e: ValidationErrors | null): string {
    if (!e) return '';
    const label = f.label.text;
    if (e['server']) return e['server'];
    if (e['required']) return `${label} is required.`;
    if (e['maxlength']) return `${label} must be at most ${e['maxlength'].requiredLength} characters.`;
    if (e['minlength']) return `${label} must be at least ${e['minlength'].requiredLength} characters.`;
    if (e['integer']) return `${label} must be a whole number.`;
    if (e['decimal']) return `${label} must be a number with at most ${e['decimal'].scale} decimal places.`;
    if (e['min']) return `${label} must be at least ${e['min'].min}.`;
    if (e['max']) return `${label} must be at most ${e['max'].max}.`;
    return `${label} is invalid.`;
  }

  /** Server errors[{field, message}] -> the field's control, or the top of the form when field is null. */
  private applyServerErrors(errors: FieldError[]) {
    const fg = this.form();
    const top: string[] = [];
    for (const e of errors) {
      const c = e.field ? fg.controls[e.field] : undefined;
      if (c) {
        c.setErrors({ ...(c.errors ?? {}), server: e.message });
        c.markAsTouched();
        // The server error goes away as soon as the user edits that field.
        const sub = c.valueChanges.subscribe(() => {
          sub.unsubscribe();
          if (c.errors?.['server']) {
            const { server: _s, ...rest } = c.errors;
            c.setErrors(Object.keys(rest).length ? rest : null);
          }
        });
      } else top.push(e.message);
    }
    this.formErrors.set(top);
  }

  protected save() {
    const fg = this.form();
    this.submitted.set(true);
    this.formErrors.set([]);
    if (fg.invalid) {
      fg.markAllAsTouched();
      return;
    }
    this.http.post(this.page().dataEndpoint, this.payload(fg)).subscribe({
      next: () => this.back(),
      error: (e: HttpErrorResponse) => this.applyServerErrors(e.error?.errors ?? [{ field: null, message: e.message }]),
    });
  }

  /** Empty optional values are omitted; decimals stay strings; a reference posts its id. */
  private payload(fg: FormGroup<Record<string, AbstractControl>>) {
    const out: Record<string, unknown> = {};
    for (const f of this.page().fields ?? []) {
      const v = fg.controls[f.field].value;
      if (v === null || v === '' || v === undefined) continue;
      out[f.field] = f.type === 'decimal' ? String(v).trim() : f.type === 'ref' ? (v as RefValue).id : v;
    }
    return out;
  }

  protected back() {
    const list = this.md.meta()?.pages.find((p) => p.template === 'list' && p.entity === this.page().entity);
    this.router.navigateByUrl('/' + (list?.route ?? this.md.meta()?.startRoute ?? ''));
  }
}
