// Browser port of Karu.Metamodel.ConditionEvaluator (add-conditions-audit-row-filter design D3/D13). Pure: no Angular.
// Semantics shared with the server and SQL (tests/shared/condition-cases.json):
// - Kleene three-valued logic; a comparison with an empty field is unknown (except isNull); the final unknown is false.
// - Strings (text, enum) compare by Unicode code point, NOT by UTF-16 code unit; contains/startsWith fold A-Z only and
//   treat every character literally.
// - int compares as integers, ref (an id: number, uuid or string) as its string form (integer-looking ids still order numerically), decimals as decimal strings (never as double), dates as text, datetimes as instants.
import { compareDecimal } from './decimal';
import type { FieldType, ViewWhere } from './metadata';

/** True when `condition` holds on the values `valueOf(path)` gives (empty = null, undefined or ''); unknown is false. */
export function holds(condition: ViewWhere, valueOf: (path: string) => unknown, typeOf: (path: string) => FieldType): boolean {
  return evaluate(condition, valueOf, typeOf) === true;
}

/** The three-valued result: true, false or null (unknown). Throws on a comparison that does not fit the field type. */
export function evaluate(c: ViewWhere, valueOf: (path: string) => unknown, typeOf: (path: string) => FieldType): boolean | null {
  if ('not' in c) {
    const r = evaluate(c.not, valueOf, typeOf);
    return r === null ? null : !r;
  }
  if ('all' in c) {
    let unknown = false;
    for (const item of c.all) {
      const r = evaluate(item, valueOf, typeOf);
      if (r === false) return false;
      if (r === null) unknown = true;
    }
    return unknown ? null : true;
  }
  if ('any' in c) {
    let unknown = false;
    for (const item of c.any) {
      const r = evaluate(item, valueOf, typeOf);
      if (r === true) return true;
      if (r === null) unknown = true;
    }
    return unknown ? null : false;
  }
  return compare(c, valueOf(c.field), typeOf(c.field));
}

type Cond = Extract<ViewWhere, { field: string }>;

const isEmpty = (v: unknown) => v === null || v === undefined || v === '';

function compare(c: Cond, raw: unknown, type: FieldType): boolean | null {
  const empty = isEmpty(raw);
  // isNull with value false means "is not empty".
  if (c.op === 'isNull') return empty === (c.value !== false);
  if (empty) return null;
  const actual = norm(c.field, type, raw);
  switch (c.op) {
    case 'in': {
      if (!Array.isArray(c.value)) throw new Error(`'in' on '${c.field}' needs a list.`);
      return c.value.some((v) => order(c.field, type, actual, norm(c.field, type, v), false) === 0);
    }
    case 'contains':
    case 'startsWith': {
      const hay = fold(codePoints(text(c.field, actual)));
      const needle = fold(codePoints(text(c.field, norm(c.field, type, c.value))));
      if (needle.length > hay.length) return false;
      if (c.op === 'startsWith') return needle.every((cp, i) => hay[i] === cp);
      for (let i = 0; i + needle.length <= hay.length; i++) if (needle.every((cp, j) => hay[i + j] === cp)) return true;
      return false;
    }
    case 'eq': return order(c.field, type, actual, norm(c.field, type, c.value), false) === 0;
    case 'ne': return order(c.field, type, actual, norm(c.field, type, c.value), false) !== 0;
    case 'lt': return order(c.field, type, actual, norm(c.field, type, c.value), true) < 0;
    case 'le': return order(c.field, type, actual, norm(c.field, type, c.value), true) <= 0;
    case 'gt': return order(c.field, type, actual, norm(c.field, type, c.value), true) > 0;
    case 'ge': return order(c.field, type, actual, norm(c.field, type, c.value), true) >= 0;
    default: throw new Error(`Unknown operator '${String(c.op)}'.`);
  }
}

const text = (path: string, v: unknown): string => {
  if (typeof v !== 'string') throw new Error(`Text operator on '${path}' needs text values.`);
  return v;
};

/** Code points of a string (a lone surrogate counts as its own code point). */
function codePoints(s: string): number[] {
  const out: number[] = [];
  for (const ch of s) out.push(ch.codePointAt(0)!);
  return out;
}

