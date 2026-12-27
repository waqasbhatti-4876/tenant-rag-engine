import { ChangeDetectionStrategy, Component } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';

/** The admin pages (06 §2), with tabs between them. */
@Component({
  selector: 'app-admin-layout',
  imports: [RouterLink, RouterLinkActive, RouterOutlet],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <nav class="mb-6 flex gap-1 border-b border-line" aria-label="Admin">
      @for (link of links; track link.path) {
        <a
          [routerLink]="link.path"
          routerLinkActive
          ariaCurrentWhenActive="page"
          class="-mb-px border-b-2 border-transparent px-3 py-2 text-sm font-medium text-ink-muted hover:text-ink aria-[current=page]:border-brand-600 aria-[current=page]:text-brand-700"
          >{{ link.label }}</a
        >
      }
    </nav>
    <router-outlet />
  `,
})
export class AdminLayout {
  protected readonly links = [
    { path: 'usage', label: 'Usage' },
    { path: 'evals', label: 'Evals' },
    { path: 'settings', label: 'Settings' },
  ];
}
