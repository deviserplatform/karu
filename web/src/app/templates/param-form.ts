import { Component, ChangeDetectorRef, computed, inject, input, output, signal } from '@angular/core';
import { FormControl } from '@angular/forms';
import { FieldError, FieldMeta } from '../core/metadata';
import { LookupControl, RefValue } from './lookup';

const CONTROL_CLASS =
  'mt-1 w-full rounded border border-line bg-surface px-2 py-1.5 text-sm text-ink focus:border-primary-500 focus:outline-none focus:ring-2 focus:ring-primary-100';

/** The request parameter of a query parameter: `p.<name>` (data-api: query parameters). */
export const paramKey = (name: string) => `p.${name}`;

/** Applied values as request parameters; values are the API text form and empty ones are never present. */
export function paramQuery(values: Record<string, string>): Record<string, string> {
  const q: Record<string, string> = {};
  for (const [k, v] of Object.entries(values)) if (v !== '') q[paramKey(k)] = v;
  return q;
}

/** True while a required parameter has no value: the page sends no data request then. */
export function missingRequired(params: FieldMeta[] | undefined, values: Record<string, string>): boolean {
  return (params ?? []).some((p) => p.required && !(values[p.field] ?? '') );
}

const MIN_UTC_MS = -62135596800000; // 0001-01-01T00:00:00Z
const MAX_UTC_MS = 253402300799999; // 9999-12-31T23:59:59.999Z

/**
 * The UTC ISO text sent for a datetime parameter, or null when the server would refuse it (design D9): a valid calendar
 * date from year 0001, a UTC instant inside 0001..9999, and no non-zero digit beyond milliseconds. The fraction is read
 * from the raw text because a JS Date silently drops everything past milliseconds. A value without a zone is local time,
 * as a datetime-local control gives it.
 */
export function paramDatetimeIso(raw: string): string | null {
  const m = /^([0-9]{4})-([0-9]{2})-([0-9]{2})T([0-9]{2}):([0-9]{2})(?::([0-9]{2})(?:\.([0-9]+))?)?(Z|[+-][0-9]{2}:[0-9]{2})?$/.exec(raw.trim());
  if (!m) return null;
  const [y, mo, d, h, mi] = [m[1], m[2], m[3], m[4], m[5]].map(Number);
  const sec = m[6] === undefined ? 0 : Number(m[6]);
  const fraction = m[7] ?? '';
  if (/[1-9]/.test(fraction.slice(3))) return null;
  const ms = Number((fraction + '000').slice(0, 3));
  if (y < 1 || mo < 1 || mo > 12 || h > 23 || mi > 59 || sec > 59) return null;
  const daysInMonth = new Date(Date.UTC(2000, mo, 0)).getUTCDate() - (mo === 2 && !(y % 4 === 0 && (y % 100 !== 0 || y % 400 === 0)) ? 1 : 0);
  if (d < 1 || d > daysInMonth) return null;
  const at = new Date(0);
  const zone = m[8];
  if (zone === undefined) {
    at.setFullYear(y, mo - 1, d);
    at.setHours(h, mi, sec, ms);
  } else {
    at.setUTCFullYear(y, mo - 1, d);
    at.setUTCHours(h, mi, sec, ms);
    if (zone !== 'Z') {
      const offset = Number(zone.slice(1, 3)) * 60 + Number(zone.slice(4, 6));
      if (Number(zone.slice(1, 3)) > 23 || Number(zone.slice(4, 6)) > 59) return null;
      at.setTime(at.getTime() - (zone[0] === '-' ? -offset : offset) * 60000);
    }
  }
  const t = at.getTime();
  return Number.isNaN(t) || t < MIN_UTC_MS || t > MAX_UTC_MS ? null : at.toISOString();
}

/** The message shown for a value that does not fit the parameter's type; the server's own words (design D9), or null. */
export function paramFormatError(p: FieldMeta, raw: string): string | null {
  const v = raw.trim();
  const label = p.label.text;
  switch (p.type) {
    case 'int':
      return /^-?[0-9]+$/.test(v) && BigInt(v) >= -9223372036854775808n && BigInt(v) <= 9223372036854775807n
        ? null : `${label} needs a whole number.`;
    case 'decimal': {
      // Decimal.TryParse rounds fractional digits to fit its 96-bit coefficient. At its upper bound,
      // fractions below .5 still fit; .5 and above overflow. Do not narrow through a JS Number.
      const parts = /^-?([0-9]+)(?:\.([0-9]+))?$/.exec(v);
      const whole = parts ? BigInt(parts[1]) : null;
      const max = 79228162514264337593543950335n;
      const ok = whole !== null && (whole < max || (whole === max && (parts![2]?.[0] ?? '0') < '5'));
      return ok ? null : `${label} needs a number such as 12.50.`;
    }
    case 'bool':
      return v === 'true' || v === 'false' ? null : `${label} needs true or false.`;
    case 'date': {
      const ok = /^\d{4}-\d{2}-\d{2}$/.test(v) && !v.startsWith('0000-') && !isNaN(new Date(`${v}T00:00:00Z`).getTime()) && new Date(`${v}T00:00:00Z`).toISOString().startsWith(v);
      return ok ? null : `${label} needs a date such as 2026-01-31.`;
    }
    case 'datetime':
      return paramDatetimeIso(v) !== null ? null : `${label} needs a date and time such as 2026-01-31T09:30:00Z.`;
    case 'ref':
      return /^[0-9]+$/.test(v) && BigInt(v) > 0n && BigInt(v) <= 9223372036854775807n
        ? null : `${label} needs the id of a ${(p.targetLabel?.text ?? label).toLowerCase()}.`;
    default:
      return null;
  }
}

