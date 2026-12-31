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
  vialConcentrationMgPerMl,
} from '../../services/vial.service';

/** How the dose is entered: in mg, or as the volume drawn from the current vial (ml or units). */
export type DoseEntryMode = 'mg' | 'ml' | 'units';

const ENTRY_MODE_STORAGE_KEY = 'dose_entry_mode';

/**
 * The Add dose form for one medication, on the Medication page: the medication is fixed (no
 * dropdown). This is the only place doses are added.
 * The dose amount defaults to the medication's last dose amount, when it has one. If the
 * medication has an active vial, its description is shown (so you know where the dose comes
 * from), the volume to draw for the entered dose and how much is left in the vial are shown too
 * (saving the dose draws it from that vial).
 * With an active vial the dose can instead be entered as the volume drawn (ml or U-100 units):
 * the mg saved is worked out from the vial's concentration, to 4 decimal places. The chosen
 * mode is remembered (localStorage); without a vial the form falls back to mg.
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

  /** The entry mode chosen (and remembered); only used while there is a vial. */
  preferredMode: DoseEntryMode = this.loadPreferredMode();

  readonly modes: DoseEntryMode[] = ['mg', 'ml', 'units'];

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
      // Required only in mg mode: see canSave.
      doseAmountMg: ['', [Validators.min(0)]],
      // The volume drawn, in ml or units depending on the mode.
      drawAmount: ['', [Validators.min(0)]],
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
      this.doseForm.get('drawAmount')!.reset('');
      this.loadVial();
    }
  }

  /** The mode in use: the preferred one, or mg when there is no vial to draw from. */
  get mode(): DoseEntryMode {
    return this.vial ? this.preferredMode : 'mg';
  }

  get isVolumeMode(): boolean {
    return this.mode !== 'mg';
  }

  /** Switch how the dose is entered, carrying the current dose across, and remember it. */
  setMode(mode: DoseEntryMode): void {
    if (mode !== 'mg' && !this.vial) {
      return;
    }
    this.carryDoseToMg();
    // Refilled from the mg below, so a typed ml isn't read as units (or vice versa).
    this.doseForm.get('drawAmount')!.reset('');
    this.preferredMode = mode;
    try {
      localStorage.setItem(ENTRY_MODE_STORAGE_KEY, mode);
    } catch {
      // Not remembered (e.g. storage blocked); the switch still applies.
    }
    this.fillDrawFromMg();
  }

  /** The entered mg (mg mode), or null when blank. */
  private get typedMg(): number | null {
    const value = this.doseForm.get('doseAmountMg')!.value;
    return value === '' || value == null ? null : Number(value);
  }

  /** The entered volume in ml (volume modes), or null when blank. */
  private get typedDrawMl(): number | null {
    const value = this.doseForm.get('drawAmount')!.value;
    if (value === '' || value == null) {
      return null;
    }
    return this.mode === 'units' ? Number(value) / drawUnits(1) : Number(value);
  }

  /**
   * The mg for the entered volume, to 4 dp, or null without a vial or a positive volume. While
   * the volume is still the one filled in from the mg (untouched), that mg is used as is, so
   * switching mode and saving doesn't shift the dose by the volume's rounding.
   */
  get calculatedMg(): number | null {
    if (!this.vial) {
      return null;
    }
    const drawControl = this.doseForm.get('drawAmount')!;
    if (!drawControl.dirty && this.typedMg !== null && drawControl.value !== '') {
      return this.typedMg;
    }
    const ml = this.typedDrawMl;
    const concentration = vialConcentrationMgPerMl(this.vial);
    if (ml === null || !(ml > 0) || !(concentration > 0) || !isFinite(concentration)) {
      return null;
    }
    return Number((ml * concentration).toFixed(4));
  }

  /** The mg that saving would record, in either mode, or null if there's none. */
  get enteredMg(): number | null {
    return this.isVolumeMode ? this.calculatedMg : this.typedMg;
  }

  get canSave(): boolean {
    return this.doseForm.valid && this.enteredMg !== null;
  }

  /** e.g. "2.5 mg", for the calculated dose in volume mode. */
  get calculatedMgText(): string | null {
    const mg = this.calculatedMg;
    return mg === null ? null : `${Number(mg.toFixed(4))} mg`;
  }

  /** The volume in the other unit, e.g. "25 units" in ml mode or "0.25 ml" in units mode. */
  get otherVolumeText(): string | null {
    const ml = this.drawMl;
    if (ml === null) {
      return null;
    }
    return this.mode === 'units'
      ? `${ml.toFixed(2)} ml`
      : `${Number(drawUnits(ml).toFixed(1))} units`;
  }

  /** The ml to draw from the vial for the entered dose, or null without a vial or a dose. */
  get drawMl(): number | null {
    return this.vial ? drawMl(this.vial, this.enteredMg) : null;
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
        this.setVial(
          vials.find(
            (v) => v.medicationName.toLowerCase() === medicationName.toLowerCase(),
          ) ?? null,
        );
      },
      error: (error) => {
        console.error('Error fetching vials:', error);
        this.setVial(null);
      },
    });
  }

  /**
   * Use a newly loaded vial. Losing the vial while a volume is entered carries the dose back
   * to mg first; gaining one in a volume mode fills in the volume for the mg.
   */
  private setVial(vial: Vial | null): void {
    if (!vial) {
      this.carryDoseToMg();
    }
    this.vial = vial;
    this.fillDrawFromMg();
  }

  /** In a volume mode, put the mg for the entered volume into the mg field (if there is one). */
  private carryDoseToMg(): void {
    if (!this.isVolumeMode) {
      return;
    }
    const mg = this.calculatedMg;
    if (mg !== null) {
      this.doseForm.get('doseAmountMg')!.setValue(mg);
    }
  }

  /**
   * In a volume mode, fill the volume in from the mg, unless the user has typed a volume:
   * ml to 2 dp, units to 1 dp.
   */
  private fillDrawFromMg(): void {
    const drawControl = this.doseForm.get('drawAmount')!;
    if (!this.isVolumeMode || !this.vial || (drawControl.dirty && drawControl.value !== '')) {
      return;
    }
    const ml = drawMl(this.vial, this.typedMg);
    const value =
      ml === null ? '' : this.mode === 'units' ? Number(drawUnits(ml).toFixed(1)) : Number(ml.toFixed(2));
    drawControl.reset(value);
  }

  private loadPreferredMode(): DoseEntryMode {
    try {
      const stored = localStorage.getItem(ENTRY_MODE_STORAGE_KEY);
      return stored === 'ml' || stored === 'units' ? stored : 'mg';
    } catch {
      return 'mg';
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
          this.fillDrawFromMg();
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
    const doseAmountMg = this.enteredMg;
    if (!this.canSave || doseAmountMg === null) {
      return;
    }

    const { date, time, notes } = this.doseForm.value;
    // Combine the date and time pickers into a single local instant; it is serialised to
    // UTC on the wire and stored as UTC by the API.
    const takenAt = new Date(`${date}T${time}`);

    this.doseService
      .addDose({
        takenAt,
        medicationName: this.medicationName,
        doseAmountMg,
        notes: notes?.trim() || undefined,
      })
      .subscribe({
        next: () => {
          this.status = 'Success';
          this.errorStatusCode = null;
          this.resetForm(doseAmountMg);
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
      drawAmount: '',
      notes: '',
    });
    this.showNote = false;
    this.fillDrawFromMg();
  }
}
