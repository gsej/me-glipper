import { Component, OnInit, ChangeDetectionStrategy, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { merge } from 'rxjs';
import {
  VialService,
  VialHistory,
  VialEvent,
  vialConcentrationMgPerMl,
  remainingAfterEachEvent,
} from '../../services/vial.service';
import { DoseService } from '../../services/dose.service';

/**
 * Every vial the user has had, of every medication: active vials first, then finished ones,
 * most recently started first. Each card shows the vial's contents, note and how long it has
 * been (or was) in use, and a timeline of the changes made to it (started, each dose drawn,
 * corrections, remaining amount set by hand, finished) with how much was left after each. Active vials are expanded; finished
 * ones are collapsed until tapped. Reloads whenever a vial or dose changes.
 */
@Component({
  selector: 'app-vial-history-page',
  imports: [CommonModule],
  templateUrl: './vial-history-page.component.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrls: ['./vial-history-page.component.scss'],
})
export class VialHistoryPageComponent implements OnInit {
  private readonly vialService = inject(VialService);
  private readonly doseService = inject(DoseService);

  history: VialHistory[] = [];
  // How much was left after each event, by vial id, in the same order as its events.
  remaining = new Map<string, (number | null)[]>();
  loaded = false;
  loadError = false;

  // Vials the user has opened or closed, overriding the default (active open, finished closed).
  private toggled = new Set<string>();

  constructor() {
    merge(this.vialService.vialsChanged$, this.doseService.dosesChanged$)
      .pipe(takeUntilDestroyed())
      .subscribe(() => this.load());
  }

  ngOnInit(): void {
    this.load();
  }

  isExpanded(item: VialHistory): boolean {
    const byDefault = item.vial.finishedOn === null;
    return this.toggled.has(item.vial.vialId) ? !byDefault : byDefault;
  }

  toggle(item: VialHistory): void {
    const id = item.vial.vialId;
    if (this.toggled.has(id)) {
      this.toggled.delete(id);
    } else {
      this.toggled.add(id);
    }
  }

  concentration(item: VialHistory): number {
    return vialConcentrationMgPerMl(item.vial);
  }

  /**
   * Whole days the vial has been in use: from its start date to today while active, or to
   * the date it was finished.
   */
  days(item: VialHistory): number {
    return daysBetween(item.vial.startedOn, item.vial.finishedOn ?? toDateInput(new Date()));
  }

  /** How much was left after an event, or null if it can't be worked out. */
  remainingAfter(item: VialHistory, index: number): number | null {
    return this.remaining.get(item.vial.vialId)?.[index] ?? null;
  }

  /**
   * The date an event is shown at. Starting and finishing are recorded as calendar dates, so
   * those show the date alone; everything else shows when it occurred.
   */
  eventDate(event: VialEvent): { value: string; format: string } {
    if (event.eventType === 'Started' && event.startedOn) {
      return { value: event.startedOn, format: 'd MMM y' };
    }
    if (event.eventType === 'Finished' && event.finishedOn) {
      return { value: event.finishedOn, format: 'd MMM y' };
    }
    return { value: event.occurredAt, format: 'd MMM y, HH:mm' };
  }

  private load(): void {
    this.vialService.getHistory().subscribe({
      next: (history) => {
        this.history = history;
        this.remaining = new Map(
          history.map((h) => [h.vial.vialId, remainingAfterEachEvent(h.events)]),
        );
        this.loaded = true;
        this.loadError = false;
      },
      error: (error) => {
        console.error('Error loading vial history:', error);
        this.loadError = true;
      },
    });
  }
}

/** A local date as yyyy-MM-dd. */
function toDateInput(d: Date): string {
  const pad = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
}

/** Whole calendar days from one yyyy-MM-dd date to another (unaffected by clock changes). */
function daysBetween(from: string, to: string): number {
  const toUtc = (s: string) => {
    const [y, m, d] = s.split('-').map(Number);
    return Date.UTC(y, m - 1, d);
  };
  return Math.round((toUtc(to) - toUtc(from)) / 86_400_000);
}
