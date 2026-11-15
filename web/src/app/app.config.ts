import { provideHttpClient, withFetch, withInterceptors, withXsrfConfiguration } from '@angular/common/http';
import { ApplicationConfig, inject, provideAppInitializer, provideBrowserGlobalErrorListeners } from '@angular/core';
import { Router, provideRouter, withComponentInputBinding } from '@angular/router';
import { MetadataService } from './core/metadata';
import { SessionService, sessionExpiry } from './core/session';
import { buildRoutes } from './templates/registry';
import { SignIn } from './templates/sign-in';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideHttpClient(
      withFetch(),
      withXsrfConfiguration({ cookieName: 'XSRF-TOKEN', headerName: 'X-XSRF-TOKEN' }),
      withInterceptors([sessionExpiry]),
    ),
    // Start with no routes; the real table is built from metadata before first navigation.
    provideRouter([], withComponentInputBinding()),
    provideAppInitializer(async () => {
      // inject() only works before the first await (NG0203 otherwise).
      const session = inject(SessionService);
      const md = inject(MetadataService);
      const router = inject(Router);
      // The session first (design D11): metadata is computed for the signed-in user's roles.
      await session.load();
      if (session.needsSignIn()) {
        // Access checks on and nobody signed in: every route shows the sign-in page, and no metadata is loaded.
        router.resetConfig([{ path: '**', component: SignIn, title: 'Sign in' }]);
        return;
      }
      const meta = await md.load();
      // On failure the routes stay empty and the shell shows the load error.
      if (meta) router.resetConfig(buildRoutes(meta));
    }),
  ],
};
