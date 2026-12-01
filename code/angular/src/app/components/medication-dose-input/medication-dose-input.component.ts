import {
  Component,
  ChangeDetectionStrategy,
  Input,
  OnChanges,
  SimpleChanges,
} from '@angular/core';
import {
  FormBuilder,
  FormGroup,
  Validators,
  ReactiveFormsModule,
} from '@angular/forms';
import { CommonModule } from '@angular/common';
import { DoseService } from '../../services/dose.service';
import { LevelsService } from '../../services/levels.service';

/**
 * The Add dose form for one medication, on the Medication page: the medication is fixed (no
 * dropdown). This is the only place doses are added.
 * The dose amount defaults to the medication's last dose amount, when it has one.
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

  constructor(
    private fb: FormBuilder,
    private doseService: DoseService,
    private levelsService: LevelsService,
  ) {
    const now = new Date();
    this.doseForm = this.fb.group({
      date: [this.toDateInput(now), [Validators.required]],
      time: [this.toTimeInput(now), [Validators.required]],
      doseAmountMg: ['', [Validators.required, Validators.min(0)]],
      notes: ['', [Validators.maxLength(200)]],
    });
  }

  ngOnChanges(changes: SimpleChanges): void {
    if (changes['medicationName']) {
      this.prefillLastAmount();
    }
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
