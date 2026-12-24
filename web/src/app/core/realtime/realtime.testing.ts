import { signal } from '@angular/core';
import { Observable, Subject } from 'rxjs';
import type { AskEvent, AskRequest } from './ask-events';
import type { ConnectionState, DocumentStatusMessage, RealtimeService } from './realtime.service';

// A stand-in for RealtimeService in feature specs: the test sends the events itself.

/** A question sent to the fake: the test plays the answer, and sees whether it was stopped. */
export interface FakeQuestion {
  request: AskRequest;
  answer: Subject<AskEvent>;
  /** Unsubscribed before the answer ended (Stop). */
  stopped: boolean;
}

export function fakeRealtime(state: ConnectionState = 'live') {
  const statuses = new Subject<DocumentStatusMessage>();
  const reconnects = new Subject<void>();
  const questions: FakeQuestion[] = [];

  const service: Pick<RealtimeService, 'state' | 'documentStatus$' | 'reconnected$' | 'ask'> = {
    state: signal(state),
    documentStatus$: statuses.asObservable(),
    reconnected$: reconnects.asObservable(),
    ask: (request) => {
      const question: FakeQuestion = { request, answer: new Subject(), stopped: false };
      let ended = false;
      question.answer.subscribe({ complete: () => (ended = true), error: () => (ended = true) });
      questions.push(question);
      return new Observable<AskEvent>((subscriber) => {
        question.answer.subscribe(subscriber);
        return () => (question.stopped = !ended);
      });
    },
  };
  return { service, statuses, reconnects, questions };
}
