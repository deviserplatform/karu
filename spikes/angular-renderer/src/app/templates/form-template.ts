import { CdkTableModule } from '@angular/cdk/table';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, computed, effect, inject, input, signal } from '@angular/core';
import { AbstractControl, FormControl, FormGroup, ReactiveFormsModule, ValidationErrors, ValidatorFn, Validators } from '@angular/forms';
import { evaluate } from '../core/conditions';
import { compareDecimal, isDecimal } from '../core/decimal';
import { displayValue, isNumeric } from '../core/format';
import { FieldError, FieldMeta, PageMeta, SectionMeta, SessionService } from '../core/metadata';
import { LookupControl } from './lookup';

type Rec = Record<string, unknown> & { id: number; _actions?: string[] };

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
const integerValidator: ValidatorFn = (c) =>
  c.value === null || c.value === '' || Number.isInteger(c.value) ? null : { integer: true };

/** Field rules from metadata -> Angular validators (run in the browser). */
export function validatorsFor(f: FieldMeta): ValidatorFn[] {
  const v: ValidatorFn[] = [];
  if (f.required) v.push(Validators.required);
  if (f.minLength !== undefined) v.push(Validators.minLength(f.minLength));
  if (f.maxLength !== undefined) v.push(Validators.maxLength(f.maxLength));
  if (f.pattern) v.push(Validators.pattern(f.pattern));
  if (f.type === 'int') {
    v.push(integerValidator);
    if (f.min !== undefined) v.push(Validators.min(Number(f.min)));
    if (f.max !== undefined) v.push(Validators.max(Number(f.max)));
  }
  if (f.type === 'decimal') v.push(decimalValidator(f));
  return v;
}

