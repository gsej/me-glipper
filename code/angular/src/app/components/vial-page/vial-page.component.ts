import { Component, OnInit, ChangeDetectionStrategy, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import {
  AbstractControl,
  FormBuilder,
  FormsModule,
  ReactiveFormsModule,
  ValidationErrors,
  Validators,
} from '@angular/forms';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { catchError, forkJoin, map, merge, of } from 'rxjs';
import { MedicationService } from '../../services/medication.service';
import { LevelsService } from '../../services/levels.service';
import {
  VialService,
  Vial,
  VialContents,
  vialConcentrationMgPerMl,
} from '../../services/vial.service';
import { DoseService, DoseRecord } from '../../services/dose.service';
import { VialDoseCalculatorComponent } from '../vial-dose-calculator/vial-dose-calculator.component';

/** How the remaining amount is entered: in mg, or as a volume converted to mg. */
export type RemainingEntryMode = 'mg' | 'ml';

const REMAINING_MODE_STORAGE_KEY = 'vial_remaining_entry_mode';

/** The values the form holds: null when an input is blank. */
interface VialValues {
  initialAmountMg: number | null;
  initialVolumeMl: number | null;
  // yyyy-MM-dd.
  startedOn: string | null;
  // Only used with an active vial; a new vial starts full.
  remainingMg: number | null;
  // Null when there is no note.
  notes: string | null;
  // Null when there is no description.
  description: string | null;
}

/**
 * The user's current (active) vial of one medication, chosen from a dropdown: how much
 * medication it was made up with (mg), in how much liquid (ml), the date it was started,
 * (read-only) its age in days, an optional description to help identify it and an optional note
 * (e.g. where it came from). With no active vial, the form starts one; with one, its values
 * and how much is left (reduced by each dose, editable in mg or ml e.g. after a spillage) can be corrected
 * and saved (or reset to the saved values), and it can be marked finished,
 * leaving the medication with no active vial until the next is started.
 * Like the Medication page, the selection follows the URL's `medication` query parameter, so
 * the two pages show the same medication.
 * Below the form, a dose calculator works from the saved vial.
 */
@Component({
  selector: 'app-vial-page',
  imports: [CommonModule, FormsModule, ReactiveFormsModule, VialDoseCalculatorComponent],
  templateUrl: './vial-page.component.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrls: ['./vial-page.component.scss'],
})
export class VialPageComponent implements OnInit {
  private readonly medicationService = inject(MedicationService);
  private readonly levelsService = inject(LevelsService);
  private readonly vialService = inject(VialService);
  private readonly doseService = inject(DoseService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly fb = inject(FormBuilder);

  medications: string[] = [];
  selected = '';
  loadError = false;

  status: 'Started' | 'Saved' | 'Finished' | 'Error' | null = null;
  errorStatusCode: string | null = null;
  saving = false;
  private statusTimer: ReturnType<typeof setTimeout> | undefined;

  /** The unit the remaining amount is entered in (remembered); the other is read-only. */
  remainingMode: RemainingEntryMode = this.loadRemainingMode();

  readonly remainingModes: RemainingEntryMode[] = ['mg', 'ml'];

  form = this.fb.group({
    initialAmountMg: this.fb.control<number | null>(null, [Validators.required, Validators.min(0.001)]),
    initialVolumeMl: this.fb.control<number | null>(null, [Validators.required, Validators.min(0.001)]),
    startedOn: this.fb.control<string | null>(null, [Validators.required, notAfterToday]),
    // Required only with an active vial (see remainingInvalid).
    remainingMg: this.fb.control<number | null>(null, [Validators.min(0)]),
    // The same amount as a volume: never saved, only converted to and from remainingMg.
    remainingMl: this.fb.control<number | null>(null),
    notes: this.fb.control<string | null>(null, [Validators.maxLength(200)]),
    description: this.fb.control<string | null>(null, [Validators.maxLength(200)]),
  });

  // The active vials, by medication name.
  private vials = new Map<string, Vial>();

  // The medication named in the URL, kept until the list has loaded and it can be applied.
  private requested: string | null = null;

  // All doses, most recent first. Loaded (and refreshed after a dose is added) by the
  // History page, which is always rendered, so this page makes no request of its own.
  private doses: DoseRecord[] = [];

  constructor() {
    this.form.valueChanges.pipe(takeUntilDestroyed()).subscribe(() => this.syncRemaining());
    this.doseService.doseRecords$
      .pipe(takeUntilDestroyed())
      .subscribe((doses) => (this.doses = doses));
    // Saving or deleting a dose changes the vial's remaining amount, and a finished vial can be
    // reopened from the Vial history page.
    merge(this.doseService.dosesChanged$, this.vialService.vialsChanged$)
      .pipe(takeUntilDestroyed())
      .subscribe(() => this.refreshVials());
    this.route.queryParams.pipe(takeUntilDestroyed()).subscribe((params) => {
      this.requested = params['medication'] ?? null;
      this.applyRequested();
    });
  }

  ngOnInit(): void {
    forkJoin({
      medications: this.medicationService.getMedications(),
      vials: this.vialService.getVials(),
      // Only used to pick the default selection, so a failure just falls back to the first.
      current: this.levelsService.getNextDoses().pipe(
        map((r) => r.nextDoses.map((d) => d.medicationName)),
        catchError(() => of([] as string[])),
      ),
    }).subscribe({
      next: ({ medications, vials, current }) => {
        this.medications = medications.map((m) => m.name);
        this.vials = new Map(vials.map((v) => [v.medicationName, v]));
        // Default: the first medication currently being taken, else the first in the list.
        this.select(
          this.medications.find((name) => current.includes(name)) ?? this.medications[0] ?? '',
        );
        // A medication named in the URL wins over the default.
        this.applyRequested();
      },
      error: (error) => {
        console.error('Error loading vials:', error);
        this.loadError = true;
      },
    });
  }

  /** The selected medication's active vial (what the calculator works from), or null. */
  get savedVial(): Vial | null {
    return this.vials.get(this.selected) ?? null;
  }

  /** The mg of the most recent dose of the selected medication, or null if there is none. */
  get lastDoseMg(): number | null {
    return this.doses.find((d) => d.medicationName === this.selected)?.doseAmountMg ?? null;
  }

  /** True when an active vial's remaining amount is blank or below 0 (so it can't be saved). */
  get remainingInvalid(): boolean {
    if (!this.savedVial) {
      return false;
    }
    const remaining = toNumber(this.form.getRawValue().remainingMg);
    return remaining === null || remaining < 0;
  }

  /** Choose whether the remaining amount is entered in mg or ml. Leaves both amounts as they are. */
  setRemainingMode(mode: RemainingEntryMode): void {
    if (mode === this.remainingMode) {
      return;
    }
    this.remainingMode = mode;
    // The mg now holds any typed ml, so the ml follows the mg again until more is typed.
    this.form.controls.remainingMl.markAsPristine();
    try {
      localStorage.setItem(REMAINING_MODE_STORAGE_KEY, mode);
    } catch {
      // Not remembered, but still usable.
    }
  }

  /**
   * Keep the remaining mg and ml in step, at the concentration in the form (so they follow edits
   * before they are saved). The mg is worked out from the ml only once the user has typed an ml,
   * so the ml's rounding never shifts the saved mg. Blank when it can't be worked out.
   */
  private syncRemaining(): void {
    const { remainingMg, remainingMl } = this.form.controls;
    const concentration = this.formConcentration;
    if (this.remainingMode === 'ml' && remainingMl.dirty) {
      const ml = toNumber(remainingMl.value);
      const mg = ml === null || concentration === null ? null : Number((ml * concentration).toFixed(4));
      remainingMg.setValue(mg, { emitEvent: false });
    } else {
      const mg = toNumber(remainingMg.value);
      const ml = mg === null || concentration === null ? null : Number((mg / concentration).toFixed(2));
      remainingMl.setValue(ml, { emitEvent: false });
    }
  }

  /** The concentration (mg/ml) of the contents in the form, or null when it can't be worked out. */
  private get formConcentration(): number | null {
    const value = this.form.getRawValue();
    const initialAmountMg = toNumber(value.initialAmountMg);
    const initialVolumeMl = toNumber(value.initialVolumeMl);
    if (initialAmountMg === null || initialVolumeMl === null || !(initialAmountMg > 0) || !(initialVolumeMl > 0)) {
      return null;
    }
    return vialConcentrationMgPerMl({ initialAmountMg, initialVolumeMl });
  }

  private loadRemainingMode(): RemainingEntryMode {
    try {
      return localStorage.getItem(REMAINING_MODE_STORAGE_KEY) === 'ml' ? 'ml' : 'mg';
    } catch {
      return 'mg';
    }
  }

  /** Today's local date, yyyy-MM-dd: the latest start date allowed. */
  get today(): string {
    return toDateInput(new Date());
  }

  /**
   * The vial's age in whole days, from the start date in the form (so it follows edits before
   * they are saved): 0 on the day it was started. Null when the date is blank or in the future.
   */
  get ageDays(): number | null {
    const startedOn = this.form.getRawValue().startedOn;
    if (!startedOn) {
      return null;
    }
    const days = daysBetween(startedOn, this.today);
    return days >= 0 ? days : null;
  }

  /**
   * The values saved for the selected medication. If it has no vial saved, the amounts are
   * blank and the start date is today.
   */
  private get saved(): VialValues {
    const vial = this.vials.get(this.selected);
    return vial
      ? {
          initialAmountMg: vial.initialAmountMg,
          initialVolumeMl: vial.initialVolumeMl,
          startedOn: vial.startedOn,
          remainingMg: vial.remainingMg,
          notes: vial.notes,
          description: vial.description,
        }
      : {
          initialAmountMg: null,
          initialVolumeMl: null,
          startedOn: this.today,
          remainingMg: null,
          notes: null,
          description: null,
        };
  }

  /** True when the inputs differ from the saved values. */
  get changed(): boolean {
    const saved = this.saved;
    const value = this.form.getRawValue();
    return (
      toNumber(value.initialAmountMg) !== saved.initialAmountMg ||
      toNumber(value.initialVolumeMl) !== saved.initialVolumeMl ||
      (value.startedOn || null) !== saved.startedOn ||
      toNumber(value.remainingMg) !== saved.remainingMg ||
      toNotes(value.notes) !== saved.notes ||
      toNotes(value.description) !== saved.description
    );
  }

  /** The dropdown changed: record the choice in the URL. */
  onSelect(name: string): void {
    this.select(name);
    this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { medication: name },
      queryParamsHandling: 'merge',
    });
  }

  /** Put the inputs back to the last saved values. */
  onReset(): void {
    this.form.reset(this.saved);
    this.status = null;
  }

  /** Start a vial, or correct the active one, from the form. */
  onSave(): void {
    if (!this.form.valid || this.remainingInvalid || !this.changed || this.saving) {
      return;
    }
    const value = this.form.getRawValue();
    const medicationName = this.selected;
    const contents: VialContents = {
      initialAmountMg: Number(value.initialAmountMg),
      initialVolumeMl: Number(value.initialVolumeMl),
      startedOn: value.startedOn!,
      notes: toNotes(value.notes),
      description: toNotes(value.description),
    };
    const active = this.savedVial;

    this.saving = true;
    if (active) {
      const correction = { ...contents, remainingMg: Number(value.remainingMg) };
      this.vialService.updateVial(active.vialId, correction).subscribe({
        next: () => this.applySaved({ ...active, ...correction }, 'Saved'),
        error: (error) => this.failed('Error saving vial:', error),
      });
    } else {
      this.vialService.startVial(medicationName, contents).subscribe({
        next: (vial) => this.applySaved(vial, 'Started'),
        error: (error) => {
          this.failed('Error starting vial:', error);
          // 409: a vial was started elsewhere (e.g. on another device); show it.
          if (error.status === 409) {
            this.reloadVials();
          }
        },
      });
    }
  }

  /** Mark the active vial ineffective (or effective again): applied straight away, not with Save. */
  onIneffectiveChange(event: Event): void {
    const active = this.savedVial;
    if (!active) {
      return;
    }
    const checkbox = event.target as HTMLInputElement;
    const ineffective = checkbox.checked;
    this.vialService.setVialIneffective(active.vialId, ineffective).subscribe({
      next: () => {
        this.vials.set(active.medicationName, { ...active, ineffective });
      },
      error: (error) => {
        checkbox.checked = active.ineffective;
        this.failed('Error updating vial:', error);
      },
    });
  }

  /** Mark the active vial finished today, after confirming. */
  onFinish(): void {
    const active = this.savedVial;
    if (!active || this.changed || this.saving) {
      return;
    }
    const name = active.medicationName;
    if (
      !confirm(
        `Mark this vial of ${name} as finished? It will be recorded as finished today, and ` +
          `${name} will have no current vial until you start another.`,
      )
    ) {
      return;
    }

    this.saving = true;
    this.vialService.finishVial(active.vialId, this.today).subscribe({
      next: () => {
        this.saving = false;
        this.vials.delete(active.medicationName);
        if (active.medicationName === this.selected) {
          // No active vial now: back to an empty form for starting the next one.
          this.form.reset(this.saved);
        }
        this.showStatus('Finished', null);
      },
      error: (error) => this.failed('Error finishing vial:', error),
    });
  }

  /** A vial was started or corrected: it is now the medication's saved, active vial. */
  private applySaved(vial: Vial, status: 'Started' | 'Saved'): void {
    this.saving = false;
    this.vials.set(vial.medicationName, vial);
    if (vial.medicationName === this.selected) {
      // The saved values are now what Reset goes back to.
      this.form.reset(this.saved);
    }
    this.showStatus(status, null);
  }

  private failed(message: string, error: { status?: number }): void {
    console.error(message, error);
    this.saving = false;
    this.showStatus('Error', error.status != null ? String(error.status) : 'Unknown');
  }

  /** Reload the active vials and show the selected medication's, discarding unsaved edits. */
  private reloadVials(): void {
    this.vialService.getVials().subscribe({
      next: (vials) => {
        this.vials = new Map(vials.map((v) => [v.medicationName, v]));
        this.form.reset(this.saved);
      },
      error: (error) => console.error('Error loading vials:', error),
    });
  }

  /**
   * Reload the active vials after a dose or vial changed. The form follows the reloaded values
   * unless it has unsaved edits, which are kept as long as they are still for the same vial (so
   * details entered for a new vial can't be saved over one that was reopened meanwhile).
   */
  private refreshVials(): void {
    this.vialService.getVials().subscribe({
      next: (vials) => {
        const edited = this.changed;
        const previousVialId = this.savedVial?.vialId;
        this.vials = new Map(vials.map((v) => [v.medicationName, v]));
        if (!edited || this.savedVial?.vialId !== previousVialId) {
          this.form.reset(this.saved);
        }
      },
      error: (error) => console.error('Error loading vials:', error),
    });
  }

  /** Show a medication's saved values, discarding any unsaved edits. */
  private select(name: string): void {
    this.selected = name;
    this.form.reset(this.saved);
    this.status = null;
  }

  private showStatus(status: 'Started' | 'Saved' | 'Finished' | 'Error', errorStatusCode: string | null): void {
    this.status = status;
    this.errorStatusCode = errorStatusCode;
    clearTimeout(this.statusTimer);
    this.statusTimer = setTimeout(() => (this.status = null), 3000);
  }

  /** Select the medication named in the URL, if it matches one in the list (ignoring case). */
  private applyRequested(): void {
    if (!this.requested) {
      return;
    }
    const match = this.medications.find(
      (name) => name.toLowerCase() === this.requested!.toLowerCase(),
    );
    if (match && match !== this.selected) {
      this.select(match);
    }
  }
}

/** A date input's value is valid only if it is not after today (local time). */
function notAfterToday(control: AbstractControl): ValidationErrors | null {
  const value = control.value as string | null;
  return value && value > toDateInput(new Date()) ? { afterToday: true } : null;
}

/** A local date as a date input's value, yyyy-MM-dd. */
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

/** A note or description input's value, or null when blank (as the API stores it). */
function toNotes(value: string | null | undefined): string | null {
  return value == null || value.trim() === '' ? null : value;
}

/** A number input's value as a number, or null when blank. */
function toNumber(value: number | string | null | undefined): number | null {
  return value === null || value === undefined || value === '' ? null : Number(value);
}
