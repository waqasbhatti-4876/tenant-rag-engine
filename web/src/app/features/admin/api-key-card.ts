import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { firstValueFrom, Observable } from 'rxjs';
import type {
  AiProvider,
  ApiKeyStatus,
  ProblemDetails,
  SaveApiKeyRequest,
} from '../../core/api/api-types';
import { Alert, Badge, type BadgeTone, Button, Card, FormField, Input } from '../../shared/ui';
import { formatTime } from './evals-format';

export const API_KEYS = '/api/v1/admin/api-keys';

const providers: Record<AiProvider, { name: string; use: string; url: string }> = {
  Anthropic: {
    name: 'Claude (Anthropic)',
    use: 'Answers the questions.',
    url: 'https://console.anthropic.com/settings/keys',
  },
  OpenAi: {
    name: 'OpenAI',
    use: 'Makes documents and questions searchable.',
    url: 'https://platform.openai.com/api-keys',
  },
};

const sources: Record<ApiKeyStatus['source'], { label: string; tone: BadgeTone }> = {
  Own: { label: 'Your key', tone: 'success' },
  Shared: { label: 'Shared key', tone: 'info' },
  None: { label: 'No key', tone: 'error' },
};

type Action = 'save' | 'test' | 'remove';

/** One provider's API key: which one is used now, and saving, testing and removing the team's own. */
@Component({
  selector: 'app-api-key-card',
  imports: [Alert, Badge, Button, Card, FormField, Input],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <ui-card>
      <div class="flex items-center gap-3">
        <h2 class="font-medium">{{ provider().name }}</h2>
        <ui-badge [tone]="source().tone">{{ source().label }}</ui-badge>
      </div>
      <p class="mt-1 text-sm text-ink-muted">{{ provider().use }}</p>
      <p class="mt-3 text-sm" data-line="source">
        @switch (status().source) {
          @case ('Own') {
            Ends in <span class="font-mono">{{ status().lastFour }}</span>, saved {{ savedAt() }}.
          }
          @case ('Shared') {
            Your team uses the shared key of whoever runs this app.
          }
          @case ('None') {
            Questions do not work until your team saves a key.
          }
        }
      </p>

      <form class="mt-4" (submit)="save($event)">
        <ui-form-field [label]="isOwn() ? 'Replace with' : 'Your API key'">
          <input
            #field
            uiInput
            type="password"
            autocomplete="off"
            spellcheck="false"
            [disabled]="!canSave()"
            [value]="key()"
            (input)="key.set(field.value)"
          />
        </ui-form-field>
        <p class="mt-1 text-sm">
          <a
            class="text-brand-700 underline-offset-2 hover:underline"
            [href]="provider().url"
            target="_blank"
            rel="noopener noreferrer"
            >Get a key</a
          >
        </p>
        <div class="mt-4 flex flex-wrap gap-2">
          <button
            uiButton
            type="submit"
            [loading]="busy() === 'save'"
            [disabled]="!canSave() || !key().trim() || busy() !== null"
          >
            Save
          </button>
          @if (isOwn()) {
            <button
              uiButton
              type="button"
              variant="secondary"
              [loading]="busy() === 'test'"
              [disabled]="busy() !== null"
              (click)="test()"
            >
              Test
            </button>
            <button
              uiButton
              type="button"
              variant="ghost"
              [loading]="busy() === 'remove'"
              [disabled]="busy() !== null"
              (click)="remove()"
            >
              Remove
            </button>
          }
        </div>
      </form>

      @if (message(); as message) {
        <ui-alert class="mt-4" [tone]="message.tone">{{ message.text }}</ui-alert>
      }
    </ui-card>
  `,
})
export class ApiKeyCard {
  private readonly http = inject(HttpClient);

  readonly status = input.required<ApiKeyStatus>();
  readonly canSave = input.required<boolean>();

  /** The key was saved or removed: the status has to be loaded again. */
  readonly changed = output<void>();

  protected readonly provider = computed(() => providers[this.status().provider]);
  protected readonly source = computed(() => sources[this.status().source]);
  protected readonly isOwn = computed(() => this.status().source === 'Own');
  protected readonly savedAt = computed(() => formatTime(this.status().updatedAt ?? ''));

  /** What is typed. Forgotten once it is saved, so the key does not stay in the page. */
  protected readonly key = signal('');
  protected readonly busy = signal<Action | null>(null);
  protected readonly message = signal<{ tone: 'success' | 'error'; text: string } | null>(null);

  private readonly url = computed(() => `${API_KEYS}/${this.status().provider.toLowerCase()}`);

  protected async save(event: Event): Promise<void> {
    event.preventDefault(); // or the browser would load the page again, with the key in its URL
    if (!this.canSave() || !this.key().trim() || this.busy() !== null) {
      return;
    }
    const body: SaveApiKeyRequest = { key: this.key().trim() };
    const text = 'Saved. Your team uses this key from now on.';
    if (await this.run('save', text, this.http.put<void>(this.url(), body))) {
      this.key.set('');
      this.changed.emit();
    }
  }

  protected async test(): Promise<void> {
    await this.run('test', 'The key works.', this.http.post<void>(`${this.url()}/test`, null));
  }

  protected async remove(): Promise<void> {
    if (!confirm(`Remove your team's ${this.provider().name} key?`)) {
      return;
    }
    if (await this.run('remove', 'Removed.', this.http.delete<void>(this.url()))) {
      this.changed.emit();
    }
  }

  /** One action at a time. Says how it went; true when it worked. */
  private async run(action: Action, done: string, request: Observable<void>): Promise<boolean> {
    this.busy.set(action);
    this.message.set(null);
    try {
      await firstValueFrom(request);
      this.message.set({ tone: 'success', text: done });
      return true;
    } catch (error) {
      this.message.set({ tone: 'error', text: errorText(error) });
      if (error instanceof HttpErrorResponse && error.status === 404) {
        this.changed.emit(); // another admin removed it meanwhile
      }
      return false;
    } finally {
      this.busy.set(null);
    }
  }
}

/** The Api says what is wrong with the key and what to do (05 §7); other errors get a general text. */
function errorText(error: unknown): string {
  const problem =
    error instanceof HttpErrorResponse ? (error.error as ProblemDetails | null) : null;
  return problem?.title
    ? [problem.title, problem.detail].filter(Boolean).join('. ')
    : 'Something went wrong. Try again.';
}
