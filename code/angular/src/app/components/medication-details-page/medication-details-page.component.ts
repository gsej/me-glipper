import {
  Component,
  OnInit,
  ChangeDetectionStrategy,
  inject,
} from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import {
  Medication,
  MedicationService,
} from '../../services/medication.service';
import { AdminOnlyBadgeComponent } from '../admin-only-badge/admin-only-badge.component';

/**
 * Details of one medication, chosen from a dropdown: read-only reference data from the
 * Medications table. (Each user's dosing interval is set by an admin on the Users page.)
 * Like the Medication and Current vial pages, the selection follows the URL's `medication`
 * query parameter, so all three pages show the same medication.
 */
@Component({
  selector: 'app-medication-details-page',
  imports: [CommonModule, FormsModule, AdminOnlyBadgeComponent],
  templateUrl: './medication-details-page.component.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrls: ['./medication-details-page.component.scss'],
})
export class MedicationDetailsPageComponent implements OnInit {
  private readonly medicationService = inject(MedicationService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);

  medications: Medication[] = [];
  selected = '';
  loadError = false;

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

  private select(name: string): void {
    this.selected = name;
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
