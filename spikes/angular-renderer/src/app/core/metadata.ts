import { HttpClient } from '@angular/common/http';
import { Injectable, computed, effect, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

// ---- Metadata shapes (spike-only; the final contract is out of scope) ----
export interface Label {
  key: string;
  text: string;
}
export type FieldType = 'string' | 'int' | 'decimal' | 'enum' | 'date' | 'bool' | 'ref';
export interface FieldMeta {
  field: string;
  label: Label;
  type: FieldType;
  required?: boolean;
  readOnly?: boolean;
  min?: number | string;
  max?: number | string;
  minLength?: number;
  maxLength?: number;
  pattern?: string;
  patternMessage?: Label;
  scale?: number;
  values?: { value: string; label: Label }[];
  ref?: { entity: string; lookup: string };
  sortable?: boolean;
  cssClass?: string;
  ops?: string[];
}
export interface ActionMeta {
  command: string;
  label: Label;
}
export interface Condition {
  field?: string;
  op?: string;
  value?: unknown;
  all?: Condition[];
  any?: Condition[];
  not?: Condition;
}
export interface SectionMeta {
  title: Label;
  fields?: FieldMeta[];
  grid?: { child: string; entity: string; columns: FieldMeta[] };
  visibleWhen?: Condition;
}
export interface PageMeta {
  name: string;
  template: string;
  route: string;
  title: Label;
  isDefault: boolean;
  entity: string;
  // list
  query?: string;
  columns?: FieldMeta[];
  userFilters?: FieldMeta[];
  actions?: ActionMeta[];
  defaultSort?: { field: string; dir: 'asc' | 'desc' };
  pageSize?: number;
  rowLink?: string | null;
  // form
  sections?: SectionMeta[];
}
export interface AppMeta {
  app: { title: Label };
  navigation: { page: string; label: Label }[];
  pages: Record<string, PageMeta>;
}
export interface FieldError {
  field: string | null;
  message: string;
}

@Injectable({ providedIn: 'root' })
export class MetadataService {
  private http = inject(HttpClient);
  readonly meta = signal<AppMeta | null>(null);
  async load(): Promise<AppMeta> {
    const m = await firstValueFrom(this.http.get<AppMeta>('/api/metadata'));
    this.meta.set(m);
    return m;
  }
  page(name: string): PageMeta | undefined {
    return this.meta()?.pages[name];
  }
}

// ---- Session: role, theme, language. All switch at runtime, no reload. ----
@Injectable({ providedIn: 'root' })
export class SessionService {
  private http = inject(HttpClient);
  readonly role = signal<'Sales' | 'Manager'>((localStorage.getItem('karu.role') as 'Sales' | 'Manager') ?? 'Sales');
  readonly theme = signal<string>(localStorage.getItem('karu.theme') ?? 'default');
  readonly lang = signal<string>(localStorage.getItem('karu.lang') ?? 'en');
  readonly dict = signal<Record<string, string>>({});
  readonly themes = signal<string[]>(['default']);
  readonly headers = computed(() => ({ 'X-Role': this.role() }));

  constructor() {
    effect(() => localStorage.setItem('karu.role', this.role()));
    effect(() => {
      const t = this.theme();
      localStorage.setItem('karu.theme', t);
      applyTheme(t);
    });
    effect(() => {
      const l = this.lang();
      localStorage.setItem('karu.lang', l);
      document.documentElement.lang = l;
      this.http.get<Record<string, string>>(`/api/i18n/${l}`).subscribe((d) => this.dict.set(d));
    });
    this.http.get<string[]>('/api/themes').subscribe((t) => this.themes.set(t));
  }

  /** ADR-0018: labels arrive as key + fallback text. */
  t(label: Label | undefined | null): string {
    if (!label) return '';
    return this.dict()[label.key] ?? label.text;
  }
}

/** Swap a <link> to /themes/<name>.css. The default theme is the compiled @theme block. */
export function applyTheme(name: string) {
  const id = 'karu-theme';
  let link = document.getElementById(id) as HTMLLinkElement | null;
  if (name === 'default') {
    link?.remove();
    return;
  }
  if (!link) {
    link = document.createElement('link');
    link.id = id;
    link.rel = 'stylesheet';
    document.head.appendChild(link);
  }
  link.href = `/themes/${encodeURIComponent(name)}.css`;
}
