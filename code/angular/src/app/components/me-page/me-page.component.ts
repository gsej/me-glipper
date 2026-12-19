import { ChangeDetectionStrategy, Component, Input, OnInit, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MeDetails } from '../../services/current-user.service';
import { Medication, MedicationService } from '../../services/medication.service';
import { PushService, ReminderTime } from '../../services/push.service';

/**
 * Everyone's last-but-one page (admins have Users after it): the user's own details from
 * /api/me and their dosing interval for each medication, read-only, and reminders for this
 * device. While acting as a managed user it shows that user, but the reminders section is
 * hidden, since the device is the real user's.
 */
@Component({
  selector: 'app-me-page',
  templateUrl: './me-page.component.html',
  imports: [FormsModule],
  changeDetection: ChangeDetectionStrategy.Eager,
})
export class MePageComponent implements OnInit {
  @Input() user: MeDetails | null = null;

  readonly push = inject(PushService);

  medications: Medication[] = [];

  /** A push call is in flight (the buttons are disabled). */
  busy = false;

  /** The outcome of the last push action, shown under the buttons. */
  message = '';

  /** The real user's reminder time, once loaded. */
  reminder: ReminderTime | null = null;

  /** The time input's value ("HH:mm"). */
  reminderTimeInput = '';

  constructor(private medicationService: MedicationService) {}

  ngOnInit() {
    this.medicationService.getMedications().subscribe({
      next: (medications) => (this.medications = medications),
      // Leave the list empty; the rest of the page still shows.
      error: () => {},
    });

    // The real user's, so the same whoever we're acting as (the section is hidden then anyway).
    this.push
      .getReminderTime()
      .then((reminder) => this.showReminder(reminder))
      // Without it the time row just doesn't show.
      .catch(() => {});
  }

  /** The time reminders are sent at: the user's own, or the default. */
  get effectiveReminderTime(): string {
    return this.reminder?.reminderTime ?? this.reminder?.defaultTime ?? '';
  }

  /** "UK" for Europe/London, otherwise the time zone's id. */
  get reminderTimeZoneLabel(): string {
    return this.reminder?.timeZone === 'Europe/London' ? 'UK' : (this.reminder?.timeZone ?? '');
  }

  saveReminderTime() {
    const value = this.reminderTimeInput;
    this.run(async () => {
      this.showReminder(await this.push.setReminderTime(value || null));
      return `Reminders will come at ${this.effectiveReminderTime}.`;
    }, "Couldn't save the reminder time.");
  }

  useDefaultReminderTime() {
    this.run(async () => {
      this.showReminder(await this.push.setReminderTime(null));
      return `Reminders will come at ${this.effectiveReminderTime} (the default).`;
    }, "Couldn't save the reminder time.");
  }

  private showReminder(reminder: ReminderTime) {
    this.reminder = reminder;
    this.reminderTimeInput = this.effectiveReminderTime;
  }

  /** e.g. "7 days" (or "1 day"). */
  daysText(days: number): string {
    return `${days} ${days === 1 ? 'day' : 'days'}`;
  }

  enableReminders() {
    this.run(async () => {
      await this.push.enable();
      return this.push.state() === 'on' ? 'Reminders are on for this device.' : '';
    }, "Couldn't turn reminders on.");
  }

  disableReminders() {
    this.run(async () => {
      await this.push.disable();
      return 'Reminders are off for this device.';
    }, "Couldn't turn reminders off.");
  }

  sendTest() {
    this.run(async () => {
      const result = await this.push.sendTest();
      if (result.devices === 0) {
        return 'No devices have reminders on.';
      }
      const devices = (n: number) => `${n} ${n === 1 ? 'device' : 'devices'}`;
      return result.delivered === result.devices
        ? `Test sent to ${devices(result.devices)}.`
        : `Test sent to ${result.delivered} of ${devices(result.devices)}.`;
    }, "Couldn't send a test.");
  }

  private async run(action: () => Promise<string>, failure: string) {
    this.busy = true;
    this.message = '';
    try {
      this.message = await action();
    } catch {
      this.message = failure;
    } finally {
      this.busy = false;
    }
  }
}
