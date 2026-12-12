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
  /** The user picked in this row's "add a managed user" dropdown. */
  managedToAdd: string;
}

/**
 * The admin page (only shown to admins): every user with an admin checkbox, saved per user,
 * their dosing interval for each medication (a positive whole-day override, or the default), and
 * which users they manage (saved straight away).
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
        this.rows = users.map((user) => ({
          user,
          isAdmin: user.isAdmin,
          intervals: [],
          managedToAdd: '',
        }));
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

  /** Users this row's user could be made to manage: everyone else they don't already manage. */
  manageCandidates(row: UserRow): string[] {
    return this.rows
      .map((r) => r.user.userId)
      .filter((id) => id !== row.user.userId && !row.user.manages.includes(id));
  }

  addManages(row: UserRow) {
    if (row.managedToAdd) {
      this.changeManages(row.user.userId, row.managedToAdd, true);
    }
  }

  removeManages(row: UserRow, managedId: string) {
    this.changeManages(row.user.userId, managedId, false);
  }

  // Saved straight away. Both users' lists change, so refresh every row's user (keeping any
  // unsaved admin ticks and the loaded intervals).
  private changeManages(managerId: string, managedId: string, add: boolean) {
    this.busy = true;
    this.message = null;
    const request = add
      ? this.adminUsers.addManages(managerId, managedId)
      : this.adminUsers.removeManages(managerId, managedId);
    request.subscribe({
      next: () =>
        this.adminUsers.getAll().subscribe({
          next: (users) => {
            this.busy = false;
            for (const row of this.rows) {
              row.user = users.find((u) => u.userId === row.user.userId) ?? row.user;
              row.managedToAdd = '';
            }
          },
          error: () => {
            this.busy = false;
            this.message = 'Could not reload users';
          },
        }),
      error: (error: HttpErrorResponse) => {
        this.busy = false;
        this.message =
          error.status === 400 && typeof error.error === 'string'
            ? error.error
            : 'Could not change who they manage';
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
