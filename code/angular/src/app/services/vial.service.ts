import { Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable, Subject } from 'rxjs';
import { tap } from 'rxjs/operators';
import { SettingsService } from '../settings/settings.service';

/**
 * A user's vial of a medication: how much medication (mg) in how much liquid (ml), the date it
 * was started and, once used up, the date it was finished. At most one vial of a medication is
 * active (not finished) at a time.
 */
export interface Vial {
  vialId: string;
  medicationName: string;
  initialAmountMg: number;
  initialVolumeMl: number;
  // Calendar dates, yyyy-MM-dd (no time or timezone). finishedOn is null while active.
  startedOn: string;
  finishedOn: string | null;
}

/** A vial's contents and start date, as entered when starting or correcting it. */
export interface VialContents {
  initialAmountMg: number;
  initialVolumeMl: number;
  // yyyy-MM-dd.
  startedOn: string;
}

// U-100 insulin syringes: 100 units = 1 ml.
const UNITS_PER_ML = 100;

/** A vial's concentration in mg/ml. */
export function vialConcentrationMgPerMl(vial: Vial): number {
  return vial.initialAmountMg / vial.initialVolumeMl;
}

/**
 * The ml to draw from a vial for a dose (dose mg / concentration), or null without a positive
 * dose or a usable concentration. The one place this is worked out, so what is shown and what
 * is later taken off the vial can't drift apart.
 */
export function drawMl(vial: Vial, doseMg: number | null): number | null {
  const concentration = vialConcentrationMgPerMl(vial);
  if (doseMg == null || !(doseMg > 0) || !(concentration > 0) || !isFinite(concentration)) {
    return null;
  }
  return doseMg / concentration;
}

/** A volume in U-100 syringe units. */
export function drawUnits(ml: number): number {
  return ml * UNITS_PER_ML;
}

@Injectable({
  providedIn: 'root',
})
export class VialService {
  private apiUrl: string;

  // Fires after a vial is started, corrected or finished, so other pages showing vial-based
  // amounts can reload.
  private vialsChangedSubject = new Subject<void>();
  public vialsChanged$ = this.vialsChangedSubject.asObservable();

  constructor(
    private http: HttpClient,
    settingsService: SettingsService,
  ) {
    this.apiUrl = settingsService.settings.apiUrl;
  }

  /** The user's active vials. Medications with no active vial are left out. */
  getVials(): Observable<Vial[]> {
    return this.http.get<Vial[]>(`${this.apiUrl}/api/vials`);
  }

  /** Starts a new vial of a medication. Fails with 409 if one is already active. */
  startVial(medicationName: string, contents: VialContents): Observable<Vial> {
    return this.http
      .post<Vial>(`${this.apiUrl}/api/vials`, { medicationName, ...contents })
      .pipe(tap(() => this.vialsChangedSubject.next()));
  }

  /** Corrects a vial's contents and start date. */
  updateVial(vialId: string, contents: VialContents): Observable<void> {
    return this.http
      .put<void>(`${this.apiUrl}/api/vials/${encodeURIComponent(vialId)}`, contents)
      .pipe(tap(() => this.vialsChangedSubject.next()));
  }

  /** Marks a vial finished on a date (yyyy-MM-dd), so the medication has no active vial. */
  finishVial(vialId: string, finishedOn: string): Observable<void> {
    return this.http
      .post<void>(`${this.apiUrl}/api/vials/${encodeURIComponent(vialId)}/finish`, { finishedOn })
      .pipe(tap(() => this.vialsChangedSubject.next()));
  }
}
