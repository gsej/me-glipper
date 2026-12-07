import { ChangeDetectionStrategy, Component, Input, OnInit } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { HttpErrorResponse } from '@angular/common/http';
import { UserDetails } from '../../services/current-user.service';
import { AdminUsersService } from './admin-users.service';

/** A row on the page: the saved user plus the admin flag as currently ticked. */
interface UserRow {
  user: UserDetails;
  isAdmin: boolean;
}

/**
 * The admin page (only shown to admins): every user with an admin checkbox, saved per user.
 * Users can't be created here; they appear once they have used the app with their API key.
 */
@Component({
  selector: 'app-admin-page',
  imports: [FormsModule],
  templateUrl: './admin-page.component.html',
  changeDetection: ChangeDetectionStrategy.Eager,
})
export class AdminPageComponent implements OnInit {
  /** The signed-in admin, who can't remove their own admin rights. */
  @Input() currentUserId = '';

  rows: UserRow[] = [];
  busy = false;
  message: string | null = null;

  constructor(private adminUsers: AdminUsersService) {}

  ngOnInit() {
    this.adminUsers.getAll().subscribe({
      next: (users) => (this.rows = users.map((user) => ({ user, isAdmin: user.isAdmin }))),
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
}
