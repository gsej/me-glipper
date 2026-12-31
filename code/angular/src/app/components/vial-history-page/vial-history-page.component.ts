import {
  Component,
  ElementRef,
  OnInit,
  ChangeDetectionStrategy,
  Injector,
  ViewChild,
  afterNextRender,
  inject,
} from '@angular/core';
import { CommonModule } from '@angular/common';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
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
 * most recently started first. Each card shows the vial's contents, description, note and how long it has
 * been (or was) in use, and a timeline of the changes made to it (started, each dose drawn,
 * corrections, remaining amount set by hand, finished) with how much was left after each. Active vials are expanded; finished
 * ones are collapsed until tapped, and can be reopened (e.g. if finished by mistake) while the
 * medication has no active vial. Reloads whenever a vial or dose changes.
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
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly injector = inject(Injector);

  history: VialHistory[] = [];
  // How much was left after each event, by vial id, in the same order as its events.
  remaining = new Map<string, (number | null)[]>();
  loaded = false;
  loadError = false;

  // True while a vial is being reopened, and the vial that last failed to reopen, if any.
  reopening = false;
  reopenErrorVialId: string | null = null;

  // The vial whose ineffective flag is being saved, and the vial that last failed, if any.
  settingIneffectiveVialId: string | null = null;
  ineffectiveErrorVialId: string | null = null;

  // The DoseDrawn event to highlight after following a link from the dose history page.
  highlightedDoseId: string | null = null;

  // Vials the user has opened or closed, overriding the default (active open, finished closed).
  private toggled = new Set<string>();

  // A vial (and optionally a dose) to expand and scroll to once the history has loaded.
  private targetVialId: string | null = null;
  private targetDoseId: string | null = null;
  private pendingFocus = false;

  @ViewChild('historyList') private historyList!: ElementRef<HTMLElement>;

  constructor() {
    merge(this.vialService.vialsChanged$, this.doseService.dosesChanged$)
      .pipe(takeUntilDestroyed())
      .subscribe(() => this.load());

    // Links from the dose history page carry the vial and dose to show
    // (?page=vial-history&vial=<id>&dose=<id>). Read them, then clear them so the same
    // link works again next time and the URL only names the page.
    this.route.queryParams.pipe(takeUntilDestroyed()).subscribe((params) => {
      const vialId: string | undefined = params['vial'];
      if (!vialId) {
        return;
      }
      this.targetVialId = vialId;
      this.targetDoseId = params['dose'] ?? null;
      this.pendingFocus = true;
      this.applyPendingFocus();

      Promise.resolve().then(() => {
        if (this.route.snapshot.queryParamMap.get('vial') === vialId) {
          this.router.navigate([], {
            relativeTo: this.route,
            queryParams: { vial: null, dose: null },
            queryParamsHandling: 'merge',
            replaceUrl: true,
          });
        }
      });
    });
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

  /** Whether a medication has an active vial, so none of its finished ones can be reopened. */
  hasActiveVial(medicationName: string): boolean {
    return this.history.some(
      (h) => h.vial.finishedOn === null && h.vial.medicationName === medicationName,
    );
  }

  /** Make a finished vial the medication's active one again, after confirming. */
  onReopen(item: VialHistory): void {
    const { vialId, medicationName } = item.vial;
    if (
      this.reopening ||
      !confirm(
        `Reopen this vial of ${medicationName}? It will be your current vial again. Any doses ` +
          `logged since it was finished won't be taken off it: correct the remaining amount on ` +
          `the Current vial page if needed.`,
      )
    ) {
      return;
    }

    this.reopening = true;
    this.reopenErrorVialId = null;
    this.vialService.reopenVial(vialId).subscribe({
      // The list reloads through vialsChanged$. Active vials are open by default, so forget
      // that this one was opened by hand or it would now be closed.
      next: () => {
        this.reopening = false;
        this.toggled.delete(vialId);
      },
      error: (error) => {
        console.error('Error reopening vial:', error);
        this.reopening = false;
        this.reopenErrorVialId = vialId;
        // 409: the vials were changed elsewhere (e.g. on another device); show them as they are.
        if (error.status === 409) {
          this.load();
        }
      },
    });
  }

  /** Mark a vial ineffective (its doses are left out of the charts) or effective again. */
  onToggleIneffective(item: VialHistory): void {
    const { vialId, ineffective } = item.vial;
    if (this.settingIneffectiveVialId) {
      return;
    }
    this.settingIneffectiveVialId = vialId;
    this.ineffectiveErrorVialId = null;
    this.vialService.setVialIneffective(vialId, !ineffective).subscribe({
      // The list reloads through vialsChanged$.
      next: () => (this.settingIneffectiveVialId = null),
      error: (error) => {
        console.error('Error updating vial:', error);
        this.settingIneffectiveVialId = null;
        this.ineffectiveErrorVialId = vialId;
      },
    });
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

  /** Whether an event is the dose draw that was linked to from the dose history page. */
  isHighlighted(event: VialEvent): boolean {
    return event.doseId !== null && event.doseId === this.highlightedDoseId;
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
        this.applyPendingFocus();
      },
      error: (error) => {
        console.error('Error loading vial history:', error);
        this.loadError = true;
      },
    });
  }

  /** Expand the linked vial (if it's the one wanted) and scroll to the linked dose event. */
  private applyPendingFocus(): void {
    if (!this.pendingFocus || !this.loaded || !this.targetVialId) {
      return;
    }
    this.pendingFocus = false;
    const item = this.history.find((h) => h.vial.vialId === this.targetVialId);
    if (!item) {
      return;
    }

    // Force the vial open, whatever its default or the user's previous toggle.
    const byDefault = item.vial.finishedOn === null;
    if (byDefault) {
      this.toggled.delete(item.vial.vialId);
    } else {
      this.toggled.add(item.vial.vialId);
    }

    this.highlightedDoseId =
      this.targetDoseId && item.events.some((e) => e.doseId === this.targetDoseId)
        ? this.targetDoseId
        : null;
    afterNextRender(() => this.scrollToTarget(), { injector: this.injector });
  }

  private scrollToTarget(): void {
    const eventElement = this.highlightedDoseId
      ? document.getElementById(`dose-${this.highlightedDoseId}`)
      : null;
    const vialElement = this.targetVialId ? document.getElementById(`vial-${this.targetVialId}`) : null;
    const target = eventElement ?? vialElement;
    const list = this.historyList?.nativeElement;
    if (!target || !list) {
      return;
    }
    // Scroll only this list: scrollIntoView would also scroll the horizontally translated
    // page strip (during its slide) and shift the app onto a different page.
    const offset =
      target.getBoundingClientRect().top - list.getBoundingClientRect().top + list.scrollTop;
    list.scrollTo({
      top: Math.max(0, offset - (list.clientHeight - target.clientHeight) / 2),
      behavior: 'smooth',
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
