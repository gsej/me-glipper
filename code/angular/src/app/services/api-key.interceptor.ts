import { HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { ApiKeyService } from './api-key.service';
import { ActAsService } from './act-as.service';
import { SettingsService } from '../settings/settings.service';

/**
 * Attaches the x-api-key header to requests aimed at the API, plus X-Act-As while acting as a
 * managed user. Only requests under the configured API base URL's /api/ path get them.
 */
export const apiKeyInterceptor: HttpInterceptorFn = (req, next) => {
  const apiUrl = inject(SettingsService).settings.apiUrl;
  const apiKeyService = inject(ApiKeyService);
  const actAs = inject(ActAsService).get();

  // Requests to the API are `${apiUrl}/api/...`: absolute when the API is on another
  // origin, relative ('/api/...') when it shares the frontend's origin (apiUrl '').
  if (req.url.startsWith(`${apiUrl}/api/`)) {
    const headers: Record<string, string> = { 'x-api-key': apiKeyService.get() ?? '' };
    if (actAs) {
      headers['x-act-as'] = actAs;
    }
    req = req.clone({ setHeaders: headers });
  }

  return next(req);
};
