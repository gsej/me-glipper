import { Component, OnInit, ChangeDetectionStrategy, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { DoseService, DoseRecord } from '../../services/dose.service';
import { Vial, VialService } from '../../services/vial.service';

@Component({
  selector: 'app-dose-records',
  imports: [CommonModule, FormsModule],
  templateUrl: './dose-records.component.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrls: ['./dose-records.component.scss'],
})
export class DoseRecordsComponent implements OnInit {
  private readonly doseService = inject(DoseService);
  private readonly vialService = inject(VialService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);

  readonly doseRecords$ = this.doseService.doseRecords$;
  readonly isLoading$ = this.doseService.isLoading$;
  readonly error$ = this.doseService.error$;

  editingId: string | null = null;
  editValue = '';

  // Vials by id, for the start date, description and note shown on a dose drawn from one.
  private vials = new Map<string, Vial>();

  constructor() {
    // Corrections can change a vial's start date, description or note, so reload the summaries.
    this.vialService.vialsChanged$
      .pipe(takeUntilDestroyed())
      .subscribe(() => this.loadVials());
  }

  ngOnInit(): void {
    this.loadDoses();
    this.loadVials();
  }

  /** The vial a dose was drawn from, if known. */
  vialFor(record: DoseRecord): Vial | null {
    return record.vialId ? (this.vials.get(record.vialId) ?? null) : null;
  }

  /** Go to the dose's vial on the Vial history page, focused on the dose's draw event. */
  openVial(record: DoseRecord): void {
    if (!record.vialId) {
      return;
    }
    this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { page: 'vial-history', vial: record.vialId, dose: record.doseId },
      queryParamsHandling: 'merge',
    });
  }

  startEdit(doseId: string, currentNotes?: string): void {
    this.editingId = doseId;
    this.editValue = currentNotes ?? '';
  }

  cancelEdit(): void {
    this.editingId = null;
    this.editValue = '';
  }

  saveEdit(doseId: string): void {
    const trimmed = this.editValue.trim();
    this.doseService.updateNotes(doseId, trimmed === '' ? null : trimmed).subscribe({
      next: () => this.cancelEdit(),
      error: (error) => {
        console.error('Error updating notes:', error);
        this.cancelEdit();
      },
    });
  }

  loadDoses(): void {
    this.doseService.loadDoses();
  }

  private loadVials(): void {
    this.vialService.getHistory().subscribe({
      next: (history) => {
        this.vials = new Map(history.map((h) => [h.vial.vialId, h.vial]));
      },
      error: (error) => {
        // The dose list still works without the vial summaries.
        console.error('Error loading vials for dose history:', error);
      },
    });
  }

  onRetry(): void {
    this.loadDoses();
  }

  deleteRecord(doseId: string): void {
    if (confirm('Are you sure you want to delete this dose?')) {
      this.doseService.deleteDose(doseId).subscribe({
        error: (error) => {
          console.error('Error deleting dose:', error);
          // Error surfaces via the service's error$ subscription.
        },
      });
    }
  }
}
