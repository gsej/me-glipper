import { Injectable, inject, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { SwPush } from '@angular/service-worker';
import { firstValueFrom } from 'rxjs';
import { SettingsService } from '../settings/settings.service';

/**
 * Reminders on this device:
 * - unsupported: no Web Push here (local `ng serve`, an old browser, or an iPhone/iPad
 *   browser tab, where it only works in the app added to the Home Screen);
 * - blocked: the user denied notifications, which only the browser/OS settings can undo;
 * - off / on: whether this device is subscribed.
 */
export type PushState = 'unsupported' | 'blocked' | 'off' | 'on';

/** How a test send went (the API's PushSendResult). */
export interface PushSendResult {
  devices: number;
  delivered: number;
  expired: number;
  failed: number;
}

/** The real user's daily reminder time (the API's ReminderTimeDetails). */
export interface ReminderTime {
  /** "HH:mm", or null when using defaultTime. */
  reminderTime: string | null;
  /** "HH:mm". */
  defaultTime: string;
  /** The time zone both are in, e.g. Europe/London. */
  timeZone: string;
}

/**
 * Web Push subscription for this device, through the Angular service worker. Subscriptions
 * belong to the real user (also while acting as someone), so the API ignores X-Act-As here.
 */
@Injectable({ providedIn: 'root' })
export class PushService {
  private readonly swPush = inject(SwPush);
  private readonly http = inject(HttpClient);
  private readonly apiUrl = inject(SettingsService).settings.apiUrl;

  private readonly stateSignal = signal<PushState>('off');
  readonly state = this.stateSignal.asReadonly();

  /** An iPhone/iPad not running the Home Screen app, where Web Push isn't available. */
  readonly isIosBrowserTab = isIos() && !isStandalone();

  constructor() {
    if (!this.swPush.isEnabled || typeof Notification === 'undefined') {
      this.stateSignal.set('unsupported');
      return;
    }

    this.swPush.subscription.subscribe((subscription) => {
      if (subscription) {
        this.stateSignal.set('on');
      } else {
        this.stateSignal.set(
          Notification.permission === 'denied' ? 'blocked' : 'off',
        );
      }
    });

    // Re-send an existing subscription once, so the server has it even if it lost it (an
    // expiry it cleaned up, a restore from elsewhere). Saving is idempotent.
    firstValueFrom(this.swPush.subscription).then((subscription) => {
      if (subscription) {
        this.save(subscription).catch(() => undefined);
      }
    });
  }

  /** Asks for permission (must come from a tap on iOS), subscribes and saves the subscription. */
  async enable(): Promise<void> {
    const { publicKey } = await firstValueFrom(
      this.http.get<{ publicKey: string }>(
        `${this.apiUrl}/api/push/public-key`,
      ),
    );
    try {
      const subscription = await this.swPush.requestSubscription({
        serverPublicKey: publicKey,
      });
      await this.save(subscription);
    } catch (error) {
      if (Notification.permission === 'denied') {
        this.stateSignal.set('blocked');
        return;
      }
      throw error;
    }
  }

  /** Removes the subscription from the server, then from the browser. */
  async disable(): Promise<void> {
    const subscription = await firstValueFrom(this.swPush.subscription);
    if (subscription) {
      await firstValueFrom(
        this.http.delete(`${this.apiUrl}/api/push/subscriptions`, {
          body: { endpoint: subscription.endpoint },
        }),
      );
    }
    await this.swPush.unsubscribe();
  }

  sendTest(): Promise<PushSendResult> {
    return firstValueFrom(
      this.http.post<PushSendResult>(`${this.apiUrl}/api/push/test`, null),
    );
  }

  getReminderTime(): Promise<ReminderTime> {
    return firstValueFrom(
      this.http.get<ReminderTime>(`${this.apiUrl}/api/push/reminder-time`),
    );
  }

  /** Sets the reminder time ("HH:mm"), or null to use the default. */
  setReminderTime(reminderTime: string | null): Promise<ReminderTime> {
    return firstValueFrom(
      this.http.put<ReminderTime>(`${this.apiUrl}/api/push/reminder-time`, {
        reminderTime,
      }),
    );
  }

  private save(subscription: PushSubscription): Promise<unknown> {
    const keys = subscription.toJSON().keys ?? {};
    return firstValueFrom(
      this.http.post(`${this.apiUrl}/api/push/subscriptions`, {
        endpoint: subscription.endpoint,
        p256dh: keys['p256dh'],
        auth: keys['auth'],
      }),
    );
  }
}

function isIos(): boolean {
  // iPadOS reports itself as a Mac; a touch screen gives it away.
  return (
    /iPad|iPhone|iPod/.test(navigator.userAgent) ||
    (navigator.userAgent.includes('Macintosh') && navigator.maxTouchPoints > 1)
  );
}

function isStandalone(): boolean {
  return (
    window.matchMedia('(display-mode: standalone)').matches ||
    (navigator as Navigator & { standalone?: boolean }).standalone === true
  );
}
