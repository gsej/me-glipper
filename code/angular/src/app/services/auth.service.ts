import { Injectable, inject, signal } from '@angular/core';
import { ActAsService } from './act-as.service';
import { SettingsService } from '../settings/settings.service';

/**
 * Signing in and out through Keycloak. The API does the work and sets an HttpOnly session
 * cookie, so this only navigates to it and tracks whether the API has refused us.
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly apiUrl = inject(SettingsService).settings.apiUrl;

  /**
   * The cookie only works when the API shares the frontend's origin (apiUrl ''), as it does
   * when deployed. Local development uses
   * an API key instead (see apiInterceptor).
   */
  readonly canSignIn = this.apiUrl === '';

  private readonly signedOutSignal = signal(false);
  /** True once the API has answered 401: no session, or an expired one. */
  readonly signedOut = this.signedOutSignal.asReadonly();

  constructor() {
    // The API key that earlier versions kept here; nothing uses it now.
    localStorage.removeItem('api_key');
  }

  markSignedOut(): void {
    this.signedOutSignal.set(true);
  }

  signIn(): void {
    localStorage.removeItem(ActAsService.storageKey);
    location.assign(`${this.apiUrl}/api/auth/login`);
  }

  signOut(): void {
    localStorage.removeItem(ActAsService.storageKey);
    location.assign(`${this.apiUrl}/api/auth/logout`);
  }
}
