// The renderer's condition evaluator against the case file the server and SQL tests share (web-renderer: Browser
// condition semantics). No page: the evaluator is pure TypeScript.
import { expect, test } from '@playwright/test';
import { holds } from '../src/app/core/conditions';
import type { FieldType, ViewWhere } from '../src/app/core/metadata';
// A JSON import works in Playwright's TypeScript loader; the Angular build never sees this file (e2e is outside tsconfig.app).
import shared from '../../tests/shared/condition-cases.json';

interface Case {
  name: string;
  record: Record<string, unknown>;
  condition: ViewWhere;
  expected: boolean;
}

const types = new Map<string, FieldType>(shared.fields.map((f) => [f.name, f.type as FieldType]));
const typeOf = (path: string) => {
  const t = types.get(path);
  if (!t) throw new Error(`unknown field ${path}`);
  return t;
};
const cases = shared.cases as unknown as Case[];

test.describe('shared condition cases', () => {
  test('the case file is loaded in full', () => {
    expect(cases.length).toBe(222);
    expect(new Set(cases.map((c) => c.name)).size).toBe(cases.length);
  });

  for (const c of cases) {
    test(c.name, () => {
      expect(holds(c.condition, (path) => c.record[path] ?? null, typeOf)).toBe(c.expected);
    });
  }
});

test.describe('evaluator edges outside the case file', () => {
  const t = (p: string): FieldType => (p === 'n' ? 'int' : p === 'flag' ? 'bool' : 'string');
  test('a type mismatch throws instead of guessing', () => {
    expect(() => holds({ field: 'n', op: 'eq', value: 'abc' }, () => 1, t)).toThrow();
    expect(() => holds({ field: 'flag', op: 'lt', value: true }, () => true, t)).toThrow();
  });
  test('a reference object compares by its id', () => {
    expect(holds({ field: 'n', op: 'eq', value: 5 }, () => ({ id: 5, display: 'x' }), t)).toBe(true);
  });
});
