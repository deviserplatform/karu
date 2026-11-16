import { Type, inject } from '@angular/core';
import { Router, Routes, UrlTree } from '@angular/router';
import { AppMeta } from '../core/metadata';
import { DetailTemplate } from './detail-template';
import { FormTemplate } from './form-template';
import { ListTemplate } from './list-template';
import { UnknownTemplate } from './unknown-template';
import { MyApprovalsTemplate } from './my-approvals';
import { MyNotificationsTemplate } from './my-notifications';
import { ReportTemplate } from './report-template';

/** Compiled layout templates, picked by name from metadata. */
export const TEMPLATES: Record<string, Type<unknown>> = {
  list: ListTemplate,
  form: FormTemplate,
  detail: DetailTemplate,
  approvals: MyApprovalsTemplate,
  notifications: MyNotificationsTemplate,
  report: ReportTemplate,
};

/**
 * Routes built at runtime from the page list in metadata. The route data `page` binds to the template input, and a
 * detail route's `:id` to its `id` input. Pages arrive List, Create, Detail, so `.../new` matches before `.../:id`.
 */
export function buildRoutes(meta: AppMeta): Routes {
  return [
    ...meta.pages.map((p) => ({
      path: p.route,
      component: TEMPLATES[p.template] ?? UnknownTemplate,
      data: { page: p },
      title: p.title.text,
    })),
    { path: '', pathMatch: 'full' as const, redirectTo: startRedirect(meta) },
    { path: '**', component: UnknownTemplate, data: { page: null } },
  ];
}

/**
 * The `''` route's redirect (design D10): the start route parsed as a URL, so a `?view=<View>` in it survives as a
 * query parameter instead of being read as part of the path.
 */
export function startRedirect(meta: AppMeta): () => UrlTree {
  return () => inject(Router).parseUrl('/' + meta.startRoute);
}
