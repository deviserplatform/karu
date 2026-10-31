import { formatDecimal } from './decimal';
import { FieldMeta } from './metadata';

const LOCALE = 'en-US';

export function displayValue(f: FieldMeta, v: unknown): string {
  if (v === null || v === undefined || v === '') return '';
  switch (f.type) {
    case 'decimal':
      return formatDecimal(String(v), f.scale ?? 2, LOCALE);
    case 'ref':
      // Reference values arrive as {id, display}; the cell shows the display text.
      return String((v as { display?: unknown }).display ?? '');
    case 'bool':
      return v ? 'Yes' : 'No';
    case 'enum': {
      const opt = f.values?.find((o) => o.value === v);
      return opt ? opt.label.text : String(v);
    }
    case 'date': {
      // yyyy-MM-dd string; format in UTC so the calendar day never shifts.
      const d = new Date(`${v}T00:00:00Z`);
      return isNaN(d.getTime()) ? String(v) : new Intl.DateTimeFormat(LOCALE, { timeZone: 'UTC', dateStyle: 'medium' }).format(d);
    }
    case 'datetime': {
      const d = new Date(String(v));
      return isNaN(d.getTime()) ? String(v) : new Intl.DateTimeFormat(LOCALE, { dateStyle: 'medium', timeStyle: 'short' }).format(d);
    }
    default:
      return String(v);
  }
}

export const isNumeric = (f: FieldMeta) => f.type === 'decimal' || f.type === 'int';
