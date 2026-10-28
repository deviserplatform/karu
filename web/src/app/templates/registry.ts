import { Type } from '@angular/core';
import { Routes } from '@angular/router';
import { AppMeta } from '../core/metadata';
import { FormTemplate } from './form-template';
import { ListTemplate } from './list-template';
import { UnknownTemplate } from './unknown-template';

/** Compiled layout templates, picked by name from metadata. */
export const TEMPLATES: Record<string, Type<unknown>> = {
  list: ListTemplate,
  form: FormTemplate,
};

/** Routes built at runtime from the page list in metadata. The route data `page` binds to the template input. */
export function buildRoutes(meta: AppMeta): Routes {
  return [
    ...meta.pages.map((p) => ({
      path: p.route,
      component: TEMPLATES[p.template] ?? UnknownTemplate,
      data: { page: p },
      title: p.title.text,
    })),
    { path: '', pathMatch: 'full' as const, redirectTo: meta.startRoute },
    { path: '**', component: UnknownTemplate, data: { page: null } },
  ];
}
