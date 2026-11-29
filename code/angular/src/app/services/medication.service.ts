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
}

@Injectable({
  providedIn: 'root',
})
export class MedicationService {
  private apiUrl: string;
  private medications$: Observable<Medication[]> | null = null;

  // Fires after this user changes an interval, so next-dose views can reload.
  private dosingIntervalsChangedSubject = new Subject<void>();
  public dosingIntervalsChanged$ =
    this.dosingIntervalsChangedSubject.asObservable();

  constructor(
    private http: HttpClient,
    settingsService: SettingsService,
  ) {
    this.apiUrl = settingsService.settings.apiUrl;
  }

  /**
   * The medications and this user's settings, in display order. The list is fetched once and
   * shared by every caller until an interval is saved; a failed fetch is not cached, so the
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

  /** Saves a positive whole-day override, or null to use the medication's default. */
  saveDosingInterval(
    medicationName: string,
    dosingIntervalDays: number | null,
  ): Observable<void> {
    return this.http
      .put<void>(
        `${this.apiUrl}/api/medications/${encodeURIComponent(medicationName)}/dosing-interval`,
        { dosingIntervalDays },
      )
      .pipe(
        tap(() => {
          this.medications$ = null;
          this.dosingIntervalsChangedSubject.next();
        }),
      );
  }
}
