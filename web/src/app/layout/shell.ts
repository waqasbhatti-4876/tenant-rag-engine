import { ChangeDetectionStrategy, Component, inject, computed } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AuthService } from '../core/auth/auth.service';
import { Button } from '../shared/ui';

/** The frame around every signed-in page: tenant, navigation, user and sign out (06 §3). */
@Component({
  selector: 'app-shell',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, Button],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <header class="border-b border-line bg-surface">
      <!-- On a phone the links get their own row, below the tenant and Sign out. -->
      <div
        class="mx-auto flex min-h-14 max-w-7xl flex-wrap items-center gap-x-6 gap-y-1 px-4 py-2 md:flex-nowrap"
      >
        <span class="min-w-0 flex-1 truncate font-semibold text-ink md:flex-none">{{
          auth.user()?.tenant?.name
        }}</span>

        <nav class="order-last flex w-full gap-1 md:order-none md:w-auto" aria-label="Main">
          @for (link of links(); track link.path) {
            <a
              [routerLink]="link.path"
              routerLinkActive="bg-brand-50 text-brand-700"
              ariaCurrentWhenActive="page"
              class="rounded-control px-3 py-1.5 text-sm font-medium text-ink-muted hover:text-ink"
              >{{ link.label }}</a
            >
          }
        </nav>

        <div class="ml-auto flex items-center gap-3">
          <span class="hidden text-sm text-ink-muted md:inline">{{
            auth.user()?.displayName
          }}</span>
          <button uiButton variant="ghost" size="sm" (click)="auth.signOut()">Sign out</button>
        </div>
      </div>
    </header>

    <main class="mx-auto max-w-7xl px-4 py-6">
      <router-outlet />
    </main>
  `,
})
export class Shell {
  protected readonly auth = inject(AuthService);

  /** Admin only for admins (05 §2): the page would refuse anyone else. */
  protected readonly links = computed(() => [
    { path: '/documents', label: 'Documents' },
    { path: '/chat', label: 'Chat' },
    ...(this.auth.isAdmin() ? [{ path: '/admin', label: 'Admin' }] : []),
  ]);
}
