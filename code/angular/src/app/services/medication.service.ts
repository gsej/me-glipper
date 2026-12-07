import { Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable, Subject } from 'rxjs';
import { shareReplay, tap } from 'rxjs/operators';
import { SettingsService } from '../settings/settings.service';

/** A medication a dose can be recorded against (from the API's Medications table). */
export interface Medication {
  medicationId: number;
  name: string;
  defaultDosingIntervalDays: number;
  // The user's positive whole-day override, or null when the default is used.
  dosingIntervalDays: number | null;
  halfLifeHours: number;
  bioavailability: number;
  tmaxHours: number;
  // Hex colour for the medication's chart, e.g. '#3b82f6'.
  chartColor: string;
  // When the user paused the medication (ISO, UTC), or null when it isn't paused.
  pausedAt: string | null;
}

@Injectable({
  providedIn: 'root',
})
export class MedicationService {
  private apiUrl: string;
  private medications$: Observable<Medication[]> | null = null;

  // Fires after this user's interval changes or they pause/resume, so next-dose views can reload.
  private medicationSettingsChangedSubject = new Subject<void>();
  public medicationSettingsChanged$ =
    this.medicationSettingsChangedSubject.asObservable();

  constructor(
    private http: HttpClient,
    settingsService: SettingsService,
  ) {
    this.apiUrl = settingsService.settings.apiUrl;
  }

  /**
   * The medications and this user's settings, in display order. The list is fetched once and
   * shared by every caller until a setting is saved; a failed fetch is not cached, so the
   * next call tries again.
   */
  getMedications(): Observable<Medication[]> {
    if (!this.medications$) {
      this.medications$ = this.http
        .get<Medication[]>(`${this.apiUrl}/api/medications`)
        .pipe(tap({ error: () => (this.medications$ = null) }), shareReplay(1));
    }
    return this.medications$;
  }

  /** Pauses the medication from now: its next-dose reminder is hidden until resumed or dosed. */
  pauseMedication(medicationName: string): Observable<void> {
    return this.http
      .put<void>(this.pauseUrl(medicationName), null)
      .pipe(tap(() => this.notifySettingsChanged()));
  }

  /** Resumes a paused medication. */
  resumeMedication(medicationName: string): Observable<void> {
    return this.http
      .delete<void>(this.pauseUrl(medicationName))
      .pipe(tap(() => this.notifySettingsChanged()));
  }

  private pauseUrl(medicationName: string): string {
    return `${this.apiUrl}/api/medications/${encodeURIComponent(medicationName)}/pause`;
  }

  /**
   * Drops the cached list and tells next-dose views to reload. Called after this user's settings
   * change, here or elsewhere (e.g. an admin saving their own interval on the Users page).
   */
  notifySettingsChanged(): void {
    this.medications$ = null;
    this.medicationSettingsChangedSubject.next();
  }
}
