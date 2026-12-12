import { Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import { SettingsService } from '../../settings/settings.service';
import { UserDetails } from '../../services/current-user.service';

/** A user's dosing interval for one medication (null means the medication's default). */
export interface UserMedicationSetting {
  medicationName: string;
  defaultDosingIntervalDays: number;
  dosingIntervalDays: number | null;
}

/** The admin-only /api/users endpoints (the API answers 403 for anyone else). */
@Injectable({ providedIn: 'root' })
export class AdminUsersService {
  private baseUrl: string;

  constructor(
    private http: HttpClient,
    settingsService: SettingsService,
  ) {
    this.baseUrl = `${settingsService.settings.apiUrl}/api/users`;
  }

  getAll(): Observable<UserDetails[]> {
    return this.http.get<UserDetails[]>(this.baseUrl);
  }

  update(userId: string, isAdmin: boolean): Observable<UserDetails> {
    return this.http.put<UserDetails>(`${this.baseUrl}/${encodeURIComponent(userId)}`, { isAdmin });
  }

  getMedications(userId: string): Observable<UserMedicationSetting[]> {
    return this.http.get<UserMedicationSetting[]>(`${this.userUrl(userId)}/medications`);
  }

  /** Saves a positive whole-day override, or null to use the medication's default. */
  saveDosingInterval(
    userId: string,
    medicationName: string,
    dosingIntervalDays: number | null,
  ): Observable<void> {
    return this.http.put<void>(
      `${this.userUrl(userId)}/medications/${encodeURIComponent(medicationName)}/dosing-interval`,
      { dosingIntervalDays },
    );
  }

  /** Makes managerId manage managedId; returns the manager. */
  addManages(managerId: string, managedId: string): Observable<UserDetails> {
    return this.http.put<UserDetails>(this.managesUrl(managerId, managedId), null);
  }

  /** Stops managerId managing managedId; returns the manager. */
  removeManages(managerId: string, managedId: string): Observable<UserDetails> {
    return this.http.delete<UserDetails>(this.managesUrl(managerId, managedId));
  }

  private managesUrl(managerId: string, managedId: string): string {
    return `${this.userUrl(managerId)}/manages/${encodeURIComponent(managedId)}`;
  }

  private userUrl(userId: string): string {
    return `${this.baseUrl}/${encodeURIComponent(userId)}`;
  }
}
