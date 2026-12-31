import {
  ChangeDetectionStrategy,
  Component,
  HostListener,
  Input,
  inject,
} from '@angular/core';
import { ActAsService } from '../../services/act-as.service';

/**
 * A "people" button, opposite π in the footer, for users who manage other users. It opens a
 * list of yourself and the users you manage; picking one acts as them (see ActAsService).
 * Amber while acting as someone else.
 */
@Component({
  selector: 'app-act-as',
  template: `
    <button
      type="button"
      class="flex items-center px-1 select-none"
      [class.text-gray-600]="!actingAs"
      [class.text-amber-500]="actingAs"
      aria-label="Switch user"
      (click)="isOpen = true"
    >
      <svg class="h-5 w-5" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"
        stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
        <path d="M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2" />
        <circle cx="9" cy="7" r="4" />
        <path d="M22 21v-2a4 4 0 0 0-3-3.87" />
        <path d="M16 3.13a4 4 0 0 1 0 7.75" />
      </svg>
    </button>

    @if (isOpen) {
      <!-- Backdrop: tapping it closes the modal. Marked so swipes on it never change page. -->
      <div
        class="fixed inset-0 z-50 flex items-center justify-center bg-black/40 px-4"
        data-no-page-swipe
        (click)="isOpen = false"
      >
        <div
          class="w-full max-w-xs rounded-lg bg-white p-4 shadow-lg"
          role="dialog"
          aria-modal="true"
          aria-labelledby="act-as-dialog-title"
          (click)="$event.stopPropagation()"
        >
          <div class="mb-3 flex items-center justify-between">
            <h3 id="act-as-dialog-title" class="text-base font-semibold text-gray-800">View as</h3>
            <button
              type="button"
              class="-mr-2 flex h-8 w-8 items-center justify-center rounded text-gray-400 hover:text-gray-700"
              aria-label="Close"
              (click)="isOpen = false"
            >
              <svg class="h-4 w-4" viewBox="0 0 24 24" fill="none" stroke="currentColor"
                stroke-width="2" stroke-linecap="round" aria-hidden="true">
                <path d="M6 6l12 12M18 6L6 18" />
              </svg>
            </button>
          </div>

          <ul class="divide-y divide-gray-200 border border-gray-200 rounded-md">
            <li>
              <button type="button" class="w-full flex justify-between px-3 py-2 text-left hover:bg-blue-50"
                (click)="pick(null)">
                <span>Myself ({{ realUserId }})</span>
                @if (!actingAs) {
                  <span class="text-blue-500" aria-label="current">✓</span>
                }
              </button>
            </li>
            @for (userId of canActAs; track userId) {
              <li>
                <button type="button" class="w-full flex justify-between px-3 py-2 text-left hover:bg-blue-50"
                  (click)="pick(userId)">
                  <span>{{ userId }}</span>
                  @if (actingAs === userId) {
                    <span class="text-blue-500" aria-label="current">✓</span>
                  }
                </button>
              </li>
            }
          </ul>
        </div>
      </div>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
})
export class ActAsComponent {
  private readonly actAsService = inject(ActAsService);

  /** The user who is signed in. */
  @Input() realUserId = '';
  /** The users realUserId manages. */
  @Input() canActAs: string[] = [];
  /** The managed user currently acted as, or null when acting as yourself. */
  @Input() actingAs: string | null = null;

  isOpen = false;

  pick(userId: string | null) {
    this.isOpen = false;
    if (userId !== this.actingAs) {
      this.actAsService.switchTo(userId);
    }
  }

  @HostListener('document:keydown.escape')
  onEscape() {
    this.isOpen = false;
  }
}
