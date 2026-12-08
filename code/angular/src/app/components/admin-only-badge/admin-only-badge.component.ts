import { ChangeDetectionStrategy, Component } from '@angular/core';

/**
 * A small "Admin" pill marking a page that only admins can see. It hangs to the right of the
 * heading text without counting towards its width, so the title stays centred: wrap the heading
 * text and the badge in a `relative` element, e.g.
 * `<span class="relative">Users<app-admin-only-badge /></span>`.
 */
@Component({
  selector: 'app-admin-only-badge',
  template: `<span
    class="absolute left-full top-1/2 -translate-y-1/2 ml-2 whitespace-nowrap px-2 py-0.5 rounded-full bg-amber-100 text-amber-800 text-xs font-medium"
    >Admin</span
  >`,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AdminOnlyBadgeComponent {}
