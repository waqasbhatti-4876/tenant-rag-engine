import {
    ChangeDetectionStrategy,
    Component,
    effect,
    inject,
    input,
    signal,
    untracked,
} from '@angular/core';
import { Router, RouterLink, RouterLinkActive } from '@angular/router';
import type { ChatSessionSummary, SavedCitation } from '../../core/api/api-types';
import type { AskStepName } from '../../core/realtime/ask-events';
import { RealtimeService } from '../../core/realtime/realtime.service';
import { Alert, Button, Input, Spinner, TypedText } from '../../shared/ui';
import { type ChatEntry, ChatStore } from './chat.store';

/** The checklist while an answer is on its way (06 §4). */
export const answerSteps: { name: AskStepName; label: string }[] = [
    { name: 'rewriting', label: 'Rewriting' },
    { name: 'searching', label: 'Searching' },
    { name: 'reranking', label: 'Reranking' },
    { name: 'answering', label: 'Answering' },
];

/** "report.pdf, page 4", or "Source removed" when its document was deleted. */
export function sourceLabel(citation: SavedCitation): string {
    return citation.documentId === null
        ? 'Source removed'
        : `${citation.fileName}, page ${citation.page}`;
}

@Component({
    selector: 'app-chat-page',
    imports: [RouterLink, RouterLinkActive, Alert, Button, Input, Spinner, TypedText],
    providers: [ChatStore],
    changeDetection: ChangeDetectionStrategy.OnPush,
    template: `
    <div class="grid gap-6 lg:grid-cols-[16rem_1fr]">
      <aside class="flex flex-col gap-3" aria-label="Your chats">
        <button uiButton variant="secondary" routerLink="/chat">+ New chat</button>
        <ul class="flex flex-col gap-1">
          @for (session of store.sessions(); track session.id) {
            <li class="flex items-center gap-1">
              <a
                [routerLink]="['/chat', session.id]"
                routerLinkActive="bg-brand-50 text-brand-700"
                ariaCurrentWhenActive="page"
                class="min-w-0 flex-1 truncate rounded-control px-3 py-1.5 text-sm text-ink hover:bg-canvas"
                [title]="session.title"
                >{{ session.title }}</a
              >
              <button
                uiButton
                variant="ghost"
                size="sm"
                [attr.aria-label]="'Delete chat: ' + session.title"
                (click)="confirmDelete(session)"
              >
                ✕
              </button>
            </li>
          } @empty {
            <li class="px-3 text-sm text-ink-muted">No chats yet.</li>
          }
        </ul>
      </aside>

      <section class="flex min-h-[60vh] flex-col gap-4" aria-label="Chat">
        @if (store.error(); as error) {
          <ui-alert tone="error">{{ error }}</ui-alert>
        }

        <ol class="flex flex-1 flex-col gap-4">
          @for (entry of store.entries(); track entry.key) {
            @if (entry.role === 'User') {
              <li
                class="ml-auto max-w-[80%] whitespace-pre-wrap rounded-card bg-brand-50 px-4 py-2 text-ink"
              >
                {{ entry.content }}
              </li>
            } @else {
              <li class="max-w-[90%] rounded-card border border-line bg-surface px-4 py-3">
                @if (entry.state === 'streaming') {
                  <ul
                    class="mb-2 flex flex-wrap gap-3 text-sm text-ink-muted"
                    aria-label="Progress"
                  >
                    @for (step of steps; track step.name) {
                      <li [class.text-ink]="entry.steps?.includes(step.name)">
                        {{ stepMark(entry, step.name) }} {{ step.label }}
                      </li>
                    }
                  </ul>
                }

                                <!-- Typed out only for an answer asked here; a saved one shows at once. -->
                <ui-typed-text
                  class="block text-ink"
                  [text]="entry.content"
                  [animate]="entry.state !== undefined"
                />

                @if (entry.citations.length > 0) {
                  <ul class="mt-3 flex flex-col gap-1 border-t border-line pt-2 text-sm">
                    @for (citation of entry.citations; track citation.n) {
                      <li
                        [class.text-ink-muted]="citation.documentId === null"
                        [title]="citation.snippet ?? ''"
                      >
                        [{{ citation.n }}] {{ sourceLabel(citation) }}
                      </li>
                    }
                  </ul>
                }

                @switch (entry.state) {
                  @case ('stopped') {
                    <p class="mt-2 text-sm text-ink-muted">Stopped. This answer is not saved.</p>
                  }
                  @case ('failed') {
                    <ui-alert class="mt-2" tone="error">{{ entry.error }}</ui-alert>
                  }
                  @case ('interrupted') {
                    <ui-alert class="mt-2" tone="error">{{ entry.error }}</ui-alert>
                  }
                  @case ('done') {
                    @if (entry.costUsd !== null && entry.costUsd !== undefined) {
                      <p class="mt-2 text-xs text-ink-muted">
                        Cost: \${{ entry.costUsd.toFixed(4) }}
                      </p>
                    }
                  }
                }
              </li>
            }
          } @empty {
            @if (!store.loading() && !store.error()) {
              <li class="m-auto text-ink-muted">Ask a question about your documents.</li>
            }
          }
        </ol>

        @if (store.loading()) {
          <div class="flex justify-center"><ui-spinner /></div>
        }

        <form class="flex items-end gap-2" (submit)="send($event)">
          <textarea
            uiInput
            rows="2"
            class="flex-1 resize-none"
            aria-label="Your question"
            placeholder="Ask about your documents…"
            maxlength="2000"
            [value]="question()"
            (input)="question.set($any($event.target).value)"
            (keydown.enter)="send($event)"
          ></textarea>
          @if (store.streaming()) {
            <button uiButton variant="secondary" type="button" (click)="store.stop()">
              ■ Stop
            </button>
          } @else {
            <button uiButton type="submit" [disabled]="!canSend()">Send</button>
          }
        </form>
        @if (connection() !== 'live') {
          <p class="text-sm text-ink-muted" aria-live="polite">Connecting to the server…</p>
        }
      </section>
    </div>
  `,
})
export class ChatPage {
    /** From the route /chat/:sessionId; none for a new chat. */
    readonly sessionId = input<string>();

