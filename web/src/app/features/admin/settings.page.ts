import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, inject, linkedSignal, resource } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import type { ApiKeysStatus } from '../../core/api/api-types';
import { Alert, Button } from '../../shared/ui';
import { API_KEYS, ApiKeyCard } from './api-key-card';

/** The team's settings (06 §2): its own API keys, one card per provider. */
@Component({
  selector: 'app-settings-page',
  imports: [Alert, ApiKeyCard, Button],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h1 class="text-2xl font-semibold">Settings</h1>
    <p class="mt-1 mb-4 max-w-2xl text-sm text-ink-muted">
      Your team can use its own API keys. The provider then bills your account. A key is checked
      before it is saved, stored encrypted and never shown again. Every admin of your team can
      replace or remove it.
    </p>

    @if (keys.error()) {
      <ui-alert tone="error" class="mb-4">
        Could not load the API keys.
        <button uiButton variant="ghost" size="sm" class="ml-2" (click)="keys.reload()">
          Try again
        </button>
      </ui-alert>
    }

    @if (status(); as status) {
      @if (!status.canSave) {
        <ui-alert tone="warning" class="mb-4">
          Keys cannot be saved yet: whoever runs this app has to set
          <code class="font-mono text-xs">TENANT_KEYS_MASTER_KEY</code> first.
        </ui-alert>
      }
      <div class="grid items-start gap-4 lg:grid-cols-2">
        @for (key of status.keys; track key.provider) {
          <app-api-key-card [status]="key" [canSave]="status.canSave" (changed)="keys.reload()" />
        }
      </div>
    } @else if (keys.isLoading()) {
      <p class="text-ink-muted">Loading…</p>
    }
  `,
})
export class SettingsPage {
  private readonly http = inject(HttpClient);

  protected readonly keys = resource({
    loader: () => firstValueFrom(this.http.get<ApiKeysStatus>(API_KEYS)),
  });

  /** The last status loaded: the cards stay, with what they say, when loading again fails. */
  protected readonly status = linkedSignal<ApiKeysStatus | undefined, ApiKeysStatus | undefined>({
    source: () => (this.keys.hasValue() ? this.keys.value() : undefined),
    computation: (next, previous) => next ?? previous?.value,
  });
}
