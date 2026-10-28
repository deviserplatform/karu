import { Type } from '@angular/core';
import { Routes } from '@angular/router';
import { AppMeta } from '../core/metadata';
import { FormTemplate } from './form-template';
import { ListTemplate } from './list-template';
import { UnknownTemplate } from './unknown-template';

/** Compiled layout templates, picked by name from metadata (ADR-0008). */
export const TEMPLATES: Record<string, Type<unknown>> = {
  list: ListTemplate,
  form: FormTemplate,
  // The pilot UI YAML calls the order page "detail" although it holds a form.
  // Until the template set is agreed, "detail" renders with the form template.
  detail: FormTemplate,
};

/** Routes built at runtime from the page list in metadata. */
export function buildRoutes(meta: AppMeta): Routes {
  const pages = Object.values(meta.pages);
  const first = meta.navigation[0] ? meta.pages[meta.navigation[0].page]?.route : pages[0]?.route;
  return [
    ...pages.map((p) => ({
      path: p.route,
      component: TEMPLATES[p.template] ?? UnknownTemplate,
      data: { page: p },
      title: p.title.text,
    })),
    { path: '', pathMatch: 'full' as const, redirectTo: first ?? '' },
    { path: '**', component: UnknownTemplate, data: { page: null } },
  ];
}
