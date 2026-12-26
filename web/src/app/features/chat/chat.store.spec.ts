import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { RealtimeService } from '../../core/realtime/realtime.service';
import { fakeRealtime } from '../../core/realtime/realtime.testing';
import { ChatStore } from './chat.store';
import { aCitation, aHistory, anEvent, aSession, doneEvent } from './chat.testing';

describe('ChatStore', () => {
  let http: HttpTestingController;
  let store: ChatStore;
  let realtime: ReturnType<typeof fakeRealtime>;

  beforeEach(() => {
    realtime = fakeRealtime();
    TestBed.configureTestingModule({
      providers: [
        ChatStore,
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: RealtimeService, useValue: realtime.service },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    store = TestBed.inject(ChatStore);
  });

  afterEach(() => http.verify());

  async function openChat(id = 's1'): Promise<void> {
    const opened = store.open(id);
    http.expectOne(`/api/v1/chat/sessions/${id}/messages`).flush(aHistory());
    await opened;
  }

  const lastAnswer = () => store.entries().at(-1)!;

  it('loads the chats of the user', async () => {
    const loaded = store.loadSessions();
    http.expectOne('/api/v1/chat/sessions').flush([aSession()]);
    await loaded;

    expect(store.sessions()).toEqual([aSession()]);
  });

  it('opens a saved chat with its sources, once', async () => {
    await openChat('s1');
    await store.open('s1'); // already open: no second request

    expect(store.entries().map((e) => [e.role, e.content])).toEqual([
      ['User', 'What was revenue?'],
      ['Assistant', 'Revenue was $5.2m [1].'],
    ]);
    expect(lastAnswer().citations).toEqual([aCitation()]);
    expect(store.loading()).toBe(false);
  });

  it('says so when a chat does not exist', async () => {
    const opened = store.open('gone');
    http
      .expectOne('/api/v1/chat/sessions/gone/messages')
      .flush(null, { status: 404, statusText: 'Not Found' });
    await opened;

    expect(store.error()).toBe('This chat does not exist. It may have been deleted.');
    expect(store.entries()).toEqual([]);
  });

  it('streams the first answer of a new chat, which then gets its id', async () => {
    store.ask('  What was revenue?  ');
    const [question] = realtime.questions;
    expect(question.request).toEqual({
      sessionId: null,
      text: 'What was revenue?',
      clientMessageId: expect.any(String),
    });
    expect(store.streaming()).toBe(true);

    question.answer.next(anEvent('step', { name: 'rewriting' }));
    question.answer.next(anEvent('step', { name: 'searching' }));
    question.answer.next(anEvent('token', { text: 'Revenue was ' }));
    question.answer.next(anEvent('token', { text: '$5.2m [1].' }));
    question.answer.next(anEvent('citation', aCitation()));
    question.answer.next(doneEvent('s-new', 0.0112));
    question.answer.complete();

    expect(lastAnswer()).toMatchObject({
      content: 'Revenue was $5.2m [1].',
      steps: ['rewriting', 'searching'],
      citations: [aCitation()],
      state: 'done',
      costUsd: 0.0112,
    });
    expect(store.streaming()).toBe(false);
    expect(store.sessionId()).toBe('s-new');
    // The new chat appears in the list.
    http.expectOne('/api/v1/chat/sessions').flush([aSession({ id: 's-new' })]);
  });

  it('asks in the open chat, which is already in the list', async () => {
    await openChat('s1');

    store.ask('And in 2023?');
    realtime.questions[0].answer.next(doneEvent('s1'));

    expect(realtime.questions[0].request.sessionId).toBe('s1');
    expect(store.entries()).toHaveLength(4);
    http.expectNone('/api/v1/chat/sessions');
  });

  it('asks one question at a time, and nothing empty', () => {
    store.ask('   ');
    store.ask('First?');
    store.ask('Second?');

    expect(realtime.questions.map((q) => q.request.text)).toEqual(['First?']);
  });

  it('shows the reason of a refused question', () => {
    store.ask('First?');
    realtime.questions[0].answer.next(
      anEvent('error', { code: 'budget_exceeded', message: 'Budget used up.' }),
    );
    store.ask('Second?');
    realtime.questions[1].answer.next(
      anEvent('error', { code: 'demo_paused', message: 'Paused.' }),
    );
    store.ask('Third?');
    realtime.questions[2].answer.next(
      anEvent('error', { code: 'invalid_request', message: 'This chat does not exist.' }),
    );

    const answers = store.entries().filter((e) => e.role === 'Assistant');
    expect(answers.map((a) => [a.state, a.error])).toEqual([
      ['failed', "Your team's monthly AI budget is used up. Contact your admin."],
      ['failed', "The demo has used up today's AI budget. Come back tomorrow."],
      ['failed', 'This chat does not exist.'],
    ]);
  });

  it('keeps the text so far when the connection drops', () => {
    store.ask('What was revenue?');
    realtime.questions[0].answer.next(anEvent('token', { text: 'Revenue was' }));
    realtime.questions[0].answer.error(new Error('Connection closed.'));

    expect(lastAnswer()).toMatchObject({ content: 'Revenue was', state: 'interrupted' });
    expect(store.streaming()).toBe(false);
  });

  it('asks again with the same clientMessageId after the connection drops', () => {
    store.ask('What was revenue?');
    realtime.questions[0].answer.next(anEvent('token', { text: 'Revenue was' }));
    realtime.questions[0].answer.error(new Error('Connection closed.'));

    store.retry(lastAnswer().key);

    // The same question: the server can tell it is a retry (05 §6.1).
    expect(realtime.questions[1].request).toEqual(realtime.questions[0].request);
    expect(lastAnswer()).toMatchObject({ content: '', state: 'streaming', error: undefined });
    realtime.questions[1].answer.next(anEvent('token', { text: 'Revenue was $5.2m.' }));
    realtime.questions[1].answer.next(doneEvent());
    expect(lastAnswer()).toMatchObject({ content: 'Revenue was $5.2m.', state: 'done' });
    expect(store.entries()).toHaveLength(2);
    http.expectOne('/api/v1/chat/sessions').flush([]);
  });

  it('retries only the last answer', () => {
    store.ask('First?');
    realtime.questions[0].answer.error(new Error('Connection closed.'));
    const older = lastAnswer().key;
    store.ask('Second?');
    realtime.questions[1].answer.error(new Error('Connection closed.'));

    store.retry(older); // dropped too, but the chat has gone on since

    expect(realtime.questions).toHaveLength(2);
  });

  it('retries only after a drop', () => {
    store.ask('First?');
    realtime.questions[0].answer.next(
      anEvent('error', { code: 'internal', message: 'Something broke.' }),
    );

    store.retry(lastAnswer().key); // failed, not dropped

    expect(realtime.questions).toHaveLength(1);
  });

  it('stops the answer on the server, and keeps the text so far', () => {
    store.ask('What was revenue?');
    realtime.questions[0].answer.next(anEvent('token', { text: 'Revenue was' }));

    store.stop();

    expect(realtime.questions[0].stopped).toBe(true);
    expect(lastAnswer()).toMatchObject({ content: 'Revenue was', state: 'stopped' });
    expect(store.streaming()).toBe(false);
  });

  it('does not stop an answer that has ended', () => {
    store.ask('What was revenue?');
    realtime.questions[0].answer.next(doneEvent());
    realtime.questions[0].answer.complete();
    http.expectOne('/api/v1/chat/sessions').flush([]);

    store.stop();

    expect(realtime.questions[0].stopped).toBe(false);
    expect(lastAnswer().state).toBe('done');
  });

  it('stops the answer when another chat is opened', async () => {
    store.ask('What was revenue?');

    await openChat('s1');

    expect(realtime.questions[0].stopped).toBe(true);
    expect(store.entries()).toHaveLength(2); // the saved chat only
  });

  it('deletes a chat; one already gone counts as deleted', async () => {
    store.sessions.set([aSession({ id: 's1' }), aSession({ id: 's2' }), aSession({ id: 's3' })]);

    const first = store.remove('s1');
    http.expectOne({ method: 'DELETE', url: '/api/v1/chat/sessions/s1' }).flush(null);
    const gone = store.remove('s2');
    http
      .expectOne('/api/v1/chat/sessions/s2')
      .flush(null, { status: 404, statusText: 'Not Found' });
    const failed = store.remove('s3');
    http
      .expectOne('/api/v1/chat/sessions/s3')
      .flush(null, { status: 500, statusText: 'Server Error' });

    expect([await first, await gone, await failed]).toEqual([true, true, false]);
    expect(store.sessions().map((s) => s.id)).toEqual(['s3']);
    expect(store.error()).toBe('The chat could not be deleted. Try again.');
  });
});
