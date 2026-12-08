import { ChangeDetectionStrategy, Component } from '@angular/core';

/** A small pill shown beside the heading of a page that only admins can see. */
@Component({
  selector: 'app-admin-only-badge',
  template: `<span
    class="inline-block align-middle ml-2 px-2 py-0.5 rounded-full bg-amber-100 text-amber-800 text-xs font-medium"
    >Admin only</span
  >`,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AdminOnlyBadgeComponent {}
