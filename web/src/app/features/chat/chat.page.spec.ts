import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router, UrlSegment } from '@angular/router';
import type { ConnectionState } from '../../core/realtime/realtime.service';
import { RealtimeService } from '../../core/realtime/realtime.service';
import { fakeRealtime } from '../../core/realtime/realtime.testing';
import { chatMatcher } from '../../app.routes';
import { ChatPage } from './chat.page';
import { aCitation, aHistory, anEvent, aSession, doneEvent } from './chat.testing';
import { StickToBottom } from '../../shared/ui';
import { WritableSignal } from '@angular/core';

describe('ChatPage', () => {
  let fixture: ComponentFixture<ChatPage>;
  let http: HttpTestingController;
  let page: HTMLElement;
  let realtime: ReturnType<typeof fakeRealtime>;
  let navigate: ReturnType<typeof vi.spyOn>;

  async function render({
    sessionId = undefined as string | undefined,
    connection = 'live' as ConnectionState,
  } = {}): Promise<void> {
    realtime = fakeRealtime(connection);
    TestBed.configureTestingModule({
      imports: [ChatPage],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: RealtimeService, useValue: realtime.service },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    fixture = TestBed.createComponent(ChatPage);
    if (sessionId) {
      fixture.componentRef.setInput('sessionId', sessionId);
    }
    page = fixture.nativeElement;
    await fixture.whenStable();
    http.expectOne('/api/v1/chat/sessions').flush([aSession({ id: 's1' })]);
    if (sessionId) {
      http.expectOne(`/api/v1/chat/sessions/${sessionId}/messages`).flush(aHistory());
    }
    // The loads finish a few promises later than the responses: wait until they are shown.
    await vi.waitFor(() => expect(page.querySelectorAll('aside li a')).toHaveLength(1));
    if (sessionId) {
      await vi.waitFor(() => expect(page.querySelectorAll('section ol > li')).toHaveLength(2));
    }
  }

  afterEach(() => {
    http.verify();
    vi.restoreAllMocks();
  });

  const textarea = () => page.querySelector('textarea')!;
  const button = (label: string) =>
    [...page.querySelectorAll('button')].find((b) => b.textContent?.includes(label));

  async function type(text: string, key: Partial<KeyboardEventInit> = {}): Promise<void> {
    textarea().value = text;
    textarea().dispatchEvent(new Event('input'));
    await fixture.whenStable(); // the page renders between keystrokes, as in a browser
    textarea().dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', ...key }));
    await fixture.whenStable();
  }

  it('lists the chats, and shows the one in the address with its sources', async () => {
    await render({ sessionId: 's1' });

    expect(page.querySelector('aside a')?.textContent?.trim()).toBe('What was revenue?');
    expect(page.textContent).toContain('Revenue was $5.2m');
    expect(page.querySelector('app-answer-text button[data-cite="1"]')).not.toBeNull();
    expect(page.textContent).toContain('[1] report.pdf, page 4');
  });

  it('marks a source whose document was deleted', async () => {
    await render();

    await type('What was revenue?');
    realtime.questions[0].answer.next(
      anEvent('citation', aCitation({ documentId: null, fileName: null, snippet: null })),
    );
    await fixture.whenStable();

    expect(page.textContent).toContain('[1] Source removed');
  });

  it('sends on Enter, shows the steps, and puts a new chat in the address', async () => {
    await render();

    await type('What was revenue?');
    realtime.questions[0].answer.next(anEvent('step', { name: 'rewriting' }));
    realtime.questions[0].answer.next(anEvent('step', { name: 'searching' }));
    await fixture.whenStable();

    expect(realtime.questions[0].request.text).toBe('What was revenue?');
    expect(textarea().value).toBe('');
    const steps = [...page.querySelectorAll('[aria-label="Progress"] li')].map((li) =>
      li.textContent?.trim(),
    );
    expect(steps).toEqual(['✓ Rewriting', '● Searching', '○ Reranking', '○ Answering']);

    realtime.questions[0].answer.next(doneEvent('s-new', 0.0112));
    realtime.questions[0].answer.complete();
    await fixture.whenStable();
    http.expectOne('/api/v1/chat/sessions').flush([]);

    expect(navigate).toHaveBeenCalledWith(['/chat', 's-new'], { replaceUrl: true });
    expect(page.textContent).toContain('Cost: $0.0112');
    expect(page.querySelector('[aria-label="Progress"]')).toBeNull();
  });

  it('goes back to the newest message when a question is sent', async () => {
    await render();
    const toBottom = vi.spyOn(StickToBottom.prototype, 'toBottom');

    await type('What was revenue?');

    expect(toBottom).toHaveBeenCalled();
  });

  it('makes a new line with Shift+Enter instead of sending', async () => {
    await render();

    await type('Line one', { shiftKey: true });

    expect(realtime.questions).toHaveLength(0);
  });

  it('offers Stop while answering', async () => {
    await render();
    await type('What was revenue?');

    button('Stop')!.click();
    await fixture.whenStable();

    expect(realtime.questions[0].stopped).toBe(true);
    expect(page.textContent).toContain('Stopped. This answer is not saved.');
    expect(button('Send')).toBeDefined();
  });

  it('offers Retry after a dropped connection, once connected again', async () => {
    await render();
    await type('What was revenue?');
    const state = realtime.service.state as WritableSignal<ConnectionState>;

    state.set('reconnecting');
    realtime.questions[0].answer.error(new Error('Connection closed.'));
    await fixture.whenStable();
    expect(page.textContent).toContain('The connection was lost');
    expect(button('Retry')!.disabled).toBe(true);

    state.set('live');
    await fixture.whenStable();
    button('Retry')!.click();

    expect(realtime.questions).toHaveLength(2);
    expect(realtime.questions[1].request).toEqual(realtime.questions[0].request);
  });

  it('shows the source of a clicked chip in the list', async () => {
    await render({ sessionId: 's1' });
    Element.prototype.scrollIntoView = vi.fn(); // jsdom has no layout

    page.querySelector<HTMLButtonElement>('app-answer-text button[data-cite="1"]')!.click();

    expect(document.activeElement?.id).toBe('source-a1-1');
    expect(document.activeElement?.textContent?.trim()).toBe('[1] report.pdf, page 4');
  });

  it('does not send without a connection', async () => {
    await render({ connection: 'reconnecting' });

    await type('What was revenue?');

    expect(realtime.questions).toHaveLength(0);
    expect(button('Send')!.disabled).toBe(true);
    expect(page.textContent).toContain('Connecting to the server…');
  });

  it('goes to a new chat after deleting the open one', async () => {
    await render({ sessionId: 's1' });
    vi.spyOn(window, 'confirm').mockReturnValue(true);

    page.querySelector<HTMLButtonElement>('[aria-label="Delete chat: What was revenue?"]')!.click();
    http.expectOne({ method: 'DELETE', url: '/api/v1/chat/sessions/s1' }).flush(null);

    await vi.waitFor(() => expect(navigate).toHaveBeenCalledWith(['/chat']));
  });
});

describe('chatMatcher', () => {
  const match = (...paths: string[]) => chatMatcher(paths.map((p) => new UrlSegment(p, {})));

  it('matches /chat and /chat/:sessionId as one route', () => {
    expect(match('chat')?.posParams).toEqual({});
    expect(match('chat', 's1')?.posParams?.['sessionId'].path).toBe('s1');
    expect(match('chat', 's1', 'more')).toBeNull();
    expect(match('documents')).toBeNull();
  });
});
