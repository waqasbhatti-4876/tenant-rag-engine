import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { HubConnection, HubConnectionState } from '@microsoft/signalr';
import { firstValueFrom } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import {
  type DocumentStatusMessage,
  HUB_CONNECTION_FACTORY,
  RealtimeService,
} from './realtime.service';

/** Just enough of a HubConnection: the test plays the server. */
class FakeConnection {
  state = HubConnectionState.Disconnected;
  readonly handlers = new Map<string, (message: unknown) => void>();
  reconnecting = () => {};
  reconnected = () => {};
  closed = () => {};
  failToStart = false;

  readonly start = vi.fn(async () => {
    if (this.failToStart) {
      throw new Error('401');
    }
    this.state = HubConnectionState.Connected;
  });
  readonly stop = vi.fn(async () => {
    this.state = HubConnectionState.Disconnected;
    this.closed();
  });

  on(name: string, handler: (message: unknown) => void): void {
    this.handlers.set(name, handler);
  }
  onreconnecting(callback: () => void): void {
    this.reconnecting = callback;
  }
  onreconnected(callback: () => void): void {
    this.reconnected = callback;
  }
  onclose(callback: () => void): void {
    this.closed = callback;
  }
}

describe('RealtimeService', () => {
  const user = signal<object | null>(null);
  let connections: FakeConnection[];
  let tokens: (() => string)[];
  let failNext: boolean;

  beforeEach(() => {
    user.set(null);
    connections = [];
    tokens = [];
    failNext = false;
    TestBed.configureTestingModule({
      providers: [
        { provide: AuthService, useValue: { user, accessToken: () => 'token-alice' } },
        {
          provide: HUB_CONNECTION_FACTORY,
          useValue: (token: () => string) => {
            const connection = new FakeConnection();
            connection.failToStart = failNext;
            connections.push(connection);
            tokens.push(token);
            return connection as unknown as HubConnection;
          },
        },
      ],
    });
  });

  /** Runs the sign-in effect and lets the connection start. */
  async function settle(): Promise<void> {
    TestBed.tick();
    await vi.waitFor(() => expect(connections.at(-1)?.start).toHaveBeenCalled());
  }

  it('connects with the token once someone is signed in', async () => {
    const realtime = TestBed.inject(RealtimeService);
    TestBed.tick();
    expect(connections).toHaveLength(0);

    user.set({ id: 'u1' });
    await settle();

    expect(tokens[0]()).toBe('token-alice');
    await vi.waitFor(() => expect(realtime.state()).toBe('live'));
  });

  it('passes on the status of documents', async () => {
    const realtime = TestBed.inject(RealtimeService);
    user.set({ id: 'u1' });
    await settle();
    const received = firstValueFrom(realtime.documentStatus$);
    const message: DocumentStatusMessage = {
      documentId: 'd1',
      status: 'Embedding',
      progress: 0.5,
      error: null,
    };

    connections[0].handlers.get('documentStatus')!(message);

    expect(await received).toEqual(message);
  });

  it('says when it reconnects, so lists can load what they missed', async () => {
    const realtime = TestBed.inject(RealtimeService);
    user.set({ id: 'u1' });
    await settle();
    const reconnected = firstValueFrom(realtime.reconnected$);

    connections[0].reconnecting();
    expect(realtime.state()).toBe('reconnecting');
    connections[0].reconnected();

    await reconnected;
    expect(realtime.state()).toBe('live');
  });

  it('disconnects at sign-out, and uses a new connection for the next user', async () => {
    const realtime = TestBed.inject(RealtimeService);
    user.set({ id: 'u1' });
    await settle();

    user.set(null);
    TestBed.tick();
    await vi.waitFor(() => expect(connections[0].stop).toHaveBeenCalled());
    expect(realtime.state()).toBe('offline');

    user.set({ id: 'u2' });
    await settle();
    expect(connections).toHaveLength(2);
  });

  it('stays offline when the connection is refused', async () => {
    failNext = true;
    const realtime = TestBed.inject(RealtimeService);
    user.set({ id: 'u1' });
    await settle();

    await vi.waitFor(() => expect(realtime.state()).toBe('offline'));
  });
});
