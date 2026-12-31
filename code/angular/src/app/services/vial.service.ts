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
  // How much medication is left (mg): reduced by each dose drawn from the vial, and editable.
  // May be negative if more has been recorded than the vial was made up with.
  remainingMg: number;
  // An optional free-text note (e.g. where the vial came from), or null.
  notes: string | null;
  // An optional free-text description to help identify the vial (need not be unique), or null.
  description: string | null;
  // True when the vial had no effect: doses drawn from it are left out of the charts.
  ineffective: boolean;
}

/** A vial's contents, start date and note/description, as entered when starting or correcting it. */
export interface VialContents {
  initialAmountMg: number;
  initialVolumeMl: number;
  // yyyy-MM-dd.
  startedOn: string;
  // Blank or null for no note.
  notes: string | null;
  // Blank or null for no description.
  description: string | null;
}

/** A correction to a vial: its contents and start date, and how much is left (0 or more). */
export interface VialCorrection extends VialContents {
  remainingMg: number;
}

/** The kinds of change recorded in a vial's history. */
export type VialEventType = 'Started' | 'DoseDrawn' | 'RemainingSet' | 'Corrected' | 'Finished';

/**
 * One change to a vial. Which of the optional values are set depends on the type: Started and
 * Corrected carry the vial's contents, start date, note and description (after the change); DoseDrawn the
 * dose (amountMg); RemainingSet the new remaining amount (amountMg); Finished the date.
 * A deleted dose is treated as never taken, so its DoseDrawn event is removed; likewise the
 * Finished event of a reopened vial.
 */
export interface VialEvent {
  vialEventId: number;
  vialId: string;
  eventType: VialEventType;
  // UTC: the dose's taken-at time for DoseDrawn, else when the change was recorded.
  occurredAt: string;
  doseId: string | null;
  amountMg: number | null;
  initialAmountMg: number | null;
  initialVolumeMl: number | null;
  // yyyy-MM-dd.
  startedOn: string | null;
  notes: string | null;
  finishedOn: string | null;
  description: string | null;
}

/** A vial with its history: Started first, then the other changes in the order they occurred. */
export interface VialHistory {
  vial: Vial;
  events: VialEvent[];
}

/**
 * How much was left in the vial after each event, worked out in order: the starting amount,
 * less each dose drawn, reset by each RemainingSet. Corrections and finishing don't change it.
 * Null until a Started event (there always is one, first).
 */
export function remainingAfterEachEvent(events: VialEvent[]): (number | null)[] {
  let remaining: number | null = null;
  return events.map((event) => {
    switch (event.eventType) {
      case 'Started':
        remaining = event.initialAmountMg;
        break;
      case 'DoseDrawn':
        remaining = remaining === null || event.amountMg === null ? remaining : remaining - event.amountMg;
        break;
      case 'RemainingSet':
        remaining = event.amountMg;
        break;
    }
    return remaining;
  });
}

// U-100 insulin syringes: 100 units = 1 ml.
const UNITS_PER_ML = 100;

/** A vial's concentration in mg/ml. */
export function vialConcentrationMgPerMl(
  vial: Pick<Vial, 'initialAmountMg' | 'initialVolumeMl'>,
): number {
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

/** The ml left in a vial (its remaining mg at its concentration), or null without a usable concentration. */
export function remainingMl(vial: Vial): number | null {
  const concentration = vialConcentrationMgPerMl(vial);
  return concentration > 0 && isFinite(concentration) ? vial.remainingMg / concentration : null;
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

  // Fires after a vial is started, corrected, finished or reopened, so other pages showing
  // vial-based amounts can reload.
  private vialsChangedSubject = new Subject<void>();
  public vialsChanged$ = this.vialsChangedSubject.asObservable();

  constructor(
    private http: HttpClient,
    settingsService: SettingsService,
  ) {
    this.apiUrl = settingsService.settings.apiUrl;
  }

  /**
   * The user's active vials. Medications with no active vial are left out. Saving or deleting a
   * dose changes a vial's remaining amount, so reload after DoseService.dosesChanged$ too.
   */
  getVials(): Observable<Vial[]> {
    return this.http.get<Vial[]>(`${this.apiUrl}/api/vials`);
  }

  /**
   * All the user's vials, active and finished, with their history: active vials first, then
   * finished ones, most recently started first.
   */
  getHistory(): Observable<VialHistory[]> {
    return this.http.get<VialHistory[]>(`${this.apiUrl}/api/vials/history`);
  }

  /** Starts a new vial of a medication. Fails with 409 if one is already active. */
  startVial(medicationName: string, contents: VialContents): Observable<Vial> {
    return this.http
      .post<Vial>(`${this.apiUrl}/api/vials`, { medicationName, ...contents })
      .pipe(tap(() => this.vialsChangedSubject.next()));
  }

  /** Corrects a vial's contents, start date, note, description and remaining amount. */
  updateVial(vialId: string, correction: VialCorrection): Observable<void> {
    return this.http
      .put<void>(`${this.apiUrl}/api/vials/${encodeURIComponent(vialId)}`, correction)
      .pipe(tap(() => this.vialsChangedSubject.next()));
  }

  /** Marks a vial ineffective (its doses are left out of the charts) or effective again. */
  setVialIneffective(vialId: string, ineffective: boolean): Observable<void> {
    return this.http
      .put<void>(`${this.apiUrl}/api/vials/${encodeURIComponent(vialId)}/ineffective`, { ineffective })
      .pipe(tap(() => this.vialsChangedSubject.next()));
  }

  /** Marks a vial finished on a date (yyyy-MM-dd), so the medication has no active vial. */
  finishVial(vialId: string, finishedOn: string): Observable<void> {
    return this.http
      .post<void>(`${this.apiUrl}/api/vials/${encodeURIComponent(vialId)}/finish`, { finishedOn })
      .pipe(tap(() => this.vialsChangedSubject.next()));
  }

  /**
   * Makes a finished vial active again, as if it had never been finished. Fails with 409 if
   * another vial of the medication is active.
   */
  reopenVial(vialId: string): Observable<void> {
    return this.http
      .post<void>(`${this.apiUrl}/api/vials/${encodeURIComponent(vialId)}/reopen`, {})
      .pipe(tap(() => this.vialsChangedSubject.next()));
  }
}
