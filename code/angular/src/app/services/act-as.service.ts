import { Injectable } from '@angular/core';

/**
 * Who the app is acting as: a user the API key's user manages, kept in localStorage and sent
 * to the API as X-Act-As (see apiKeyInterceptor). Null means the key's own user. Switching
 * reloads the page so every page loads the new user's data from scratch.
 */
@Injectable({ providedIn: 'root' })
export class ActAsService {
  static readonly storageKey = 'act_as';

  get(): string | null {
    return localStorage.getItem(ActAsService.storageKey);
  }

  /** Acts as userId, or as yourself when null, then reloads. */
  switchTo(userId: string | null): void {
    if (userId) {
      localStorage.setItem(ActAsService.storageKey, userId);
    } else {
      localStorage.removeItem(ActAsService.storageKey);
    }
    location.reload();
  }
}
