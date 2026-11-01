import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, input, output, signal } from '@angular/core';
import { Observable } from 'rxjs';
import { FieldError, RecordActionMeta, RecordBase, commandEndpoint } from '../core/metadata';
import { ConfirmDialog, InputDialog, intentClass } from './action-dialogs';
import { FieldsForm, applyServerErrors, buildForm, createPayload } from './form-fields';

type Rec = RecordBase & Record<string, unknown>;

/** `DELETE /api/data/{feature}/{Entity}/{id}` (data-api: Delete a record); `entity` is the page's `entity`. */
export function deleteEndpoint(entity: string, id: number | string): string {
  const [feature, name] = entity.split('/');
  return `/api/data/${encodeURIComponent(feature)}/${encodeURIComponent(name)}/${encodeURIComponent(String(id))}`;
}

/**
 * What an action ended with. `ok` with the returned record for a command, `record: null` for a delete (204). Otherwise
 * the HTTP status and the server's errors (403 `forbidden`, 409 `notAvailable`/`referenced`, 404, ...). A 422 to an
 * input dialog stays in the dialog and is not emitted.
 */
export type ActionOutcome =
  | { action: RecordActionMeta; ok: true; record: Rec | null }
  | { action: RecordActionMeta; ok: false; status: number; errors: FieldError[] };

const errorsOf = (e: HttpErrorResponse): FieldError[] =>
  Array.isArray(e.error?.errors) && e.error.errors.length ? e.error.errors : [{ field: null, message: e.message }];

/**
 * The record action buttons of a row, card or detail header (design D11, web-renderer: Record action buttons): one
 * button per `recordActions` entry that the record's `_actions` holds and that is not `hidden`, in `recordActions`
 * order, never `update` (a row opens the detail page; the detail page saves with its form). Runs confirm and input
 * dialogs, sends the command or the delete, and emits the outcome. Clicks and keys stop here, so a row does not open.
 */
@Component({
  selector: 'karu-record-actions',
  imports: [ConfirmDialog, InputDialog],
  host: {
    class: 'flex flex-wrap gap-2',
    'data-testid': 'record-actions',
    '(click)': '$event.stopPropagation()',
    '(keydown)': '$event.stopPropagation()',
  },
  template: `
    @for (a of visible(); track a.name) {
      <button
        type="button"
        [attr.data-testid]="'record-action-' + a.name"
        [attr.data-intent]="a.intent ?? 'neutral'"
        [disabled]="busy()"
        [class]="buttonClass(a)"
        (click)="start(a)"
      >{{ a.label.text }}</button>
    }
    @if (confirming(); as a) {
      <karu-confirm-dialog [action]="a" [busy]="busy()" (confirmed)="run(a, {})" (dismissed)="close()" />
    }
    @if (asking(); as a) {
      <karu-input-dialog [action]="a" [form]="inputForm()!" [submitted]="submitted()" [busy]="busy()" [errors]="inputErrors()" (sent)="send(a)" (dismissed)="close()" />
    }
  `,
})
export class RecordActions {
  private http = inject(HttpClient);

  /** The page's `recordActions`; absent: no buttons. */
  readonly actions = input<RecordActionMeta[] | undefined>(undefined);
  /** The row or record; without `_actions` no buttons. */
  readonly record = input<RecordBase | null | undefined>(null);
  /** The page's `entity`, e.g. `catalogue/Product` (feature folder before the slash). */
  readonly entity = input.required<string>();
  readonly placement = input<'row' | 'header'>('row');
  readonly result = output<ActionOutcome>();

  protected busy = signal(false);
  protected confirming = signal<RecordActionMeta | null>(null);
  protected asking = signal<RecordActionMeta | null>(null);
  protected inputForm = signal<FieldsForm | null>(null);
  protected submitted = signal(false);
  protected inputErrors = signal<string[]>([]);

  protected visible = computed(() => {
    const available = this.record()?._actions;
    if (!Array.isArray(available)) return [];
    return (this.actions() ?? []).filter((a) => a.name !== 'update' && !a.hidden && available.includes(a.name));
  });

  protected buttonClass = (a: RecordActionMeta) =>
    'whitespace-nowrap rounded font-medium disabled:opacity-60 ' +
    (this.placement() === 'row' ? 'px-2 py-1 text-xs ' : 'px-3 py-1.5 text-sm ') +
    intentClass(a.intent);

  protected start(a: RecordActionMeta) {
    if (this.busy()) return;
    if (a.input?.length) {
      // The dialog is the confirmation of an action with input.
      this.inputForm.set(buildForm(a.input));
      this.submitted.set(false);
      this.inputErrors.set([]);
      this.asking.set(a);
    } else if (a.confirm || a.name === 'delete') this.confirming.set(a);
    else this.run(a, {});
  }

  protected close() {
    if (this.busy()) return;
    this.confirming.set(null);
    this.asking.set(null);
    this.inputForm.set(null);
  }

  protected send(a: RecordActionMeta) {
    const fg = this.inputForm();
    if (!fg) return;
    this.submitted.set(true);
    this.inputErrors.set([]);
    if (fg.invalid) {
      fg.markAllAsTouched();
      return;
    }
    this.run(a, createPayload(a.input ?? [], fg));
  }

  protected run(a: RecordActionMeta, body: Record<string, unknown>) {
    const id = this.record()?.id;
    if (id === undefined || id === null || this.busy()) return;
    this.busy.set(true);
    const req: Observable<Rec | null> =
      a.name === 'delete'
        ? this.http.delete<null>(deleteEndpoint(this.entity(), id))
        : this.http.post<Rec>(commandEndpoint(this.entity(), a.name, id), body);
    req.subscribe({
      next: (r) => {
        this.busy.set(false);
        this.close();
        this.result.emit({ action: a, ok: true, record: a.name === 'delete' ? null : r });
      },
      error: (e: HttpErrorResponse) => {
        this.busy.set(false);
        const fg = this.inputForm();
        if (e.status === 422 && this.asking() && fg) {
          this.inputErrors.set(applyServerErrors(fg, errorsOf(e)));
          return;
        }
        this.close();
        this.result.emit({ action: a, ok: false, status: e.status, errors: errorsOf(e) });
      },
    });
  }
}
