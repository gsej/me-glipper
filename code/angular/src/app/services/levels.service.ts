import { Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import { SettingsService } from '../settings/settings.service';

/**
 * Below this an amount is treated as effectively zero. Amounts are shown to 2 decimal places,
 * so anything under this already displays as 0.00 mg. Used by the overview's charts.
 */
export const EFFECTIVELY_ZERO_MG = 0.005;

export interface DrugLevelSeries {
  medicationName: string;
  // First-order absorption (Bateman) model.
  amountsMg: number[];
}

export interface LevelSeriesResponse {
  // One of the times: points up to it are history, later ones a projection assuming no further
  // doses.
  now: string;
  // Shared x-axis (ISO timestamps); each series' amountsMg aligns to it element-for-element.
  times: string[];
  series: DrugLevelSeries[];
}

export interface NextDose {
  medicationName: string;
  intervalDays: number;
  // ISO timestamps (UTC).
  lastTakenAt: string;
  lastDoseAmountMg: number;
  nextDueAt: string;
  // When the user paused the medication (ISO, UTC), or null when it isn't paused.
  pausedAt: string | null;
}

export interface NextDosesResponse {
  // Only medications currently being taken (see the API's NextDoseRules); paused ones are
  // included, with pausedAt set.
  nextDoses: NextDose[];
}

@Injectable({
  providedIn: 'root',
})
export class LevelsService {
  private apiUrl: string;

  constructor(
    private http: HttpClient,
    settingsService: SettingsService,
  ) {
    this.apiUrl = settingsService.settings.apiUrl;
  }

  getSeries(): Observable<LevelSeriesResponse> {
    return this.http.get<LevelSeriesResponse>(`${this.apiUrl}/api/levels/series`);
  }

  getNextDoses(): Observable<NextDosesResponse> {
    return this.http.get<NextDosesResponse>(`${this.apiUrl}/api/levels/next-doses`);
  }
}
