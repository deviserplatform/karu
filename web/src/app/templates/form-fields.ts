import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectorRef, Component, computed, effect, inject, input } from '@angular/core';
import { AbstractControl, FormArray, FormControl, FormGroup, ReactiveFormsModule, ValidationErrors, ValidatorFn, Validators } from '@angular/forms';
import { holds } from '../core/conditions';
import { compareDecimal, isDecimal } from '../core/decimal';
import { FieldError, FieldMeta, FieldType, Label, PageMeta } from '../core/metadata';
import { LookupControl, RefValue } from './lookup';

/** The controls of a form or detail page, keyed by field name. */
export type FieldsForm = FormGroup<Record<string, AbstractControl>>;

/** A section resolved against the page's fields: the block the template renders. */
export interface FormSection {
  title: Label | null;
  fields: FieldMeta[];
}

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

/** The empty value of a control by type. */
const emptyValue = (f: FieldMeta) => (f.type === 'value' ? null : f.type === 'bool' ? false : f.type === 'int' || f.type === 'ref' ? null : '');

/** One control per field, with its browser rules. A `readOnly` field's control starts (and stays) disabled. */
export function buildForm(fields: FieldMeta[]): FieldsForm {
  const fg = buildGroup(fields);
  watchRequiredWhen(fg, fields);
  return fg;
}

function buildGroup(fields: FieldMeta[]): FieldsForm {
  const controls: Record<string, AbstractControl> = {};
  for (const f of fields) controls[f.field] = f.type === 'value'
    ? buildGroup(f.fields ?? [])
    : new FormControl({ value: emptyValue(f), disabled: !!f.readOnly }, validatorsFor(f));
  return new FormGroup(controls);
}

/** Field types by path (`billing.city` for a value part), as conditions name them. */
export function typeIndex(fields: FieldMeta[]): (path: string) => FieldType {
  const types = new Map<string, FieldType>();
  const add = (list: FieldMeta[], prefix: string) => {
    for (const f of list) {
      types.set(prefix + f.field, f.type);
      if (f.type === 'value') add(f.fields ?? [], prefix + f.field + '.');
    }
  };
  add(fields, '');
  return (path) => {
    const t = types.get(path);
    if (!t) throw new Error(`Condition names unknown field '${path}'.`);
    return t;
  };
}

/** The form's values as conditions read them: empty is null, a reference is its id. Disabled controls count. */
export function valueReader(fg: FieldsForm): (path: string) => unknown {
  return (path) => {
    const v = resolveControl(fg, path)?.value;
    return v === null || v === undefined || v === '' ? null : typeof v === 'object' && 'id' in v ? ((v as RefValue).id ?? null) : v;
  };
}

/** True while the field's `requiredWhen` holds on the form's current values. An unreadable condition does not hold. */
export function isRequiredNow(f: FieldMeta, fg: FieldsForm, typeOf: (path: string) => FieldType): boolean {
  if (!f.requiredWhen) return false;
  try {
    return holds(f.requiredWhen, valueReader(fg), typeOf);
  } catch {
    return false;
  }
}

/**
 * A field with `requiredWhen` is invalid (`required`) while its condition holds and the control is empty. The control
 * is validated again whenever the condition's result changes, so a change of the controlling field is enough. A bool
 * is never empty.
 */
function watchRequiredWhen(fg: FieldsForm, fields: FieldMeta[]): void {
  const typeOf = typeIndex(fields);
  const watched: { f: FieldMeta; c: AbstractControl; last: boolean }[] = [];
  const collect = (list: FieldMeta[], group: FieldsForm) => {
    for (const f of list) {
      const c = group.controls[f.field];
      if (!c) continue;
      if (f.type === 'value' && c instanceof FormGroup) collect(f.fields ?? [], c as FieldsForm);
      else if (f.requiredWhen) watched.push({ f, c, last: false });
    }
  };
  collect(fields, fg);
  if (!watched.length) return;
  for (const w of watched) {
    const { f, c } = w;
    c.addValidators((ctl) => {
      const v = ctl.value;
      return f.type !== 'bool' && (v === null || v === undefined || v === '') && isRequiredNow(f, fg, typeOf) ? { required: true } : null;
    });
    c.updateValueAndValidity({ emitEvent: false });
  }
  fg.valueChanges.subscribe(() => {
    for (const w of watched) {
      const now = isRequiredNow(w.f, fg, typeOf);
      if (now === w.last) continue;
      w.last = now;
      w.c.updateValueAndValidity({ emitEvent: false });
    }
  });
}

