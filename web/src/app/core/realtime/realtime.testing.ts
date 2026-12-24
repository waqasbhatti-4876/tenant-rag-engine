import { signal } from '@angular/core';
import { Subject } from 'rxjs';
import type { ConnectionState, DocumentStatusMessage, RealtimeService } from './realtime.service';

// A stand-in for RealtimeService in feature specs: the test sends the events itself.

export function fakeRealtime(state: ConnectionState = 'live') {
  const statuses = new Subject<DocumentStatusMessage>();
  const reconnects = new Subject<void>();
  const service: Pick<RealtimeService, 'state' | 'documentStatus$' | 'reconnected$'> = {
    state: signal(state),
    documentStatus$: statuses.asObservable(),
    reconnected$: reconnects.asObservable(),
  };
  return { service, statuses, reconnects };
}
