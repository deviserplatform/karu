import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

// Shapes of GET /api/metadata (design §11). Labels are {key, text}; the renderer shows `text`.
export interface Label {
  key: string;
  text: string;
}
export type FieldType = 'string' | 'int' | 'decimal' | 'enum' | 'date' | 'datetime' | 'bool' | 'ref';
/** User filter operators (ui-metadata: ops by type, `isNull` only for optional fields). */
export type FilterOp = 'contains' | 'startsWith' | 'eq' | 'ne' | 'lt' | 'le' | 'gt' | 'ge' | 'isNull';
export interface FieldMeta {
  /** Field name; on query list pages a column's field is a path such as `brand.name`, read as a whole key. */
  field: string;
  label: Label;
  type: FieldType;
  required?: boolean;
  min?: number | string;
  max?: number | string;
  minLength?: number;
  maxLength?: number;
  scale?: number;
  values?: { value: string; label: Label }[];
  sortable?: boolean;
  /** Reference form fields only: the target's lookup endpoint, e.g. /api/lookup/catalogue/Brand. */
  lookup?: string;
  /** Filters only: the operators offered for this field. */
  ops?: FilterOp[];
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
}
export interface ActionMeta {
  name: string;
  label: Label;
  /** Name of the page the action opens. */
  page: string;
}
export interface PageMeta {
  name: string;
  template: string;
  route: string;
  title: Label;
  isDefault: boolean;
  entity: string;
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
  // form and detail
  fields?: FieldMeta[];
  /** Fields grouped in order; absent means one untitled section with `fields`. */
  sections?: SectionMeta[];
  /** Detail pages: name of the entity's list page. */
  listPage?: string;
}
export interface NavGroup {
  label: Label;
  items: { label: Label; page: string }[];
}
export interface AppMeta {
  app: { name: string; label: Label };
  modelCommit: string;
  navigation: NavGroup[];
  startRoute: string;
  pages: PageMeta[];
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

/** Footer stamp: first 12 characters of the commit, plus `-dirty` when present. */
export function shortCommit(commit: string | undefined | null): string {
  if (!commit) return '';
  const dirty = commit.endsWith('-dirty');
  const sha = dirty ? commit.slice(0, -'-dirty'.length) : commit;
  return sha.slice(0, 12) + (dirty ? '-dirty' : '');
}
