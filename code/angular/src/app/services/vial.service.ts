import { Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable, Subject } from 'rxjs';
import { tap } from 'rxjs/operators';
import { SettingsService } from '../settings/settings.service';

/**
 * The user's current vial of a medication: how much medication (mg) in how much liquid (ml),
 * and the date it was started.
 */
export interface Vial {
  medicationName: string;
  initialAmountMg: number;
  initialVolumeMl: number;
  // A calendar date, yyyy-MM-dd (no time or timezone).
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

  // Fires after a vial is saved, so other pages showing vial-based amounts can reload.
  private vialsChangedSubject = new Subject<void>();
  public vialsChanged$ = this.vialsChangedSubject.asObservable();

  constructor(
    private http: HttpClient,
    settingsService: SettingsService,
  ) {
    this.apiUrl = settingsService.settings.apiUrl;
  }

  /** The user's vials. Medications with no vial saved are left out. */
  getVials(): Observable<Vial[]> {
    return this.http.get<Vial[]>(`${this.apiUrl}/api/vials`);
  }

  /** Sets the user's vial of a medication, replacing any they already have. */
  saveVial(vial: Vial): Observable<void> {
    return this.http.put<void>(
      `${this.apiUrl}/api/vials/${encodeURIComponent(vial.medicationName)}`,
      {
        initialAmountMg: vial.initialAmountMg,
        initialVolumeMl: vial.initialVolumeMl,
        startedOn: vial.startedOn,
      },
    ).pipe(tap(() => this.vialsChangedSubject.next()));
  }
}