/** Lower-cases A-Z only. */
const fold = (cps: number[]): number[] => cps.map((cp) => (cp >= 65 && cp <= 90 ? cp + 32 : cp));

function cmpCodePoints(a: string, b: string): number {
  const x = codePoints(a), y = codePoints(b);
  const n = Math.min(x.length, y.length);
  for (let i = 0; i < n; i++) if (x[i] !== y[i]) return x[i] < y[i] ? -1 : 1;
  return x.length === y.length ? 0 : x.length < y.length ? -1 : 1;
}

const DEC = /^-?\d+(\.\d+)?$/;
const INT = /^-?\d+$/;
const INSTANT = /^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2})(?::(\d{2})(?:\.(\d+))?)?(Z|[+-]\d{2}:?\d{2})$/;

/** A value in the comparable form of its field type: text, bigint, decimal string, boolean or instant (bigint ns). */
function norm(path: string, type: FieldType, v: unknown): string | bigint | boolean {
  const bad = (): never => {
    throw new Error(`Condition on '${path}' has a value that does not fit ${type}.`);
  };
  switch (type) {
    case 'string':
    case 'enum':
    case 'date':
      return typeof v === 'string' ? v : bad();
    case 'bool':
      return typeof v === 'boolean' ? v : bad();
    case 'int': {
      const id = typeof v === 'object' && v !== null && 'id' in v ? (v as { id: unknown }).id : v;
      if (typeof id === 'bigint') return id;
      if (typeof id === 'number' && Number.isInteger(id)) return BigInt(id);
      if (typeof id === 'string' && INT.test(id)) return BigInt(id);
      return bad();
    }
    case 'ref': {
      // An id or reference value (integer, uuid or string key) compares as its string form: no BigInt coercion.
      const id = typeof v === 'object' && v !== null && 'id' in v ? (v as { id: unknown }).id : v;
      if (typeof id === 'string') return id;
      if ((typeof id === 'number' && Number.isInteger(id)) || typeof id === 'bigint') return String(id);
      return bad();
    }
    case 'decimal': {
      const s = typeof v === 'number' && Number.isFinite(v) ? v.toLocaleString('en-US', { useGrouping: false, maximumFractionDigits: 20 }) : v;
      return typeof s === 'string' && DEC.test(s.trim()) ? s.trim() : bad();
    }
    case 'datetime': {
      const m = typeof v === 'string' ? INSTANT.exec(v) : null;
      if (!m) return bad();
      const ms = Date.UTC(+m[1], +m[2] - 1, +m[3], +m[4], +m[5], m[6] ? +m[6] : 0);
      let offset = 0;
      if (m[8] !== 'Z') {
        const digits = m[8].replace(':', '');
        offset = (m[8][0] === '-' ? -1 : 1) * (+digits.slice(1, 3) * 60 + +digits.slice(3, 5));
      }
      const frac = BigInt((m[7] ?? '').slice(0, 9).padEnd(9, '0'));
      return BigInt(ms - offset * 60_000) * 1_000_000n + frac;
    }
    default:
      return bad();
  }
}

function order(path: string, type: FieldType, a: string | bigint | boolean, b: string | bigint | boolean, ordering: boolean): number {
  switch (type) {
    case 'bool':
      if (ordering) throw new Error(`Ordering does not apply to bool field '${path}'.`);
      return a === b ? 0 : 1;
    case 'decimal':
      return compareDecimal(a as string, b as string);
    case 'ref':
      if (typeof a === 'string' && typeof b === 'string' && INT.test(a) && INT.test(b)) return BigInt(a) === BigInt(b) ? 0 : BigInt(a) < BigInt(b) ? -1 : 1;
      return cmpCodePoints(a as string, b as string);
    case 'int':
    case 'datetime':
      return a === b ? 0 : (a as bigint) < (b as bigint) ? -1 : 1;
    case 'date':
      return a === b ? 0 : (a as string) < (b as string) ? -1 : 1; // yyyy-MM-dd: ASCII digits, same width
    default:
      return cmpCodePoints(a as string, b as string);
  }
}
