import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { tap } from 'rxjs/operators';
import { ActAsService } from './act-as.service';
import { AuthService } from './auth.service';
import { SettingsService } from '../settings/settings.service';

/** The key in the API's appsettings.json, for local development, where signing in isn't possible. */
const LOCAL_API_KEY = 'apikey';

/**
 * For requests aimed at the API: adds X-Act-As while acting as a managed user, and tells
 * AuthService about a 401 so the sign-in screen is shown. The browser's session cookie identifies
 * us, except in local development, which uses an API key. Only requests under the configured API
 * base URL's /api/ path are affected.
 */
export const apiInterceptor: HttpInterceptorFn = (req, next) => {
  const apiUrl = inject(SettingsService).settings.apiUrl;
  const authService = inject(AuthService);
  const actAs = inject(ActAsService).get();

  // Requests to the API are `${apiUrl}/api/...`: absolute when the API is on another
  // origin, relative ('/api/...') when it shares the frontend's origin (apiUrl '').
  if (!req.url.startsWith(`${apiUrl}/api/`)) {
    return next(req);
  }

  const headers: Record<string, string> = {};
  if (!authService.canSignIn) {
    headers['x-api-key'] = LOCAL_API_KEY;
  }
  if (actAs) {
    headers['x-act-as'] = actAs;
  }
  return next(req.clone({ setHeaders: headers })).pipe(
    tap({
      error: (error: HttpErrorResponse) => {
        if (error.status === 401) {
          authService.markSignedOut();
        }
      },
    }),
  );
};
