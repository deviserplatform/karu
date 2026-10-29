import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

// Shapes of GET /api/metadata (design §11). Labels are {key, text}; the renderer shows `text`.
export interface Label {
  key: string;
  text: string;
}
export type FieldType = 'string' | 'int' | 'decimal' | 'enum' | 'date' | 'datetime' | 'bool' | 'ref';
export interface FieldMeta {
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
  /** e.g. /api/data/catalogue/Product */
  dataEndpoint: string;
  // list
  columns?: FieldMeta[];
  actions?: ActionMeta[];
  defaultSort?: { field: string; dir: 'asc' | 'desc' };
  // form
  fields?: FieldMeta[];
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