@Component({
  selector: 'karu-form-template',
  imports: [ReactiveFormsModule, CdkTableModule, LookupControl],
  template: `
    @let p = page();
    <div class="flex flex-wrap items-baseline gap-2">
      <h1 class="text-xl font-semibold md:text-2xl" data-testid="page-title">{{ s.t(p.title) }}</h1>
      @if (record(); as r) {
        <span class="text-muted" data-testid="record-title">{{ r['number'] ?? r['name'] ?? r.id }}</span>
      }
      @if (p.isDefault) {
        <span class="rounded bg-primary-100 px-2 py-0.5 text-xs text-primary-700" data-testid="default-badge">default UI</span>
      }
    </div>

    @if (formErrors().length) {
      <ul role="alert" data-testid="form-errors" class="mt-3 rounded-card border border-danger bg-danger-soft p-3 text-sm text-danger">
        @for (e of formErrors(); track $index) {
          <li>{{ e }}</li>
        }
      </ul>
    }
    @if (saved()) {
      <p role="status" data-testid="saved" class="mt-3 rounded-card border border-primary-500 bg-primary-50 p-3 text-sm text-primary-700">Saved.</p>
    }

    @if (form(); as fg) {
      <form [formGroup]="fg" (ngSubmit)="save()" novalidate class="mt-4 flex flex-col gap-4">
        @for (sec of p.sections ?? []; track $index) {
          @if (visible(sec)) {
            <section class="rounded-card border border-line bg-surface p-4" [attr.data-testid]="'section-' + sec.title.text">
              <h2 class="mb-3 text-base font-semibold">{{ s.t(sec.title) }}</h2>

              @if (sec.fields) {
                <div class="grid grid-cols-1 gap-4 md:grid-cols-2">
                  @for (f of sec.fields; track f.field) {
                    @let c = fg.controls[f.field];
                    <div [class]="f.field === 'note' ? 'flex flex-col gap-1 md:col-span-2' : 'flex flex-col gap-1'">
                      @if (f.type === 'bool') {
                        <label class="flex items-center gap-2 pt-6">
                          <input type="checkbox" [id]="'f-' + f.field" [formControlName]="f.field" [attr.data-testid]="'field-' + f.field" class="size-4 accent-primary-600" />
                          <span class="text-sm font-medium">{{ s.t(f.label) }}</span>
                        </label>
                      } @else {
                        <label [for]="'f-' + f.field" class="text-sm font-medium">
                          {{ s.t(f.label) }}
                          @if (f.required) {
                            <span class="text-danger" aria-hidden="true">*</span>
                          }
                        </label>
                        @switch (f.type) {
                          @case ('enum') {
                            <select [id]="'f-' + f.field" [formControlName]="f.field" [attr.data-testid]="'field-' + f.field" [attr.aria-invalid]="c.invalid && (c.touched || submitted())" [class]="inputClass">
                              @for (o of f.values ?? []; track o.value) {
                                <option [value]="o.value">{{ s.t(o.label) }}</option>
                              }
                            </select>
                          }
                          @case ('ref') {
                            <karu-lookup [field]="f" [control]="$any(c)" [inputId]="'f-' + f.field" />
                          }
                          @case ('date') {
                            <input type="date" [id]="'f-' + f.field" [formControlName]="f.field" [attr.data-testid]="'field-' + f.field" [attr.aria-invalid]="c.invalid && (c.touched || submitted())" [class]="inputClass" />
                          }
                          @case ('int') {
                            <input type="number" step="1" inputmode="numeric" [id]="'f-' + f.field" [formControlName]="f.field" [attr.data-testid]="'field-' + f.field" [attr.aria-invalid]="c.invalid && (c.touched || submitted())" [class]="inputClass + ' tabular-nums'" />
                          }
                          @case ('decimal') {
                            @if (f.readOnly) {
                              <output [id]="'f-' + f.field" [attr.data-testid]="'field-' + f.field" class="rounded border border-line bg-canvas px-3 py-2 text-right tabular-nums">{{ show(f, c.value) }}</output>
                            } @else {
                              <input type="text" inputmode="decimal" [id]="'f-' + f.field" [formControlName]="f.field" [attr.data-testid]="'field-' + f.field" [attr.aria-invalid]="c.invalid && (c.touched || submitted())" [class]="inputClass + ' text-right tabular-nums'" />
                            }
                          }
                          @default {
                            @if (f.field === 'note') {
                              <textarea rows="3" [id]="'f-' + f.field" [formControlName]="f.field" [attr.data-testid]="'field-' + f.field" [attr.aria-invalid]="c.invalid && (c.touched || submitted())" [class]="inputClass"></textarea>
                            } @else {
                              <input type="text" [id]="'f-' + f.field" [formControlName]="f.field" [attr.data-testid]="'field-' + f.field" [attr.aria-invalid]="c.invalid && (c.touched || submitted())" [class]="inputClass" />
                            }
                          }
                        }
                      }
                      @if (c.invalid && (c.touched || submitted())) {
                        <p class="text-xs text-danger" [attr.data-testid]="'error-' + f.field" role="alert">{{ message(f, c.errors) }}</p>
                      }
                    </div>
                  }
                </div>
              }

              @if (sec.grid; as g) {
                @let lines = childRows(g.child);
                @if (sectionErrors()[g.child]; as err) {
                  <p class="mb-2 text-sm text-danger" role="alert" [attr.data-testid]="'error-' + g.child">{{ err }}</p>
                }
                @if (!lines.length) {
                  <p class="text-sm text-muted">No {{ s.t(sec.title).toLowerCase() }}.</p>
                } @else {
                  <div class="hidden overflow-x-auto md:block">
                    <table cdk-table [dataSource]="lines" class="w-full text-left text-sm" [attr.data-testid]="'child-grid-' + g.child">
                      @for (col of g.columns; track col.field) {
                        <ng-container [cdkColumnDef]="col.field">
                          <th cdk-header-cell *cdkHeaderCellDef class="border-b border-line px-3 py-2 font-semibold text-muted" [class.text-right]="num(col)">{{ s.t(col.label) }}</th>
                          <td cdk-cell *cdkCellDef="let l" class="border-b border-line px-3 py-2" [class.text-right]="num(col)" [class.tabular-nums]="num(col)">{{ show(col, l[col.field]) }}</td>
                        </ng-container>
                      }
                      <tr cdk-header-row *cdkHeaderRowDef="childCols(g.columns)"></tr>
                      <tr cdk-row *cdkRowDef="let l; columns: childCols(g.columns)"></tr>
                    </table>
                  </div>
                  <ul class="flex flex-col gap-2 md:hidden">
                    @for (l of lines; track $index) {
                      <li class="rounded border border-line p-2 text-sm">
                        @for (col of g.columns; track col.field) {
                          <div class="flex justify-between gap-3"><span class="text-muted">{{ s.t(col.label) }}</span><span class="text-right tabular-nums">{{ show(col, l[col.field]) }}</span></div>
                        }
                      </li>
                    }
                  </ul>
                }
              }
            </section>
          }
        }

        <div class="flex flex-wrap gap-2" data-testid="form-actions">
          <button type="submit" data-testid="save" class="rounded bg-primary-600 px-4 py-2 font-medium text-on-primary hover:bg-primary-700">Save</button>
          @for (a of p.actions ?? []; track a.command) {
            @if (record()?._actions?.includes(a.command)) {
              <button type="button" [attr.data-testid]="'action-' + a.command" class="rounded border border-primary-600 px-4 py-2 font-medium text-primary-700 hover:bg-primary-50" (click)="run(a.command)">{{ s.t(a.label) }}</button>
            }
          }
        </div>
      </form>
    } @else {
      <p class="mt-4 text-muted">Loading…</p>
    }
  `,
})
export class FormTemplate {
  protected s = inject(SessionService);
  private http = inject(HttpClient);

