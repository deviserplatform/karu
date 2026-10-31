// Decimal handling: values stay strings end to end ("12345678901234567.89").
// They are never parsed into a JS number for display or comparison, because a double
// keeps only ~15-17 significant digits (data-access spike finding).

const DEC = /^-?\d+(\.\d+)?$/;

/** Format a decimal string for display. Intl.NumberFormat.format accepts a string and
 * formats it exactly (ECMA-402 "Intl.NumberFormat v3"), so no precision is lost. */
export function formatDecimal(value: string | null | undefined, scale = 2, locale = 'en-US'): string {
  if (value === null || value === undefined || value === '') return '';
  if (!DEC.test(value)) return value;
  const nf = new Intl.NumberFormat(locale, { minimumFractionDigits: scale, maximumFractionDigits: scale });
  // TS lib types only allow number | bigint; the runtime accepts a decimal string.
  return nf.format(value as unknown as number);
}

/** Compare two decimal strings without converting to number. */
export function compareDecimal(a: string, b: string): number {
  const norm = (s: string) => {
    const neg = s.startsWith('-');
    const [i, f = ''] = s.replace(/^-/, '').split('.');
    return { neg, i: i.replace(/^0+(?=\d)/, ''), f };
  };
  const x = norm(a),
    y = norm(b);
  const isZero = (n: { i: string; f: string }) => /^0*$/.test(n.i + n.f);
  if (x.neg && isZero(x)) x.neg = false;
  if (y.neg && isZero(y)) y.neg = false;
  if (x.neg !== y.neg) return x.neg ? -1 : 1;
  const sign = x.neg ? -1 : 1;
  if (x.i.length !== y.i.length) return sign * (x.i.length < y.i.length ? -1 : 1);
  if (x.i !== y.i) return sign * (x.i < y.i ? -1 : 1);
  const len = Math.max(x.f.length, y.f.length);
  const xf = x.f.padEnd(len, '0'),
    yf = y.f.padEnd(len, '0');
  if (xf === yf) return 0;
  return sign * (xf < yf ? -1 : 1);
}

export const isDecimal = (s: string, scale: number) =>
  new RegExp(`^-?\\d+(\\.\\d{1,${scale}})?$`).test(s);
