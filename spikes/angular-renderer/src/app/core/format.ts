import { FieldMeta, SessionService } from './metadata';
import { formatDecimal } from './decimal';

export function displayValue(s: SessionService, f: FieldMeta, v: unknown): string {
  if (v === null || v === undefined || v === '') return '';
  switch (f.type) {
    case 'ref':
      return String((v as { display?: string }).display ?? '');
    case 'decimal':
      return formatDecimal(String(v), f.scale ?? 2, s.lang());
    case 'bool':
      return v ? 'Yes' : 'No';
    case 'enum': {
      const opt = f.values?.find((o) => o.value === v);
      return opt ? s.t(opt.label) : String(v);
    }
    case 'date': {
      // ISO yyyy-mm-dd string; format in UTC so the calendar day never shifts.
      const d = new Date(`${v}T00:00:00Z`);
      return isNaN(d.getTime()) ? String(v) : new Intl.DateTimeFormat(s.lang(), { timeZone: 'UTC', dateStyle: 'medium' }).format(d);
    }
    default:
      return String(v);
  }
}

export const isNumeric = (f: FieldMeta) => f.type === 'decimal' || f.type === 'int';