    protected readonly store = inject(ChatStore);
    private readonly router = inject(Router);
    protected readonly connection = inject(RealtimeService).state;
    protected readonly question = signal('');
    protected readonly steps = answerSteps;
    protected readonly sourceLabel = sourceLabel;

    constructor() {
        void this.store.loadSessions();

        // The address decides which chat is open.
        effect(() => {
            const id = this.sessionId() ?? null;
            untracked(() => void this.store.open(id));
        });

        // A new chat got its id with its first answer: put it in the address, without loading it again.
        effect(() => {
            const id = this.store.sessionId();
            if (id !== null && untracked(this.sessionId) !== id) {
                void this.router.navigate(['/chat', id], { replaceUrl: true });
            }
        });
    }

    protected canSend(): boolean {
        return this.question().trim() !== '' && this.connection() === 'live' && !this.store.loading();
    }

    /** Also on Enter: keydown.enter fires only without Shift, so Shift+Enter still makes a new line. */
    protected send(event: Event): void {
        event.preventDefault();
        if (!this.canSend()) {
            return;
        }
        this.store.ask(this.question());
        this.question.set('');
    }

    /** ✓ done, ● the step now running, ○ still to come. */
    protected stepMark(entry: ChatEntry, step: AskStepName): string {
        const done = entry.steps ?? [];
        if (!done.includes(step)) {
            return '○';
        }
        return done.at(-1) === step ? '●' : '✓';
    }

    protected async confirmDelete(session: ChatSessionSummary): Promise<void> {
        if (!confirm(`Delete the chat "${session.title}"? This cannot be undone.`)) {
            return;
        }
        const deleted = await this.store.remove(session.id);
        if (deleted && this.store.sessionId() === session.id) {
            await this.router.navigate(['/chat']);
        }
    }
}
