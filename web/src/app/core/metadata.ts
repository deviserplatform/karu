import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

// Shapes of GET /api/metadata (design §11). Labels are {key, text}; the renderer shows `text`.
export interface Label {
  key: string;
  text: string;
}
export type FieldType = 'string' | 'int' | 'decimal' | 'enum' | 'date' | 'datetime' | 'bool' | 'ref' | 'value';
/** User filter operators (ui-metadata: ops by type, `isNull` only for optional fields). */
export type FilterOp = 'contains' | 'startsWith' | 'eq' | 'ne' | 'lt' | 'le' | 'gt' | 'ge' | 'isNull';
export interface FieldMeta {
  /** Field name; on query list pages a column's field is a path such as `brand.name`, read as a whole key. */
  field: string;
  label: Label;
  type: FieldType;
  required?: boolean;
  /**
   * Create, form and detail fields: the field is required while this condition holds on the form's values (it replaces
   * `required`, which is then absent). Evaluated by `core/conditions.ts`; the server enforces it too.
   */
  requiredWhen?: ViewWhere;
  min?: number | string;
  max?: number | string;
  minLength?: number;
  maxLength?: number;
  scale?: number;
  values?: { value: string; label: Label }[];
  sortable?: boolean;
  /** Reference form fields only: the target's lookup endpoint, e.g. /api/lookup/catalogue/Brand. */
  lookup?: string;
  /** Reference query parameters only: the target entity's label, used in the invalid-id message (design D9). */
  targetLabel?: Label;
  /** Filters only: the operators offered for this field. */
  ops?: FilterOp[];
  /** Value-object form/detail fields: ordered part fields. */
  fields?: FieldMeta[];
  /**
   * Detail pages: a field the user cannot edit (state fields, design D10). Its control is disabled and the update
   * body leaves it out.
   */
  readOnly?: boolean;
  /**
   * Form and detail fields: the entity's assigned key (the `id` field). An input when creating a record, read-only when
   * the record exists. Absent on today's runtime.
   */
  key?: boolean;
}
/** A user filter of a list page: a field (path) with its operators. */
export interface FilterMeta extends FieldMeta {
  ops: FilterOp[];
}
/** A block of a form or detail page. `title` is absent or null for the untitled section. */
export interface SectionMeta {
  title?: Label | null;
  /** Field names, each one in the page's `fields`. */
  fields: string[];
  /** `grid` (two columns, the default when absent) or `stacked` (one field per line in a narrow column). */
  layout?: 'grid' | 'stacked';
}
export interface ActionMeta {
  name: string;
  label: Label;
  /** Name of the page the action opens. */
  page: string;
}
/** Intent hint of a record action (ui-overrides `actions`); the renderer treats a missing intent as neutral. */
export type ActionIntent = 'primary' | 'neutral' | 'danger';
/** Names of the standard record actions; every other record action name is a command name. */
export type StandardRecordAction = 'update' | 'delete';
/**
 * A record action of a list or detail page (design D10): `update`, `delete` or a command name, in `_actions` order.
 * Only the actions the caller's roles allow are listed; the record's `_actions` says which are available now.
 */
export interface RecordActionMeta {
  name: StandardRecordAction | string;
  label: Label;
  intent?: ActionIntent;
  /** Ask before running. The renderer confirms every delete regardless. */
  confirm?: boolean;
  /** No button for this action. */
  hidden?: boolean;
  /** Commands with `input`: the dialog's form fields, the body of the command request. */
  input?: FieldMeta[];
}
/** Detail pages: the state field of the entity's first state machine, values in declaration order (design D10). */
export interface StateFieldMeta {
  field: string;
  values: { value: string; label: Label }[];
}
/**
 * What every record and list row may carry (design D8/D10): `_actions` lists the record actions available now.
 * Absent (today's runtime) means: no action buttons, editing stays enabled.
 */
export interface RecordBase {
  id: number | string;
  _actions?: string[];
  _readOnly?: string[];
}
/** One step of an approval definition, with its label (`<feature>.approvals.<Approval>.steps.<Step>`). */
export interface ApprovalStepMeta {
  name: string;
  label: Label;
}
/** An approval definition in an `approvals` block; `detailPage` is absent when the caller may not read the entity. */
export interface ApprovalDefinitionMeta {
  name: string;
  label: Label;
  /** Qualified entity name, as the approval APIs return it (e.g. `Catalogue.Product`). */
  entity: string;
  detailPage?: string;
  steps: ApprovalStepMeta[];
}
/**
 * The server-computed approvals block (design D2) of the My approvals page and of detail pages whose entity has a
 * definition. `decisions` reuse the record action shape, so the input dialog works unchanged; `statuses` label every
 * request, step and assignment status. A detail page appends `/<id>` to `dataEndpoint`.
 */
export interface ApprovalsMeta {
  dataEndpoint: string;
  title: Label;
  columns: FieldMeta[];
  definitions: ApprovalDefinitionMeta[];
  decisions: RecordActionMeta[];
  statuses: { value: string; label: Label }[];
}
/**
 * A view condition in explicit form (design D8): `{ field, op, value }` (no `value` for `isNull`, an array for `in`),
 * `{ all }`, `{ any }` or `{ not }`. Shown for review only; the renderer sends the view name, never the condition.
 */
export type ViewOp = FilterOp | 'in';
export type ViewWhere =
  | { field: string; op: ViewOp; value?: string | number | boolean | (string | number | boolean)[] }
  | { all: ViewWhere[] }
  | { any: ViewWhere[] }
  | { not: ViewWhere };