/**
 * Editable: every control enabled except `readOnly` fields. Not editable (a record whose `_actions` lacks `update`):
 * every control disabled. Neither emits a value change.
 */
export function setEditable(fg: FieldsForm, fields: FieldMeta[], editable: boolean): void {
  for (const f of fields) {
    const c = fg.controls[f.field];
    if (!c) continue;
    if (f.type === 'value' && c instanceof FormGroup) {
      setEditable(c as FieldsForm, f.fields ?? [], editable && !f.readOnly);
      continue;
    }
    if (editable && !f.readOnly) c.enable({ emitEvent: false });
    else c.disable({ emitEvent: false });
  }
  // A status event so the field controls re-render (zoneless change detection, see FormFields).
  fg.updateValueAndValidity({ emitEvent: true });
}

/** One untitled section of the given fields, e.g. for a command's `input` dialog. */
export function singleSection(fields: FieldMeta[]): FormSection[] {
  return [{ title: null, fields }];
}

/**
 * The page's sections with their fields resolved. Without `sections` the page's `fields` form one untitled section
 * (today's runtime sends none). A field that no section names is kept in a final untitled section.
 */
export function sectionsOf(page: PageMeta): FormSection[] {
  const fields = page.fields ?? [];
  if (!page.sections?.length) return [{ title: null, fields }];
  const byName = new Map(fields.map((f) => [f.field, f]));
  const used = new Set<string>();
  const out: FormSection[] = page.sections.map((s) => ({
    title: s.title ?? null,
    fields: s.fields.flatMap((n) => {
      const f = byName.get(n);
      if (!f || used.has(n)) return [];
      used.add(n);
      return [f];
    }),
  }));
  const rest = fields.filter((f) => !used.has(f.field));
  if (rest.length) out.push({ title: null, fields: rest });
  return out.filter((s) => s.fields.length);
}

