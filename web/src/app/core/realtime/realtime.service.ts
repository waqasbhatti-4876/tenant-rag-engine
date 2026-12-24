import { effect, inject, Injectable, InjectionToken, signal } from '@angular/core';
import {
  HubConnection,
  HubConnectionBuilder,
  HubConnectionState,
  LogLevel,
} from '@microsoft/signalr';
import { Observable, Subject } from 'rxjs';
import type { DocumentStatus } from '../api/api-types';
import { AuthService } from '../auth/auth.service';
import { AskEvent, AskRequest } from './ask-events';

/** The hub of 05 §6. Not in the OpenAPI document, so this type is written by hand (05 §6.3). */
export const HUB_PATH = '/hubs/chat';

export interface DocumentStatusMessage {
  documentId: string;
  status: DocumentStatus;
  /** 0 to 1 while embedding and when Ready, null otherwise. */
  progress: number | null;
  error: string | null;
}

export type ConnectionState = 'offline' | 'connecting' | 'live' | 'reconnecting';

/** Builds the connection; tests replace it with a fake one. */
export const HUB_CONNECTION_FACTORY = new InjectionToken<(token: () => string) => HubConnection>(
  'HUB_CONNECTION_FACTORY',
  {
    providedIn: 'root',
    factory: () => (token) =>
      new HubConnectionBuilder()
        // Browsers cannot set headers on a WebSocket: the token goes in the query string (05 §6),
        // asked for again at every (re)connect, so a fresh token is used after signing in again.
        .withUrl(HUB_PATH, { accessTokenFactory: token })
        .withAutomaticReconnect() // after 0, 2, 10 and 30 seconds, then gives up
        .configureLogging(LogLevel.Warning)
        .build(),
  },
);

/**
 * The one SignalR connection of the app (06 §1): opened while someone is signed in, closed at
 * sign-out. Document status for the tenant, and the streamed answers of the chat.
 */
@Injectable({ providedIn: 'root' })
export class RealtimeService {
  private readonly auth = inject(AuthService);
  private readonly create = inject(HUB_CONNECTION_FACTORY);
  private connection: HubConnection | null = null;
  /** Counts sign-in changes: only the newest one may start a connection. */
  private generation = 0;

  private readonly statusChanges = new Subject<DocumentStatusMessage>();
  private readonly reconnects = new Subject<void>();

  readonly state = signal<ConnectionState>('offline');

  /** A document of this tenant changed status (the server only sends this tenant's). */
  readonly documentStatus$ = this.statusChanges.asObservable();

  /** Back after a break: events may have been missed, so lists should load again. */
  readonly reconnected$ = this.reconnects.asObservable();

  constructor() {
    // The token belongs to one user and tenant: a new sign-in gets a new connection.
    effect(() => {
      const signedIn = this.auth.user() !== null;
      const generation = ++this.generation;
      void this.stop().then(() => {
        if (signedIn && generation === this.generation) {
          return this.start();
        }
        return undefined;
      });
    });
  }

  /**
   * Asks a question (05 §6.1). Unsubscribing (Stop) cancels the answer on the server, which
   * stops the Claude call. Fails at once without a connection; a lost connection fails it too.
   */
  ask(request: AskRequest): Observable<AskEvent> {
    return new Observable<AskEvent>((subscriber) => {
      const connection = this.connection;
      if (connection?.state !== HubConnectionState.Connected) {
        subscriber.error(new Error('Not connected.'));
        return undefined;
      }

      let finished = false;
      const stream = connection.stream<AskEvent>('Ask', request).subscribe({
        next: (event) => subscriber.next(event),
        error: (error: unknown) => {
          finished = true;
          subscriber.error(error);
        },
        complete: () => {
          finished = true;
          subscriber.complete();
        },
      });

      // Only an answer still running needs cancelling.
      return () => {
        if (!finished) {
          stream.dispose();
        }
      };
    });
  }

  private async start(): Promise<void> {
    const connection = this.create(() => this.auth.accessToken() ?? '');
    this.connection = connection;

    connection.on('documentStatus', (message: DocumentStatusMessage) =>
      this.statusChanges.next(message),
    );
    connection.onreconnecting(() => this.state.set('reconnecting'));
    connection.onreconnected(() => {
      this.state.set('live');
      this.reconnects.next();
    });
    connection.onclose(() => {
      if (this.connection === connection) {
        this.state.set('offline');
      }
    });

    this.state.set('connecting');
    try {
      await connection.start();
      if (this.connection === connection) {
        this.state.set('live');
      }
    } catch {
      // Api down or token refused: the pages still work, they just do not update by themselves.
      if (this.connection === connection) {
        this.state.set('offline');
      }
    }
  }

  private async stop(): Promise<void> {
    const connection = this.connection;
    this.connection = null;
    this.state.set('offline');
    if (connection && connection.state !== HubConnectionState.Disconnected) {
      await connection.stop();
    }
  }
}