/** A named filter preset of a list page (design D8), sent to the list endpoint as `view=<name>`. */
export interface ViewMeta {
  name: string;
  label: Label;
  where: ViewWhere;
}
export interface ChildCollectionMeta {
  name: string;
  label: Label;
  entity: string;
  fields: FieldMeta[];
}
export interface RelatedGridMeta {
  title: Label;
  dataEndpoint: string;
  parameter: string;
  columns: FieldMeta[];
}
export interface PageMeta {
  name: string;
  template: string;
  route: string;
  title: Label;
  isDefault: boolean;
  entity?: string;
  /** The approvals block (design D2): on the platform page `karu.MyApprovals` and on detail pages with approvals. */
  approvals?: ApprovalsMeta;
  /** e.g. /api/data/catalogue/Product; a detail page appends `/<id>`; a query list page is /api/list/<feature>/<Page>. */
  dataEndpoint: string;
  // list
  columns?: FieldMeta[];
  actions?: ActionMeta[];
  defaultSort?: { field: string; dir: 'asc' | 'desc' } | null;
  /** Query list pages: the qualified query name, e.g. Catalogue.AllProducts. */
  query?: string;
  /** List pages: name of the page that a row opens (route with `:id`). */
  detailPage?: string;
  /** List pages: user filters, one per `userFilters` item. */
  filters?: FilterMeta[];
  /** Query list pages that declare views: the views in declaration order; absent when the page has none. */
  views?: ViewMeta[];
  /**
   * List and report pages whose query declares parameters: one field per parameter (`field` is the name), sent as
   * `p.<name>`. `required` is set for a required parameter; `lookup` only for a `ref` the caller may read.
   */
  params?: FieldMeta[];
  /** Report pages (template `report`): the most rows the query returns. */
  maxRows?: number;
  // form and detail
  children?: ChildCollectionMeta[];
  related?: RelatedGridMeta[];
  fields?: FieldMeta[];
  /** Fields grouped in order; absent means one untitled section with `fields`. */
  sections?: SectionMeta[];
  /** Detail pages: name of the entity's list page. */
  listPage?: string;
  /** List and detail pages: the record actions the caller's roles allow (design D10). */
  recordActions?: RecordActionMeta[];
  /** Detail pages: the field drawn as a state progress bar. */
  stateField?: StateFieldMeta;
}
/** A navigation item: a page, and optionally one of its views (labelled with the view's label). */
export interface NavItem {
  label: Label;
  page: string;
  /** A view of `page`; the link opens the page's route with `?view=<view>`. */
  view?: string;
}
export interface NavGroup {
  label: Label;
  items: NavItem[];
  /** Optional icon name from the fixed schema vocabulary (see icons.ts). Absent for computed/platform groups. */
  icon?: string;
}
/** The notifications block (design D12): present when the model declares a notification rule. */
export interface NotificationsMeta {
  /** Name of the platform page (`karu.MyNotifications`); its route is the bell's link. */
  page: string;
  unreadEndpoint: string;
  readAllEndpoint: string;
}
export interface AppMeta {
  app: { name: string; label: Label };
  modelCommit: string;
  navigation: NavGroup[];
  /** Route of the first navigation item, e.g. `catalogue/product` or `catalogue/product?view=DraftProducts`. */
  startRoute: string;
  pages: PageMeta[];
  /** Optional: a backend without notification rules sends no block, and the app has no bell. */
  notifications?: NotificationsMeta;
}
export interface FieldError {
  field: string | null;
  code?: string;
  message: string;
}

@Injectable({ providedIn: 'root' })
export class MetadataService {
  private http = inject(HttpClient);
  readonly meta = signal<AppMeta | null>(null);
  /** Set when /api/metadata could not be loaded. */
  readonly loadError = signal<string | null>(null);

  async load(): Promise<AppMeta | null> {
    try {
      const raw = await firstValueFrom(this.http.get<AppMeta>('/api/metadata'));
      // Pages may arrive as a list or as an object keyed by page name.
      const pages: PageMeta[] = Array.isArray(raw.pages) ? raw.pages : Object.values((raw.pages ?? {}) as Record<string, PageMeta>);
      const m = { ...raw, pages, navigation: raw.navigation ?? [] };
      this.meta.set(m);
      return m;
    } catch {
      this.loadError.set('The application model could not be loaded.');
      return null;
    }
  }

  page(name: string): PageMeta | undefined {
    return this.meta()?.pages.find((p) => p.name === name);
  }
}

/** True when the record says which actions it allows (`_actions` present) and `update` is not one of them. */
export function isReadOnlyRecord(rec: RecordBase | Record<string, unknown> | null | undefined): boolean {
  const a = (rec as RecordBase | null | undefined)?._actions;
  return Array.isArray(a) && !a.includes('update');
}

/**
 * `POST /api/command/{feature}/{Command}/{id}` (design D10). `entity` is the page's `entity`, e.g. `catalogue/Product`;
 * its part before the slash is the feature folder name.
 */
export function commandEndpoint(entity: string, command: string, id: number | string): string {
  const feature = entity.split('/')[0];
  return `/api/command/${encodeURIComponent(feature)}/${encodeURIComponent(command)}/${encodeURIComponent(String(id))}`;
}

/** Footer stamp: first 12 characters of the commit, plus `-dirty` when present. */
export function shortCommit(commit: string | undefined | null): string {
  if (!commit) return '';
  const dirty = commit.endsWith('-dirty');
  const sha = dirty ? commit.slice(0, -'-dirty'.length) : commit;
  return sha.slice(0, 12) + (dirty ? '-dirty' : '');
}
