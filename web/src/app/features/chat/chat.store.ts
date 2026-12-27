import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { computed, DestroyRef, inject, Injectable, signal } from '@angular/core';
import { firstValueFrom, Subscription } from 'rxjs';
import type {
  ChatHistoryMessage,
  ChatSessionSummary,
  MessageRole,
  SavedCitation,
} from '../../core/api/api-types';
import type { AskErrorCode, AskEvent, AskStepName } from '../../core/realtime/ask-events';
import { RealtimeService } from '../../core/realtime/realtime.service';

/** How an answer asked on this page ended. A reloaded answer has none: it was saved. */
export type AnswerState = 'streaming' | 'done' | 'stopped' | 'failed' | 'interrupted';

/** A question or an answer on the screen. */
export interface ChatEntry {
  /** Unique on the page: the saved id, or one made up here for a new message. */
  key: string;
  role: MessageRole;
  content: string;
  citations: SavedCitation[];
  /** A question asked on this page: a retry sends it again with the same id. */
  clientMessageId?: string;
  /** Only for an answer asked on this page: */
  state?: AnswerState;
  steps?: AskStepName[];
  error?: string;
  costUsd?: number | null;
}

/** The texts of 06 §8. invalid_request and api_key keep the server's own message: it says what is wrong. */
const errorTexts: Partial<Record<AskErrorCode, string>> = {
  budget_exceeded: "Your team's monthly AI budget is used up. Contact your admin.",
  demo_paused: "The demo has used up today's AI budget. Come back tomorrow.",
  rate_limited: 'Too many questions at once. Try again in a minute.',
  internal: 'Something went wrong while answering. Try again.',
};

/** The chat page's state (06 §1): the user's chats, the open chat, and the answer being streamed. */
@Injectable()
export class ChatStore {
  private readonly http = inject(HttpClient);
  private readonly realtime = inject(RealtimeService);
  private asking: Subscription | null = null;

  readonly sessions = signal<ChatSessionSummary[]>([]);
  /** The open chat; null for a new one until its first answer is saved. */
  readonly sessionId = signal<string | null>(null);
  readonly entries = signal<ChatEntry[]>([]);
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);

  readonly streaming = computed(() => this.entries().at(-1)?.state === 'streaming');

  constructor() {
    // Leaving the page stops the answer, as Stop does.
    inject(DestroyRef).onDestroy(() => this.stop());
  }

  async loadSessions(): Promise<void> {
    try {
      const sessions = await firstValueFrom(
        this.http.get<ChatSessionSummary[]>('/api/v1/chat/sessions'),
      );
      this.sessions.set(sessions);
    } catch {
      this.error.set('Your chats could not be loaded. Try again.');
    }
  }

  /** Shows a chat; null is a new, empty one. The chat that was just answered is not loaded again. */
  async open(sessionId: string | null): Promise<void> {
    if (sessionId !== null && sessionId === this.sessionId()) {
      return;
    }
    this.stop();
    this.sessionId.set(sessionId);
    this.entries.set([]);
    this.error.set(null);
    this.loading.set(sessionId !== null);
    if (sessionId === null) {
      return;
    }

    try {
      const messages = await firstValueFrom(
        this.http.get<ChatHistoryMessage[]>(`/api/v1/chat/sessions/${sessionId}/messages`),
      );
      if (this.sessionId() === sessionId) {
        this.entries.set(messages.map((m) => ({ ...m, key: m.id })));
      }
    } catch (error) {
      if (this.sessionId() === sessionId) {
        this.error.set(
          error instanceof HttpErrorResponse && error.status === 404
            ? 'This chat does not exist. It may have been deleted.'
            : 'This chat could not be loaded. Try again.',
        );
      }
    } finally {
      // Another chat may have been opened meanwhile: that one is still loading.
      if (this.sessionId() === sessionId) {
        this.loading.set(false);
      }
    }
  }

  /** Asks in the open chat, or starts a new one. One question at a time. */
  ask(text: string): void {
    const question = text.trim();
    if (question === '' || this.streaming()) {
      return;
    }
    const clientMessageId = crypto.randomUUID();
    const key = crypto.randomUUID();
    this.error.set(null);
    this.entries.update((list) => [
      ...list,
      { key: clientMessageId, role: 'User', content: question, citations: [], clientMessageId },
      { key, role: 'Assistant', content: '', citations: [], state: 'streaming', steps: [] },
    ]);
    this.send(question, clientMessageId, key);
  }

  /**
   * Asks again after the connection dropped, with the same clientMessageId, so the server can tell
   * it is the same question (05 §6.1). Only the last answer: the chat goes on from there.
   */
  retry(answerKey: string): void {
    const answer = this.entries().at(-1);
    const question = this.entries().at(-2);
    if (
      answer?.key !== answerKey ||
      answer.state !== 'interrupted' ||
      question?.clientMessageId === undefined
    ) {
      return;
    }
    this.patch(answerKey, () => ({
      content: '',
      citations: [],
      steps: [],
      state: 'streaming',
      error: undefined,
    }));
    this.send(question.content, question.clientMessageId, answerKey);
  }

  /** Stops the answer: the server stops the Claude call. The text so far stays, but is not saved. */
  stop(): void {
    this.asking?.unsubscribe();
    this.asking = null;
    this.entries.update((list) =>
      list.map((e) => (e.state === 'streaming' ? { ...e, state: 'stopped' } : e)),
    );
  }

  /** Deletes one of the user's chats. Already gone (404) counts as deleted. */
  async remove(sessionId: string): Promise<boolean> {
    try {
      await firstValueFrom(this.http.delete(`/api/v1/chat/sessions/${sessionId}`));
    } catch (error) {
      if (!(error instanceof HttpErrorResponse && error.status === 404)) {
        this.error.set('The chat could not be deleted. Try again.');
        return false;
      }
    }

    this.sessions.update((list) => list.filter((s) => s.id !== sessionId));
    return true;
  }

  private send(text: string, clientMessageId: string, key: string): void {
    this.asking = this.realtime
      .ask({ sessionId: this.sessionId(), text, clientMessageId })
      .subscribe({
        next: (event) => this.apply(key, event),
        // The connection dropped (or there was none): what came so far stays.
        error: () =>
          this.patch(key, () => ({
            state: 'interrupted',
            error: 'The connection was lost, so the answer is incomplete.',
          })),
        complete: () => (this.asking = null),
      });
  }

  private apply(key: string, event: AskEvent): void {
    switch (event.type) {
      case 'step':
        this.patch(key, (e) => ({ steps: [...(e.steps ?? []), event.data.name] }));
        break;
      case 'token':
        this.patch(key, (e) => ({ content: e.content + event.data.text }));
        break;
      case 'citation':
        this.patch(key, (e) => ({ citations: [...e.citations, event.data] }));
        break;
      case 'done':
        this.patch(key, () => ({ state: 'done', costUsd: event.data.costUsd }));
        // The first answer started the chat: it gets its id, and a place in the list.
        if (this.sessionId() === null) {
          this.sessionId.set(event.data.sessionId);
          void this.loadSessions();
        }
        break;
      case 'error':
        this.patch(key, () => ({
          state: 'failed',
          error: errorTexts[event.data.code] ?? event.data.message,
        }));
        break;
    }
  }

  private patch(key: string, change: (entry: ChatEntry) => Partial<ChatEntry>): void {
    this.entries.update((list) => list.map((e) => (e.key === key ? { ...e, ...change(e) } : e)));
  }
}
