import { Condition } from './metadata';

/** Structured conditions (D2): field/op/value with all/any/not. Operators from the
 * data-access spike: eq, ne, lt, le, gt, ge, in, contains, startsWith, isNull. */
export function evaluate(c: Condition | undefined, rec: Record<string, unknown>): boolean {
  if (!c) return true;
  if (c.all) return c.all.every((x) => evaluate(x, rec));
  if (c.any) return c.any.some((x) => evaluate(x, rec));
  if (c.not) return !evaluate(c.not, rec);
  const raw = rec[c.field!];
  const v = raw && typeof raw === 'object' && 'display' in (raw as object) ? (raw as { display: unknown }).display : raw;
  const s = String(v ?? '');
  const t = String(c.value ?? '');
  switch (c.op) {
    case 'eq': return s === t;
    case 'ne': return s !== t;
    case 'lt': return s < t;
    case 'le': return s <= t;
    case 'gt': return s > t;
    case 'ge': return s >= t;
    case 'in': return Array.isArray(c.value) && c.value.map(String).includes(s);
    case 'contains': return s.includes(t);
    case 'startsWith': return s.startsWith(t);
    case 'isNull': return v === null || v === undefined || v === '';
    default: return false;
  }
}
