import {
  Component,
  ViewChild,
  ElementRef,
  AfterViewInit,
  HostListener,
  ChangeDetectionStrategy,
} from '@angular/core';
import { Router, ActivatedRoute } from '@angular/router';
import { ReactiveFormsModule } from '@angular/forms';

import { SettingsService } from './settings/settings.service';
import { HealthService } from './services/health.service';
import { PiComponent } from './components/pi/pi.component';
import { UpdateBannerComponent } from './components/update-banner/update-banner.component';
import { OverviewPageComponent } from './components/overview-page/overview-page.component';
import { MedicationPageComponent } from './components/medication-page/medication-page.component';
import { MedicationDetailsPageComponent } from './components/medication-details-page/medication-details-page.component';
import { HistoryPageComponent } from './components/history-page/history-page.component';
import { VialPageComponent } from './components/vial-page/vial-page.component';
import { VialHistoryPageComponent } from './components/vial-history-page/vial-history-page.component';
import { AdminPageComponent } from './components/admin-page/admin-page.component';
import { CurrentUserService } from './services/current-user.service';

@Component({
  selector: 'app-root',
  imports: [
    ReactiveFormsModule,
    OverviewPageComponent,
    MedicationPageComponent,
    MedicationDetailsPageComponent,
    HistoryPageComponent,
    VialPageComponent,
    VialHistoryPageComponent,
    AdminPageComponent,
    PiComponent,
    UpdateBannerComponent,
  ],
  templateUrl: './app.component.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrl: './app.component.scss',
})
export class AppComponent implements AfterViewInit {
  title = 'me-glipper';
  public gitHash: string = 'not set';
  public apiGitHash: string = '…';

  currentPage: number = 0;
  totalPages: number = 6;
  startX: number = 0;

  // True when the current touch began inside an element marked [data-no-page-swipe] (e.g. a
  // chart's plot area, where horizontal drags move the cursor). Such touches never change
  // page. Any element that needs horizontal drags for itself can opt out the same way.
  private swipeDisabled = false;

  isInitialLoad: boolean = true;

  pageNames: string[] = ['overview', 'medication', 'history', 'vial', 'details', 'vial-history'];

  // Set from /api/me. Admins get a 7th page, 'admin', at the end.
  currentUserId = '';
  isAdmin = false;

  @ViewChild('pagesContainer') pagesContainer!: ElementRef;

  public swaggerUrl: string = '';

  constructor(
    settingsService: SettingsService,
    healthService: HealthService,
    currentUserService: CurrentUserService,
    private router: Router,
    private route: ActivatedRoute,
  ) {
    this.gitHash = settingsService.settings.gitHash;
    this.swaggerUrl = settingsService.settings.apiUrl + '/swagger/index.html';

    healthService.getApiGitHash().subscribe({
      next: (hash) => (this.apiGitHash = hash),
      error: () => (this.apiGitHash = 'unknown'),
    });

    currentUserService.load().subscribe({
      next: (user) => {
        this.currentUserId = user.userId;
        if (user.isAdmin) {
          this.showAdminPage();
        }
      },
      // No key yet, or the API is unreachable: just the normal pages.
      error: () => {},
    });
  }

  private showAdminPage() {
    this.isAdmin = true;
    this.pageNames = [...this.pageNames, 'admin'];
    this.totalPages = this.pageNames.length;
    // A deep link to ?page=admin arrived before we knew this user is an admin.
    if (this.route.snapshot.queryParamMap.get('page') === 'admin') {
      this.currentPage = this.pageNames.indexOf('admin');
      // Wait for the admin page to render before moving to it.
      setTimeout(() => {
        this.disableTransitionTemporarily();
        this.updatePagePosition();
      });
    }
  }

  ngAfterViewInit() {
    this.route.queryParams.subscribe((params) => {
      const page = params['page'];
      if (page !== undefined) {
        const pageIndex = this.pageNames.indexOf(page);
        if (pageIndex !== -1) {
          this.currentPage = pageIndex;
        }
      }

      if (this.isInitialLoad) {
        this.disableTransitionTemporarily();
        this.updatePagePosition();
        this.isInitialLoad = false;
      } else {
        this.updatePagePosition();
      }
    });
  }

  onTouchStart(event: TouchEvent) {
    this.startX = event.touches[0].clientX;
    const target = event.target as Element | null;
    this.swipeDisabled = target?.closest('[data-no-page-swipe]') != null;
  }

  onTouchMove(event: TouchEvent) {
    if (this.swipeDisabled) {
      return;
    }
    const currentX = event.touches[0].clientX;
    const diff = this.startX - currentX;

    if (Math.abs(diff) > 100) {
      if (diff > 0 && this.currentPage < this.totalPages - 1) {
        // Swipe left
        this.goToPage(this.currentPage + 1);
      } else if (diff < 0 && this.currentPage > 0) {
        // Swipe right
        this.goToPage(this.currentPage - 1);
      }
      this.startX = currentX;
    }
  }

  // Left/right arrow keys change page on a laptop, unless the user is typing in a field,
  // holding a modifier (Alt+Left is browser Back), or a modal (e.g. settings) is open.
  @HostListener('document:keydown', ['$event'])
  onKeyDown(event: KeyboardEvent) {
    if (event.key !== 'ArrowLeft' && event.key !== 'ArrowRight') {
      return;
    }
    if (
      event.defaultPrevented ||
      event.altKey ||
      event.ctrlKey ||
      event.metaKey ||
      event.shiftKey
    ) {
      return;
    }
    const target = event.target as HTMLElement | null;
    if (
      target?.closest('input, textarea, select, [contenteditable]') != null ||
      document.querySelector('[aria-modal="true"]') != null
    ) {
      return;
    }

    const next =
      event.key === 'ArrowRight' ? this.currentPage + 1 : this.currentPage - 1;
    if (next >= 0 && next < this.totalPages) {
      event.preventDefault();
      this.goToPage(next);
    }
  }

  @HostListener('window:resize')
  onResize() {
    this.updatePagePosition();
  }

  goToPage(pageIndex: number) {
    if (pageIndex >= 0 && pageIndex < this.totalPages) {
      this.currentPage = pageIndex;
      // Update URL with the current page name
      this.router.navigate([], {
        relativeTo: this.route,
        queryParams: { page: this.pageNames[pageIndex] },
        queryParamsHandling: 'merge',
      });
      this.updatePagePosition();
    }
  }

  // Temporarily disable the transition effect
  private disableTransitionTemporarily() {
    if (this.pagesContainer) {
      const containerElement = this.pagesContainer.nativeElement;
      containerElement.classList.remove('transition-transform');

      // Re-enable the transition after position is set
      setTimeout(() => {
        containerElement.classList.add('transition-transform');
      }, 50);
    }
  }

  private updatePagePosition() {
    if (this.pagesContainer) {
      const containerElement = this.pagesContainer.nativeElement;
      const containerWidth = containerElement.offsetWidth;
      containerElement.style.transform = `translateX(-${this.currentPage * containerWidth}px)`;
    }
  }
}