  readonly page = input.required<PageMeta>();
  readonly id = input.required<string>();

  protected record = signal<Rec | null>(null);
  protected form = signal<FormGroup<Record<string, AbstractControl>> | null>(null);
  protected values = signal<Record<string, unknown>>({});
  protected submitted = signal(false);
  protected saved = signal(false);
  protected formErrors = signal<string[]>([]);
  protected sectionErrors = signal<Record<string, string>>({});
  protected inputClass =
    'w-full rounded border border-line bg-surface px-3 py-2 text-ink focus:border-primary-500 focus:outline-none focus:ring-2 focus:ring-primary-100 disabled:bg-canvas disabled:text-muted aria-[invalid=true]:border-danger';

  private fields = computed(() => (this.page().sections ?? []).flatMap((s) => s.fields ?? []));
  private url = computed(() => `/api/entities/${this.page().entity}/${this.id()}`);

  constructor() {
    effect(() => {
      const url = this.url();
      this.s.role(); // allowed actions depend on role: reload on switch
      this.http.get<Rec>(url, { headers: this.s.headers() }).subscribe((r) => this.setRecord(r));
    });
  }

  private setRecord(r: Rec) {
    this.record.set(r);
    const controls: Record<string, AbstractControl> = {};
    for (const f of this.fields()) {
      controls[f.field] = new FormControl({ value: r[f.field] ?? null, disabled: !!f.readOnly }, validatorsFor(f));
    }
    const fg = new FormGroup(controls);
    fg.valueChanges.subscribe(() => {
      this.values.set(fg.getRawValue());
      this.saved.set(false);
    });
    this.values.set(fg.getRawValue());
    this.form.set(fg);
    this.submitted.set(false);
  }

  protected visible = (sec: SectionMeta) => evaluate(sec.visibleWhen, this.values());
  protected show = (f: FieldMeta, v: unknown) => displayValue(this.s, f, v);
  protected num = isNumeric;
  protected childRows = (child: string) => (this.record()?.[child] as Rec[] | undefined) ?? [];
  protected childCols = (cols: FieldMeta[]) => cols.map((c) => c.field);

  protected message(f: FieldMeta, e: ValidationErrors | null): string {
    if (!e) return '';
    const label = this.s.t(f.label);
    if (e['server']) return e['server'];
    if (e['required']) return `${label} is required.`;
    if (e['maxlength']) return `${label} must be at most ${e['maxlength'].requiredLength} characters.`;
    if (e['minlength']) return `${label} must be at least ${e['minlength'].requiredLength} characters.`;
    if (e['pattern']) return f.patternMessage ? this.s.t(f.patternMessage) : `${label} has an invalid format.`;
    if (e['integer']) return `${label} must be a whole number.`;
    if (e['decimal']) return `${label} must be a number with at most ${e['decimal'].scale} decimals.`;
    if (e['min']) return `${label} must be at least ${e['min'].min}.`;
    if (e['max']) return `${label} must be at most ${e['max'].max}.`;
    return `${label} is invalid.`;
  }

  /** Server errors[{field, message}] -> the field's control, the section, or the form. */
  private applyServerErrors(errors: FieldError[]) {
    const fg = this.form();
    const formErrs: string[] = [];
    const secErrs: Record<string, string> = {};
    for (const e of errors) {
      const c = e.field ? fg?.controls[e.field] : undefined;
      if (c) {
        c.setErrors({ ...(c.errors ?? {}), server: e.message });
        c.markAsTouched();
      } else if (e.field && (this.page().sections ?? []).some((s) => s.grid?.child === e.field)) secErrs[e.field] = e.message;
      else formErrs.push(e.message);
    }
    this.formErrors.set(formErrs);
    this.sectionErrors.set(secErrs);
  }
  private clearMessages() {
    this.formErrors.set([]);
    this.sectionErrors.set({});
    this.saved.set(false);
  }

  protected save() {
    const fg = this.form();
    if (!fg) return;
    this.submitted.set(true);
    this.clearMessages();
    if (fg.invalid) {
      fg.markAllAsTouched();
      return;
    }
    this.http.put<Rec>(this.url(), fg.getRawValue(), { headers: this.s.headers() }).subscribe({
      next: (r) => {
        this.setRecord(r);
        this.saved.set(true);
      },
      error: (e: HttpErrorResponse) => this.applyServerErrors(e.error?.errors ?? [{ field: null, message: e.message }]),
    });
  }

  protected run(command: string) {
    this.clearMessages();
    this.http.post<Rec>(`/api/commands/${command}`, { id: this.record()!.id }, { headers: this.s.headers() }).subscribe({
      next: (r) => this.setRecord(r),
      error: (e: HttpErrorResponse) => this.applyServerErrors(e.error?.errors ?? [{ field: null, message: e.message }]),
    });
  }
}
