import { provideHttpClient, withFetch } from '@angular/common/http';
import { ApplicationConfig, inject, provideAppInitializer, provideBrowserGlobalErrorListeners } from '@angular/core';
import { Router, provideRouter, withComponentInputBinding } from '@angular/router';
import { MetadataService } from './core/metadata';
import { buildRoutes } from './templates/registry';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideHttpClient(withFetch()),
    // Start with no routes; the real table is built from metadata before first navigation.
    provideRouter([], withComponentInputBinding()),
    provideAppInitializer(async () => {
      // inject() only works before the first await (NG0203 otherwise).
      const md = inject(MetadataService);
      const router = inject(Router);
      const meta = await md.load();
      // On failure the routes stay empty and the shell shows the load error.
      if (meta) router.resetConfig(buildRoutes(meta));
    }),
  ],
};
