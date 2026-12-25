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
      <div class="mx-auto flex h-14 max-w-7xl items-center gap-6 px-4">
        <span class="font-semibold text-ink">{{ auth.user()?.tenant?.name }}</span>

        <nav class="flex gap-1" aria-label="Main">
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
          <span class="text-sm text-ink-muted">{{ auth.user()?.displayName }}</span>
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