/** Browser and server messages for one control. */
export function fieldMessage(f: FieldMeta, e: ValidationErrors | null): string {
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

/** Resolve dotted value-object paths and indexed child paths to their nested control. */
export function resolveControl(fg: FieldsForm, path: string): AbstractControl | undefined {
  const parts = path.replace(/\[(\d+)\]/g, '.$1').split('.').filter(Boolean);
  let current: AbstractControl = fg;
  for (const part of parts) {
    if (current instanceof FormGroup) {
      const next = current.controls[part];
      if (!next) return undefined;
      current = next;
    } else if (current instanceof FormArray && /^\d+$/.test(part)) {
      const next = current.at(Number(part));
      if (!next) return undefined;
      current = next;
    } else return undefined;
  }
  return current;
}

/**
 * Server errors [{field, message}] -> the field's control (cleared as soon as the user edits it).
 * Returns the messages that belong to no control, for the top of the form.
 */
export function applyServerErrors(fg: FieldsForm, errors: FieldError[]): string[] {
  const top: string[] = [];
  for (const e of errors) {
    const c = e.field ? resolveControl(fg, e.field) : undefined;
    if (c) {
      c.setErrors({ ...(c.errors ?? {}), server: e.message });
      c.markAsTouched();
      const sub = c.valueChanges.subscribe(() => {
        sub.unsubscribe();
        if (c.errors?.['server']) {
          const { server: _s, ...rest } = c.errors;
          c.setErrors(Object.keys(rest).length ? rest : null);
        }
      });
    } else top.push(e.message);
  }
  return top;
}

const outValue = (f: FieldMeta, v: unknown) => (f.type === 'decimal' ? String(v).trim() : f.type === 'ref' ? (v as RefValue).id : v);
const isEmpty = (v: unknown) => v === null || v === '' || v === undefined;

/**
 * Create body (also usable for a command's input): empty optional values are omitted; decimals stay strings; a
 * reference posts its id; `readOnly` fields are never sent.
 */
export function createPayload(fields: FieldMeta[], fg: FieldsForm): Record<string, unknown> {
  const out: Record<string, unknown> = {};
  for (const f of fields) {
    if (f.readOnly) continue;
    const control = fg.controls[f.field];
    if (f.type === 'value') {
      const nested = createPayload(f.fields ?? [], control as FieldsForm);
      out[f.field] = Object.keys(nested).length ? nested : null;
      continue;
    }
    const v = control.value;
    if (!isEmpty(v)) out[f.field] = outValue(f, v);
  }
  return out;
}

/**
 * Update body (PUT replaces every field): every field except `readOnly` ones is sent, an empty one as null. The
 * server rejects a read-only field in the body (422 `readOnly`), so state fields change only through commands.
 */
export function updatePayload(fields: FieldMeta[], fg: FieldsForm): Record<string, unknown> {
  const out: Record<string, unknown> = {};
  for (const f of fields) {
    if (f.readOnly) continue;
    const control = fg.controls[f.field];
    if (f.type === 'value') {
      const nested = updatePayload(f.fields ?? [], control as FieldsForm);
      out[f.field] = Object.values(nested).every(isEmpty) ? null : nested;
      continue;
    }
    const v = control.value;
    out[f.field] = isEmpty(v) ? null : outValue(f, v);
  }
  return out;
}

/** A stored record -> control values. A reference control holds `{ id, display }`. */
export function formValue(fields: FieldMeta[], rec: Record<string, unknown>): Record<string, unknown> {
  const out: Record<string, unknown> = {};
  for (const f of fields) {
    const v = rec[f.field];
    if (f.type === 'value') out[f.field] = formValue(f.fields ?? [], (v && typeof v === 'object' ? v : {}) as Record<string, unknown>);
    else if (v === null || v === undefined) out[f.field] = emptyValue(f);
    else if (f.type === 'ref') {
      const r = v as Partial<RefValue>;
      out[f.field] = typeof v === 'object' ? { id: r.id, display: r.display ?? String(r.id) } : { id: v, display: String(v) };
    } else if (f.type === 'decimal') out[f.field] = String(v);
    else out[f.field] = v;
  }
  return out;
}

const INPUT_CLASS =
  'w-full rounded border border-line bg-surface px-3 py-2 text-ink focus:border-primary-500 focus:outline-none focus:ring-2 focus:ring-primary-100 aria-[invalid=true]:border-danger disabled:cursor-not-allowed disabled:bg-canvas disabled:text-muted';

/** The field controls of a form or detail page, one block per section, in section order. */
@Component({
  selector: 'karu-form-fields',
  imports: [ReactiveFormsModule, LookupControl, NgTemplateOutlet],
  host: { class: 'flex flex-col gap-4' },
  template: `
    @let fg = form();
    <!-- One control with its label and error; key is the field name, or <field>.<part> for a value-object part. -->
    <ng-template #control let-f let-c="c" let-key="key">
      @let bad = c.invalid && (c.touched || submitted());
      <div class="flex flex-col gap-1">
        @if (f.type === 'bool') {
          <label class="flex items-center gap-2 pt-6">
            <input type="checkbox" [id]="idPrefix() + 'f-' + key" [formControl]="c" [attr.data-testid]="'field-' + key" class="size-4 accent-primary-600 disabled:cursor-not-allowed" />
            <span class="text-sm font-medium">{{ f.label.text }}</span>
          </label>
        } @else {
          <label [for]="idPrefix() + 'f-' + key" class="text-sm font-medium">
            {{ f.label.text }}
            @if (f.required || requiredNow(f)) {
              <span class="text-danger" aria-hidden="true">*</span>
            }
          </label>
          @switch (f.type) {
            @case ('enum') {
              <select [id]="idPrefix() + 'f-' + key" [formControl]="c" [attr.data-testid]="'field-' + key" [attr.aria-invalid]="bad" [class]="inputClass">
                @if (!f.required) {
                  <option value=""></option>
                }
                @for (o of f.values ?? []; track o.value) {
                  <option [value]="o.value">{{ o.label.text }}</option>
                }
              </select>
            }
            @case ('date') {
              <input type="date" [id]="idPrefix() + 'f-' + key" [formControl]="c" [attr.data-testid]="'field-' + key" [attr.aria-invalid]="bad" [class]="inputClass" />
            }
            @case ('int') {
              <input type="number" step="1" inputmode="numeric" [id]="idPrefix() + 'f-' + key" [formControl]="c" [attr.data-testid]="'field-' + key" [attr.aria-invalid]="bad" [class]="inputClass + ' tabular-nums'" />
            }
            @case ('decimal') {
              <input type="text" inputmode="decimal" [id]="idPrefix() + 'f-' + key" [formControl]="c" [attr.data-testid]="'field-' + key" [attr.aria-invalid]="bad" [class]="inputClass + ' text-right tabular-nums'" />
            }
            @case ('ref') {
              <karu-lookup [field]="f" [control]="c" [inputId]="idPrefix() + 'f-' + key" [invalid]="bad" [inputClass]="inputClass" />
            }
            @default {
              <input type="text" [id]="idPrefix() + 'f-' + key" [formControl]="c" [attr.data-testid]="'field-' + key" [attr.aria-invalid]="bad" [class]="inputClass" />
            }
          }
        }
        @if (bad) {
          <p class="text-xs text-danger" [attr.data-testid]="'error-' + key" role="alert">{{ message(f, c.errors) }}</p>
        }
      </div>
    </ng-template>
    @for (s of sections(); track $index) {
      <section data-testid="section" class="rounded-card border border-line bg-surface p-4">
        @if (s.title) {
          <h2 data-testid="section-title" class="mb-3 text-base font-semibold">{{ s.title.text }}</h2>
        }
        <div class="grid grid-cols-1 gap-4 md:grid-cols-2">
          @for (f of s.fields; track f.field) {
            @if (f.type === 'value') {
              @let vg = $any(fg.controls[f.field]);
              <fieldset [attr.data-testid]="'value-' + f.field" class="rounded-card border border-line p-3 md:col-span-2">
                <legend class="px-1 text-sm font-semibold">{{ f.label.text }}</legend>
                <div class="grid grid-cols-1 gap-3 md:grid-cols-2">
                  @for (part of f.fields ?? []; track part.field) {
                    <ng-container *ngTemplateOutlet="control; context: { $implicit: part, c: vg.controls[part.field], key: f.field + '.' + part.field }" />
                  }
                </div>
              </fieldset>
            } @else {
              <ng-container *ngTemplateOutlet="control; context: { $implicit: f, c: fg.controls[f.field], key: f.field }" />
            }
          }
        </div>
      </section>
    }
  `,
})
export class FormFields {
  readonly sections = input.required<FormSection[]>();
  readonly form = input.required<FieldsForm>();
  /** Shows every invalid field after a save attempt, touched or not. */
  readonly submitted = input(false);
  /** Prefix of the control ids, so repeated forms (child rows) keep unique ids and label associations. */
  readonly idPrefix = input('');

  protected readonly inputClass = INPUT_CLASS;
  protected message = fieldMessage;
  private readonly typeOf = computed(() => typeIndex(this.sections().flatMap((s) => s.fields)));
  /** The marker of a field whose `requiredWhen` holds on the current form values. */
  protected requiredNow = (f: FieldMeta) => isRequiredNow(f, this.form(), this.typeOf());

  constructor() {
    // Control state is not a template signal: a server error set from the parent's HTTP callback must still
    // refresh this view (zoneless change detection), so every form event marks it for check.
    const cdr = inject(ChangeDetectorRef);
    effect((onCleanup) => {
      const sub = this.form().events.subscribe(() => cdr.markForCheck());
      onCleanup(() => sub.unsubscribe());
    });
  }
}