/**
 * Parameter form of a list or report page (design D13): one control per parameter by type, required ones marked `*`.
 * Apply checks formats with the server's messages and emits the filled values in API text form, keyed by parameter
 * name; server errors on `p.<name>` show at that control.
 */
@Component({
  selector: 'karu-param-form',
  imports: [LookupControl],
  template: `
    <form class="mt-4 flex flex-col gap-2 rounded-card border border-line bg-surface p-3 sm:flex-row sm:flex-wrap sm:items-start" data-testid="param-form" novalidate (submit)="$event.preventDefault(); applyValues()">
      @for (p of params(); track p.field) {
        <div class="flex min-w-0 flex-col text-xs text-muted sm:min-w-48">
          <label [for]="'param-' + p.field" [attr.data-testid]="'param-label-' + p.field">{{ p.label.text }}@if (p.required) {<span aria-hidden="true"> *</span>}</label>
          @switch (kind(p)) {
            @case ('lookup') {
              <karu-lookup class="mt-1" [field]="p" [control]="refs().get(p.field)!" [inputId]="'param-' + p.field" [invalid]="!!message(p)" [inputClass]="lookupClass" />
            }
            @case ('bool') {
              <select [id]="'param-' + p.field" [attr.data-testid]="'param-' + p.field" [class]="controlClass" [attr.aria-required]="p.required ? true : null" [attr.aria-invalid]="!!message(p)" (change)="set(p.field, $any($event.target).value)">
                <option value="" [selected]="!raw()[p.field]"></option>
                <option value="true" [selected]="raw()[p.field] === 'true'">Yes</option>
                <option value="false" [selected]="raw()[p.field] === 'false'">No</option>
              </select>
            }
            @default {
              <input
                [id]="'param-' + p.field"
                [attr.data-testid]="'param-' + p.field"
                [type]="p.type === 'date' ? 'date' : p.type === 'datetime' ? 'datetime-local' : 'text'"
                [attr.inputmode]="p.type === 'int' || p.type === 'ref' ? 'numeric' : p.type === 'decimal' ? 'decimal' : null"
                [attr.aria-required]="p.required ? true : null"
                [attr.aria-invalid]="!!message(p)"
                [class]="controlClass"
                [value]="raw()[p.field] ?? ''"
                (input)="set(p.field, $any($event.target).value)"
              />
            }
          }
          @if (message(p); as m) {
            <p role="alert" class="mt-1 text-danger" [attr.data-testid]="'param-error-' + p.field">{{ m }}</p>
          }
        </div>
      }
      <button type="submit" data-testid="param-apply" class="rounded bg-primary-600 px-3 py-1.5 text-sm font-medium text-on-primary hover:bg-primary-700 sm:mt-5">Apply</button>
    </form>
  `,
})
export class ParamForm {
  private cdr = inject(ChangeDetectorRef);

  readonly params = input.required<FieldMeta[]>();
  /** Server errors of the last request; the ones on `p.<name>` show at their control. */
  readonly errors = input<FieldError[]>([]);
  /** The filled values in API text form, keyed by parameter name (empty values left out). */
  readonly apply = output<Record<string, string>>();

  protected readonly controlClass = CONTROL_CLASS;
  protected readonly lookupClass = CONTROL_CLASS.replace('mt-1 ', '');

  protected raw = signal<Record<string, string>>({});
  /** Messages of the last refused Apply, by parameter name; they replace the server's for that control. */
  private clientErrors = signal<Record<string, string>>({});
  /** One control per `ref` parameter with a `lookup`; the value is the picked reference. */
  protected refs = computed(() => {
    const m = new Map<string, FormControl<RefValue | null>>();
    for (const p of this.params()) if (p.type === 'ref' && p.lookup) m.set(p.field, new FormControl<RefValue | null>(null));
    return m;
  });

  protected kind = (p: FieldMeta): 'lookup' | 'bool' | 'input' => (p.type === 'ref' && p.lookup ? 'lookup' : p.type === 'bool' ? 'bool' : 'input');

  protected set(name: string, v: string) {
    this.raw.update((r) => ({ ...r, [name]: v }));
  }

  protected message(p: FieldMeta): string | null {
    const client = this.clientErrors()[p.field];
    if (client) return client;
    return this.errors().find((e) => e.field === paramKey(p.field))?.message ?? null;
  }

  protected applyValues() {
    const out: Record<string, string> = {};
    const bad: Record<string, string> = {};
    for (const p of this.params()) {
      let v = '';
      const ref = this.refs().get(p.field);
      if (ref) v = ref.value ? String(ref.value.id) : '';
      else if (p.type === 'string') v = this.raw()[p.field] ?? '';
      else v = (this.raw()[p.field] ?? '').trim();
      if (v === '') {
        if (p.required) bad[p.field] = `${p.label.text} is required.`;
        continue;
      }
      if (!ref) {
        const msg = paramFormatError(p, v);
        if (msg) {
          bad[p.field] = msg;
          continue;
        }
      }
      out[p.field] = p.type === 'datetime' ? paramDatetimeIso(v)! : v;
    }
    this.clientErrors.set(bad);
    this.cdr.markForCheck();
    if (Object.keys(bad).length === 0) this.apply.emit(out);
  }
}
