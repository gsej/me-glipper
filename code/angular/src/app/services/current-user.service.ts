import { Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import { SettingsService } from '../settings/settings.service';

/** A user as the API returns it (/api/me, and /api/users for admins). */
export interface UserDetails {
  userId: string;
  isAdmin: boolean;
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

  load(): Observable<UserDetails> {
    return this.http.get<UserDetails>(`${this.apiUrl}/api/me`);
  }
}
