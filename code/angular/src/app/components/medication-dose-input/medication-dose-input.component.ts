import {
  Component,
  ChangeDetectionStrategy,
  Input,
  OnChanges,
  SimpleChanges,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  FormBuilder,
  FormGroup,
  Validators,
  ReactiveFormsModule,
} from '@angular/forms';
import { CommonModule } from '@angular/common';
import { DoseService } from '../../services/dose.service';
import { LevelsService } from '../../services/levels.service';
import {
  Vial,
  VialService,
  drawMl,
  drawUnits,
  remainingMl,
} from '../../services/vial.service';

/**
 * The Add dose form for one medication, on the Medication page: the medication is fixed (no
 * dropdown). This is the only place doses are added.
 * The dose amount defaults to the medication's last dose amount, when it has one. If the
 * medication has an active vial, the volume to draw for the entered dose and how much is left
 * in the vial are shown too (saving the dose draws it from that vial).
 */
@Component({
  selector: 'app-medication-dose-input',
  templateUrl: './medication-dose-input.component.html',
  styleUrls: ['./medication-dose-input.component.scss'],
  changeDetection: ChangeDetectionStrategy.Eager,
  imports: [CommonModule, ReactiveFormsModule],
})
export class MedicationDoseInputComponent implements OnChanges {
  /** The medication the dose is recorded against. */
  @Input() medicationName = '';

  doseForm: FormGroup;
  status: string | null = null;
  errorStatusCode: string | null = null;
  showNote = false;
  private successTimer: any;

  /** The selected medication's active vial, or null if it has none (or it couldn't be loaded). */
  vial: Vial | null = null;

  constructor(
    private fb: FormBuilder,
    private doseService: DoseService,
    private levelsService: LevelsService,
    private vialService: VialService,
  ) {
    const now = new Date();
    this.doseForm = this.fb.group({
      date: [this.toDateInput(now), [Validators.required]],
      time: [this.toTimeInput(now), [Validators.required]],
      doseAmountMg: ['', [Validators.required, Validators.min(0)]],
      notes: ['', [Validators.maxLength(200)]],
    });
    // Pick up a vial saved on the Vial page (all pages stay loaded).
    this.vialService.vialsChanged$
      .pipe(takeUntilDestroyed())
      .subscribe(() => this.loadVial());
    // Saving or deleting a dose changes how much is left in the vial.
    this.doseService.dosesChanged$
      .pipe(takeUntilDestroyed())
      .subscribe(() => this.loadVial());
  }

  ngOnChanges(changes: SimpleChanges): void {
    if (changes['medicationName']) {
      this.prefillLastAmount();
      // Another medication: don't show the previous one's vial while this one's loads.
      this.vial = null;
      this.loadVial();
    }
  }

  /** The ml to draw from the vial for the entered dose, or null without a vial or a dose. */
  get drawMl(): number | null {
    if (!this.vial) {
      return null;
    }
    const value = this.doseForm.get('doseAmountMg')!.value;
    return drawMl(this.vial, value === '' || value == null ? null : Number(value));
  }

  /** e.g. "0.25 ml (25 units)", or null when there's nothing to draw. */
  get drawText(): string | null {
    const ml = this.drawMl;
    return ml === null
      ? null
      : `${ml.toFixed(2)} ml (${Number(drawUnits(ml).toFixed(1))} units)`;
  }

  /** The ml left in the vial, or null without a vial. */
  get leftMl(): number | null {
    return this.vial ? remainingMl(this.vial) : null;
  }

  /** e.g. "1.50 ml left"; below zero it is shown as nothing left. */
  get leftText(): string | null {
    const left = this.leftMl;
    return left === null ? null : `${Math.max(left, 0).toFixed(2)} ml left`;
  }

  /** True when the entered dose needs more than is left in the vial. */
  get notEnoughLeft(): boolean {
    const draw = this.drawMl;
    const left = this.leftMl;
    // Compared to 2 decimal places, as shown, so an exact last dose doesn't warn.
    return draw !== null && left !== null && Number(draw.toFixed(2)) > Number(left.toFixed(2));
  }

  /** Load the selected medication's active vial; on failure just show no volume. */
  private loadVial(): void {
    const medicationName = this.medicationName;
    if (!medicationName) {
      this.vial = null;
      return;
    }
    this.vialService.getVials().subscribe({
      next: (vials) => {
        // Ignore a stale response (medication changed since).
        if (this.medicationName !== medicationName) {
          return;
        }
        this.vial =
          vials.find(
            (v) => v.medicationName.toLowerCase() === medicationName.toLowerCase(),
          ) ?? null;
      },
      error: (error) => {
        console.error('Error fetching vials:', error);
        this.vial = null;
      },
    });
  }

  /**
   * Fill the dose amount with the selected medication's last dose amount, unless the user has
   * already typed one. Leaves it empty if the medication has no previous dose or the call fails.
   */
  private prefillLastAmount(): void {
    const medicationName = this.medicationName;
    const control = this.doseForm.get('doseAmountMg')!;
    control.reset('');
    if (!medicationName) {
      return;
    }
    this.levelsService.getNextDoses().subscribe({
      next: (response) => {
        const match = response.nextDoses.find(
          (d) => d.medicationName.toLowerCase() === medicationName.toLowerCase(),
        );
        // Ignore a stale response (medication changed since) or an amount already entered.
        if (match && this.medicationName === medicationName && !control.dirty) {
          control.setValue(match.lastDoseAmountMg);
        }
      },
      error: (error) => console.error('Error fetching last dose amount:', error),
    });
  }

  toggleNote() {
    this.showNote = !this.showNote;
  }

  private toDateInput(d: Date): string {
    const pad = (n: number) => String(n).padStart(2, '0');
    return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
  }

  private toTimeInput(d: Date): string {
    const pad = (n: number) => String(n).padStart(2, '0');
    return `${pad(d.getHours())}:${pad(d.getMinutes())}`;
  }

  private clearStatusAfterDelay() {
    if (this.successTimer) {
      clearTimeout(this.successTimer);
    }
    this.successTimer = setTimeout(() => {
      this.status = null;
    }, 3000);
  }

  onSubmit() {
    if (!this.doseForm.valid) {
      return;
    }

    const { date, time, doseAmountMg, notes } = this.doseForm.value;
    // Combine the date and time pickers into a single local instant; it is serialised to
    // UTC on the wire and stored as UTC by the API.
    const takenAt = new Date(`${date}T${time}`);

    this.doseService
      .addDose({
        takenAt,
        medicationName: this.medicationName,
        doseAmountMg: Number(doseAmountMg),
        notes: notes?.trim() || undefined,
      })
      .subscribe({
        next: () => {
          this.status = 'Success';
          this.errorStatusCode = null;
          this.resetForm(Number(doseAmountMg));
          this.clearStatusAfterDelay();
        },
        error: (error) => {
          console.error('Error submitting dose:', error);
          this.status = 'Error';
          this.errorStatusCode = error.status != null ? String(error.status) : 'Unknown';
          this.clearStatusAfterDelay();
        },
      });
  }

  // Reset to a fresh form defaulted to "now", clearing the dose-specific fields.
  /** Back to defaults, keeping the amount just saved as the new "last amount". */
  private resetForm(lastAmountMg: number) {
    const now = new Date();
    this.doseForm.reset({
      date: this.toDateInput(now),
      time: this.toTimeInput(now),
      doseAmountMg: lastAmountMg,
      notes: '',
    });
    this.showNote = false;
  }
}
