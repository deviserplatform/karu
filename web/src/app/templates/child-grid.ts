import { Component, DestroyRef, computed, inject, input, signal } from '@angular/core';
import { FormArray, FormControl, ReactiveFormsModule } from '@angular/forms';
import { ChildCollectionMeta, FieldError, RecordBase, isReadOnlyRecord } from '../core/metadata';
import { FieldsForm, FormFields, buildForm, createPayload, formValue, setEditable, singleSection, updatePayload } from './form-fields';

/** One child row: the collection's fields plus a hidden `id` (null for a new row). */
function rowGroup(fields: ChildCollectionMeta['fields']): FieldsForm {
  const g = buildForm(fields);
  g.addControl('id', new FormControl(null));
  return g;
}

/** Adds one empty `FormArray` per collection to the page's form, so validity and error paths reach the rows. */
export function addChildControls(fg: FieldsForm, children: ChildCollectionMeta[]): void {
  for (const c of children) fg.addControl(c.name, new FormArray<FieldsForm>([]));
}

/** The collection's array in the page form. */
export const childArray = (fg: FieldsForm, name: string) => fg.controls[name] as FormArray<FieldsForm>;

/** True when `_readOnly` lists the collection or the record cannot be edited (no `update` in `_actions`). */
export function isCollectionReadOnly(name: string, rec: RecordBase | null | undefined): boolean {
  return !!rec?._readOnly?.includes(name) || isReadOnlyRecord(rec);
}

/** Replaces the rows with the children of a stored record; rows of a read-only collection are disabled. */
export function loadChildRows(fg: FieldsForm, children: ChildCollectionMeta[], rec: RecordBase & Record<string, unknown>): void {
  for (const c of children) {
    const arr = childArray(fg, c.name);
    if (!arr) continue;
    arr.clear({ emitEvent: false });
    const items = Array.isArray(rec[c.name]) ? (rec[c.name] as Record<string, unknown>[]) : [];
    for (const item of items) {
      const row = rowGroup(c.fields);
      row.reset({ id: item['id'] ?? null, ...formValue(c.fields, item) }, { emitEvent: false });
      setEditable(row, c.fields, !isCollectionReadOnly(c.name, rec));
      arr.push(row, { emitEvent: false });
    }
  }
}

/**
 * Collection members of a POST/PUT body: kept rows carry their `id`, new rows none. A collection in `skip` (read-only)
 * is left out, which keeps it on the server. A page without children adds no key.
 */
export function childPayload(children: ChildCollectionMeta[], fg: FieldsForm, skip: (name: string) => boolean = () => false): Record<string, unknown> {
  const out: Record<string, unknown> = {};
  for (const c of children) {
    if (skip(c.name)) continue;
    out[c.name] = childArray(fg, c.name).controls.map((row) => {
      const id = row.controls['id']?.value;
      return id == null ? createPayload(c.fields, row) : { id, ...updatePayload(c.fields, row) };
    });
  }
  return out;
}

/** Splits server errors into those at a collection itself (shown above its grid) and the rest. */
export function splitCollectionErrors(children: ChildCollectionMeta[], errors: FieldError[]): { byCollection: Record<string, string[]>; rest: FieldError[] } {
  const byCollection: Record<string, string[]> = {};
  const rest: FieldError[] = [];
  for (const e of errors) {
    if (e.field && children.some((c) => c.name === e.field)) (byCollection[e.field] ??= []).push(e.message);
    else rest.push(e);
  }
  return { byCollection, rest };
}

/**
 * Editable collection (design D11): a table from `md`, cards below. `Add` appends an empty row, `Remove` drops one.
 * Only one layout is in the DOM at a time, so ids and test ids stay unique per row.
 */
@Component({
  selector: 'karu-child-grid',
  imports: [ReactiveFormsModule, FormFields],
  template: `
    @let c = collection();
    @let ro = readOnly();
    <section [attr.data-testid]="'child-grid-' + c.name" [attr.data-readonly]="ro" class="rounded-card border border-line bg-surface p-4">
      <h2 class="text-base font-semibold">{{ c.label.text }}</h2>
      @if (errors().length) {
        <ul role="alert" [attr.data-testid]="'child-errors-' + c.name" class="mt-2 rounded-card border border-danger bg-danger-soft p-3 text-sm text-danger">
          @for (e of errors(); track $index) {
            <li>{{ e }}</li>
          }
        </ul>
      }
      @if (wide()) {
        <table class="mt-3 w-full table-fixed">
          <tbody>
            @for (row of array().controls; track row; let i = $index) {
              <tr data-testid="child-row" class="border-b border-line align-top">
                <td class="py-2 pr-2">
                  <karu-form-fields [sections]="sections()" [form]="row" [submitted]="submitted()" [idPrefix]="c.name + '-' + i + '-'" />
                </td>
                <td class="w-28 py-2 text-right">
                  @if (!ro) {
                    <button type="button" data-testid="child-remove" (click)="remove(i)" class="rounded border border-line px-3 py-2 hover:bg-canvas">Remove</button>
                  }
                </td>
              </tr>
            }
          </tbody>
        </table>
      } @else {
        <div class="mt-3 flex flex-col gap-3">
          @for (row of array().controls; track row; let i = $index) {
            <article data-testid="child-card" class="rounded-card border border-line p-3">
              <karu-form-fields [sections]="sections()" [form]="row" [submitted]="submitted()" [idPrefix]="c.name + '-' + i + '-'" />
              @if (!ro) {
                <button type="button" data-testid="child-remove" (click)="remove(i)" class="mt-3 rounded border border-line px-3 py-2 hover:bg-canvas">Remove</button>
              }
            </article>
          }
        </div>
      }
      @if (!ro) {
        <button type="button" [attr.data-testid]="'child-add-' + c.name" (click)="add()" class="mt-3 rounded border border-primary-600 px-3 py-2 font-medium text-primary-700 hover:bg-primary-50">Add</button>
      }
    </section>
  `,
})
export class ChildGrid {
  readonly collection = input.required<ChildCollectionMeta>();
  /** The collection's rows in the page form (see `addChildControls`). */
  readonly array = input.required<FormArray<FieldsForm>>();
  /** The shown record; its `_readOnly` / `_actions` decide whether the grid is editable. Null on a create page. */
  readonly record = input<RecordBase | null>(null);
  readonly submitted = input(false);
  /** Server messages at the collection itself (e.g. a 409), shown above the grid. */
  readonly errors = input<string[]>([]);

  protected readonly wide = signal(false);

  constructor() {
    const mq = window.matchMedia('(min-width: 768px)');
    this.wide.set(mq.matches);
    const on = () => this.wide.set(mq.matches);
    mq.addEventListener('change', on);
    inject(DestroyRef).onDestroy(() => mq.removeEventListener('change', on));
  }

  protected readOnly = () => isCollectionReadOnly(this.collection().name, this.record());
  protected sections = computed(() => singleSection(this.collection().fields));

  add() {
    const row = rowGroup(this.collection().fields);
    setEditable(row, this.collection().fields, true);
    this.array().push(row);
  }

  remove(index: number) {
    this.array().removeAt(index);
  }
}
