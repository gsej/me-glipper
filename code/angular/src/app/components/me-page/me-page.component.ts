import { ChangeDetectionStrategy, Component, Input, OnInit } from '@angular/core';
import { UserDetails } from '../../services/current-user.service';
import { Medication, MedicationService } from '../../services/medication.service';

/**
 * The last page for non-admins: the caller's own details from /api/me and their dosing
 * interval for each medication, read-only. Admins get the Users page instead, which already
 * includes their own row.
 */
@Component({
  selector: 'app-me-page',
  templateUrl: './me-page.component.html',
  changeDetection: ChangeDetectionStrategy.Eager,
})
export class MePageComponent implements OnInit {
  @Input() user: UserDetails | null = null;

  medications: Medication[] = [];

  constructor(private medicationService: MedicationService) {}

  ngOnInit() {
    this.medicationService.getMedications().subscribe({
      next: (medications) => (this.medications = medications),
      // Leave the list empty; the rest of the page still shows.
      error: () => {},
    });
  }

  /** e.g. "7 days" (or "1 day"). */
  daysText(days: number): string {
    return `${days} ${days === 1 ? 'day' : 'days'}`;
  }
}
