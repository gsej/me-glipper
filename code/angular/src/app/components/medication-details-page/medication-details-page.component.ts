import {
  Component,
  OnInit,
  ChangeDetectionStrategy,
  inject,
} from '@angular/core';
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
import {
  Medication,
  MedicationService,
} from '../../services/medication.service';

/**
 * Details of one medication, chosen from a dropdown. The reference data comes from the
 * Medications table; the user can save a positive whole-day dosing interval override or
 * explicitly return to the default.
 * Like the Medication and Current vial pages, the selection follows the URL's `medication`
 * query parameter, so all three pages show the same medication.
 */
@Component({
  selector: 'app-medication-details-page',
  imports: [CommonModule, FormsModule, ReactiveFormsModule],
  templateUrl: './medication-details-page.component.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrls: ['./medication-details-page.component.scss'],
})
export class MedicationDetailsPageComponent implements OnInit {
  private readonly medicationService = inject(MedicationService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly fb = inject(FormBuilder);

  medications: Medication[] = [];
  selected = '';
  loadError = false;

  status: 'Saved' | 'Error' | null = null;
  errorStatusCode: string | null = null;
  saving = false;
  private statusTimer: ReturnType<typeof setTimeout> | undefined;

  form = this.fb.group({
    dosingIntervalDays: this.fb.control<number | null>(null, [
      Validators.required,
      positiveWholeDays,
    ]),
  });

  // The medication named in the URL, kept until the list has loaded and it can be applied.
  private requested: string | null = null;

  constructor() {
    this.route.queryParams.pipe(takeUntilDestroyed()).subscribe((params) => {
      this.requested = params['medication'] ?? null;
      this.applyRequested();
    });
  }

  ngOnInit(): void {
    this.medicationService.getMedications().subscribe({
      next: (medications) => {
        this.medications = medications;
        // Default to the first medication in display order.
        this.select(medications[0]?.name ?? '');
        // A medication named in the URL wins over the default.
        this.applyRequested();
      },
      error: (error) => {
        console.error('Error fetching medications:', error);
        this.loadError = true;
      },
    });
  }

  /** The selected medication's details, or null before the list has loaded. */
  get medication(): Medication | null {
    return this.medications.find((m) => m.name === this.selected) ?? null;
  }

  /** The saved override, or null when the selected medication uses its default. */
  private get savedInterval(): number | null {
    return this.medication?.dosingIntervalDays ?? null;
  }

  /** True when the input differs from the saved override. */
  get changed(): boolean {
    return (
      toNumber(this.form.getRawValue().dosingIntervalDays) !==
      this.savedInterval
    );
  }

  /** e.g. "7 days" (or "1 day"). */
  daysText(days: number): string {
    return `${days} ${days === 1 ? 'day' : 'days'}`;
  }

  /** e.g. "165 h (6.9 days)". */
  halfLifeText(hours: number): string {
    return `${hours} h (${(hours / 24).toFixed(1)} days)`;
  }

  /** A fraction as a percentage, e.g. "89%" (and "100%" for 1.0). */
  percentText(fraction: number): string {
    return `${Number((fraction * 100).toFixed(1))}%`;
  }

  /** e.g. "48 h". */
  hoursText(hours: number): string {
    return `${hours} h`;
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

  onSave(): void {
    if (!this.form.valid || !this.changed || this.saving) {
      return;
    }
    this.saveInterval(toNumber(this.form.getRawValue().dosingIntervalDays));
  }

  /** Explicitly store null, meaning that the medication's default interval should be used. */
  onUseDefault(): void {
    if (this.savedInterval === null || this.saving) {
      return;
    }
    this.saveInterval(null);
  }

  private saveInterval(days: number | null): void {
    const medicationName = this.selected;
    this.saving = true;
    this.medicationService.saveDosingInterval(medicationName, days).subscribe({
      next: () => {
        this.saving = false;
        this.medications = this.medications.map((medication) =>
          medication.name === medicationName
            ? { ...medication, dosingIntervalDays: days }
            : medication,
        );
        if (medicationName === this.selected) {
          this.form.reset({ dosingIntervalDays: this.savedInterval });
        }
        this.showStatus('Saved', null);
      },
      error: (error) => {
        console.error('Error saving dosing interval:', error);
        this.saving = false;
        this.showStatus(
          'Error',
          error.status != null ? String(error.status) : 'Unknown',
        );
      },
    });
  }

  /** Show a medication's saved interval, discarding any unsaved edit. */
  private select(name: string): void {
    this.selected = name;
    this.form.reset({ dosingIntervalDays: this.savedInterval });
    this.status = null;
  }

  private showStatus(
    status: 'Saved' | 'Error',
    errorStatusCode: string | null,
  ): void {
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
      (m) => m.name.toLowerCase() === this.requested!.toLowerCase(),
    );
    if (match && match.name !== this.selected) {
      this.select(match.name);
    }
  }
}

/** A present value must be a positive integer (the required validator handles blank values). */
function positiveWholeDays(control: AbstractControl): ValidationErrors | null {
  const value = control.value as number | string | null;
  if (value === null || value === '') {
    return null;
  }
  const days = Number(value);
  return Number.isInteger(days) && days > 0
    ? null
    : { positiveWholeDays: true };
}

/** A number input's value as a number, or null when blank. */
function toNumber(value: number | string | null | undefined): number | null {
  return value === null || value === undefined || value === ''
    ? null
    : Number(value);
}
