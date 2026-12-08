import { ChangeDetectionStrategy, Component, Input, OnInit } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { HttpErrorResponse } from '@angular/common/http';
import { UserDetails } from '../../services/current-user.service';
import { MedicationService } from '../../services/medication.service';
import { AdminUsersService, UserMedicationSetting } from './admin-users.service';
import { AdminOnlyBadgeComponent } from '../admin-only-badge/admin-only-badge.component';

/** One medication's dosing interval for a user, plus the value as currently typed. */
interface IntervalRow {
  setting: UserMedicationSetting;
  input: number | string | null;
}

/** A row on the page: the saved user plus the admin flag as currently ticked. */
interface UserRow {
  user: UserDetails;
  isAdmin: boolean;
  intervals: IntervalRow[];
}

/**
 * The admin page (only shown to admins): every user with an admin checkbox, saved per user, and
 * their dosing interval for each medication (a positive whole-day override, or the default).
 * Users can't be created here; they appear once they have used the app with their API key.
 */
@Component({
  selector: 'app-admin-page',
  imports: [FormsModule, AdminOnlyBadgeComponent],
  templateUrl: './admin-page.component.html',
  changeDetection: ChangeDetectionStrategy.Eager,
})
export class AdminPageComponent implements OnInit {
  /** The signed-in admin, who can't remove their own admin rights. */
  @Input() currentUserId = '';

  rows: UserRow[] = [];
  busy = false;
  message: string | null = null;

  constructor(
    private adminUsers: AdminUsersService,
    private medicationService: MedicationService,
  ) {}

  ngOnInit() {
    this.adminUsers.getAll().subscribe({
      next: (users) => {
        this.rows = users.map((user) => ({ user, isAdmin: user.isAdmin, intervals: [] }));
        this.rows.forEach((row) => this.loadIntervals(row));
      },
      error: () => (this.message = 'Could not load users'),
    });
  }

  isSelf(row: UserRow): boolean {
    return row.user.userId === this.currentUserId;
  }

  isChanged(row: UserRow): boolean {
    return row.isAdmin !== row.user.isAdmin;
  }

  save(row: UserRow) {
    this.busy = true;
    this.message = null;
    this.adminUsers.update(row.user.userId, row.isAdmin).subscribe({
      next: (user) => {
        this.busy = false;
        row.user = user;
        row.isAdmin = user.isAdmin;
        this.message = `Saved ${user.userId}`;
      },
      error: (error: HttpErrorResponse) => {
        this.busy = false;
        this.message =
          error.status === 400 && typeof error.error === 'string' ? error.error : 'Could not save';
      },
    });
  }

  /** True when the typed value is blank or a positive whole number of days. */
  isValidInterval(interval: IntervalRow): boolean {
    const days = toNumber(interval.input);
    return days === null || (Number.isInteger(days) && days > 0);
  }

  /** True when a valid, non-blank value differs from the saved override. */
  canSaveInterval(interval: IntervalRow): boolean {
    const days = toNumber(interval.input);
    return (
      days !== null &&
      this.isValidInterval(interval) &&
      days !== interval.setting.dosingIntervalDays
    );
  }

  saveInterval(row: UserRow, interval: IntervalRow) {
    if (this.canSaveInterval(interval)) {
      this.storeInterval(row, interval, toNumber(interval.input));
    }
  }

  /** Explicitly store null, meaning that the medication's default interval should be used. */
  useDefaultInterval(row: UserRow, interval: IntervalRow) {
    if (interval.setting.dosingIntervalDays !== null) {
      this.storeInterval(row, interval, null);
    }
  }

  /** e.g. "7 days" (or "1 day"). */
  daysText(days: number): string {
    return `${days} ${days === 1 ? 'day' : 'days'}`;
  }

  private loadIntervals(row: UserRow) {
    this.adminUsers.getMedications(row.user.userId).subscribe({
      next: (settings) =>
        (row.intervals = settings.map((setting) => ({
          setting,
          input: setting.dosingIntervalDays,
        }))),
      error: () => (this.message = `Could not load dosing intervals for ${row.user.userId}`),
    });
  }

  private storeInterval(row: UserRow, interval: IntervalRow, days: number | null) {
    const userId = row.user.userId;
    const name = interval.setting.medicationName;
    this.busy = true;
    this.message = null;
    this.adminUsers.saveDosingInterval(userId, name, days).subscribe({
      next: () => {
        this.busy = false;
        interval.setting = { ...interval.setting, dosingIntervalDays: days };
        interval.input = days;
        this.message = `Saved ${userId}: ${name} ${
          days === null ? 'uses the default' : this.daysText(days)
        }`;
        // The signed-in admin's own next-dose views depend on this.
        if (this.isSelf(row)) {
          this.medicationService.notifySettingsChanged();
        }
      },
      error: (error: HttpErrorResponse) => {
        this.busy = false;
        this.message =
          error.status === 400 && typeof error.error === 'string' ? error.error : 'Could not save';
      },
    });
  }
}

/** A number input's value as a number, or null when blank. */
function toNumber(value: number | string | null | undefined): number | null {
  return value === null || value === undefined || value === '' ? null : Number(value);
}
