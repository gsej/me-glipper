import { Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import { SettingsService } from '../settings/settings.service';

/** A user as the API returns it (/api/me, and /api/users for admins). */
export interface UserDetails {
  userId: string;
  isAdmin: boolean;
  /** The users this user manages (set by an admin). */
  manages: string[];
  /** The users who manage this user. */
  managedBy: string[];
}

/**
 * /api/me: the user the app is acting as, plus the real caller. realUserId is null unless
 * acting as a managed user; canActAs is the real caller's managed users.
 */
export interface MeDetails extends UserDetails {
  realUserId: string | null;
  canActAs: string[];
}

/** Who the API key belongs to, from /api/me. AppComponent loads it once at startup. */
@Injectable({ providedIn: 'root' })
export class CurrentUserService {
  private apiUrl: string;

  constructor(
    private http: HttpClient,
    settingsService: SettingsService,
  ) {
    this.apiUrl = settingsService.settings.apiUrl;
  }

  load(): Observable<MeDetails> {
    return this.http.get<MeDetails>(`${this.apiUrl}/api/me`);
  }
}
