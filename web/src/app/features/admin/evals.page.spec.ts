import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
  TestRequest,
} from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import type { EvalResultView, EvalRunView, GoldenQuestionView } from '../../core/api/api-types';
import { aGoldenSet, aResult, aRun } from './admin.testing';
import { EvalsPage, POLL_MS } from './evals.page';

const RUNS = '/api/v1/admin/evals/runs';
const GOLDEN = '/api/v1/admin/evals/golden-questions';
const results = (id: string) => `${RUNS}/${id}/results`;

describe('EvalsPage', () => {
  let fixture: ComponentFixture<EvalsPage>;
  let http: HttpTestingController;
  let page: HTMLElement;

  afterEach(() => {
    http.verify();
    vi.useRealTimers();
  });

  async function render(
    runs: EvalRunView[] = [aRun()],
    golden: GoldenQuestionView[] = aGoldenSet(35),
    rows: EvalResultView[] = [aResult()],
  ): Promise<void> {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(EvalsPage);
    page = fixture.nativeElement;
    (await nextRequest(RUNS)).flush(runs);
    (await nextRequest(GOLDEN)).flush(golden);
    if (runs.length > 0) {
      (await nextRequest(results(runs[0].id))).flush(rows);
    }
    await settle();
  }

  /** The page's next request to this url. Not after whenStable(): the page is busy until it comes. */
  async function nextRequest(url: string, method = 'GET'): Promise<TestRequest> {
    TestBed.tick();
    return vi.waitFor(() => http.expectOne((r) => r.url === url && r.method === method));
  }

  async function settle(): Promise<void> {
    TestBed.tick();
    if (vi.isFakeTimers()) {
      // whenStable() would wait for Angular's scheduler, a setTimeout that now never comes.
      await vi.advanceTimersByTimeAsync(1);
      TestBed.tick();
    } else {
      await fixture.whenStable();
    }
  }

  /** The element's text as read: its pieces with a space between them. */
  function text(element: Element | null | undefined): string | undefined {
    if (!element) {
      return undefined;
    }
    const pieces: string[] = [];
    const walker = document.createTreeWalker(element, NodeFilter.SHOW_TEXT);
    for (let node = walker.nextNode(); node; node = walker.nextNode()) {
      pieces.push(node.textContent ?? '');
    }
    return pieces.join(' ').replace(/\s+/g, ' ').trim();
  }
  const button = (label: string) =>
    [...page.querySelectorAll('button')].find((b) => text(b) === label)!;
  const rows = (table: string) =>
    [...page.querySelectorAll(`table[aria-label="${table}"] > tbody > tr`)].map((row) =>
      [...row.children].map((cell) => text(cell)),
    );
  const runButtons = () => [
    ...page.querySelectorAll<HTMLButtonElement>('table[aria-label="Eval runs"] tbody th button'),
  ];

  it('lists the runs with their scores, and shows the newest one’s results', async () => {
    await render();

    expect(text(page.querySelector('h1 + p'))).toBe('35 golden questions');
    const [run] = rows('Eval runs');
    expect(run.slice(1)).toEqual([
      'Finished',
      'Cross-encoder',
      '28 / 35',
      '0.58 → 0.71',
      '0.47 → 0.57',
      '4.9',
      '4.7',
      '$0.39',
    ]);
    expect(runButtons()[0].getAttribute('aria-pressed')).toBe('true');
    expect(text(page.querySelector('[data-line="calibration"]'))).toBe(
      'Judge judge.v1, not calibrated yet: no answers scored by hand.',
    );
    expect(rows('Results')).toEqual([
      ['nw-001 What was the occupancy rate?', 'Lookup', 'Passed', '3 → 1', '5.0', '4.0', '$0.011'],
    ]);
  });

  it('opens a question to show its answer, failed checks and what the judge said', async () => {
    await render([aRun()], aGoldenSet(35), [
      aResult(),
      aResult({
        key: 'nw-008',
        question: 'How did the indebtedness ratio change?',
        category: 'Compare',
        answer: 'It was 39.8% in 2025 [3].',
        passed: false,
        failedChecks: ['missing "41.1"'],
        searchHitRank: null,
        hitRank: null,
        faithfulness: 4,
        relevance: 3,
        unsupportedClaims: ['The section was not provided.'],
        judgeReason: 'The 2024 figure is not in the sources.',
      }),
      aResult({
        key: 'nw-029',
        question: 'What was Prologis’s occupancy?',
        category: 'Unanswerable',
        answer: null,
        error: 'The answer service is down.',
        faithfulness: null,
        relevance: null,
        judgeReason: null,
      }),
    ]);

    const [, failed, error] = rows('Results');
    expect(failed.slice(1)).toEqual(['Compare', 'Failed', 'Not found', '4.0', '3.0', '$0.011']);
    expect(error.slice(1)).toEqual(['Unanswerable', 'No answer', '–', '–', '–', '$0.011']);
    const open = [...page.querySelectorAll('[aria-expanded]')][1];
    expect(open.getAttribute('aria-expanded')).toBe('false');

    (open as HTMLButtonElement).click();
    await settle();

    expect(open.getAttribute('aria-expanded')).toBe('true');
    const details = text(page.querySelector('#result-nw-008'));
    expect(details).toContain('Failed checks missing "41.1"');
    expect(details).toContain('Answer It was 39.8% in 2025 [3].');
    expect(details).toContain('The judge The 2024 figure is not in the sources.');
    expect(details).toContain('Unsupported claims The section was not provided.');
  });

  it('shows only the failed questions when asked', async () => {
    await render([aRun()], aGoldenSet(35), [
      aResult(),
      aResult({ key: 'nw-002', passed: false, failedChecks: ['no citation'] }),
    ]);

    button('Only failed').click();
    await settle();

    expect(rows('Results').map((row) => row[0])).toEqual(['nw-002 What was the occupancy rate?']);
    expect(button('Only failed').getAttribute('aria-pressed')).toBe('true');
  });

  it('loads the results of the run that is chosen', async () => {
    const older = aRun({
      id: 'older',
      createdAt: '2026-12-25T23:18:31Z',
      judgePromptVersion: null,
    });
    await render([aRun(), older]);

    runButtons()[1].click();
    (await nextRequest(results('older'))).flush([aResult({ key: 'nw-005' })]);
    await settle();

    expect(rows('Results')[0][0]).toContain('nw-005');
    expect(text(page.querySelector('[data-line="calibration"]'))).toBe(
      'Run before the judge: no judge scores.',
    );
  });

  it('starts a run after confirming what it costs, then follows it', async () => {
    const older = aRun({ id: 'older', createdAt: '2026-12-25T23:18:31Z' });
    await render([aRun(), older]);
    runButtons()[1].click(); // looking at an older run: the new one must still be shown
    (await nextRequest(results('older'))).flush([]);
    await settle();

    button('Start a run…').click();
    await settle();
    const panel = page.querySelector('[data-panel="start"]');
    expect(text(panel)).toContain('Asks all 35 golden questions');
    expect(text(panel)).toContain('costs about $0.39');
    page.querySelector<HTMLInputElement>('input[value="None"]')!.click();
    await settle();

    button('Start run ($0.39)').click();
    const start = await nextRequest(RUNS, 'POST');
    expect(start.request.body).toEqual({ reranker: 'None' });
    start.flush({ runId: 'new' });
    (await nextRequest(RUNS)).flush([
      aRun({ id: 'new', status: 'Queued', reranker: 'None', passed: 0 }),
      aRun(),
      older,
    ]);
    (await nextRequest(results('new'))).flush([]);
    await settle();

    expect(page.querySelector('[data-panel="start"]')).toBeNull();
    expect(rows('Eval runs')[0].slice(1, 3)).toEqual(['Queued', 'No reranker']);
    expect(runButtons()[0].getAttribute('aria-pressed')).toBe('true');
    expect(button('Start a run…').disabled).toBe(true);
    expect(text(page.querySelector('#start-blocked'))).toBe('A run is in progress.');
    expect(rows('Results')).toEqual([['No results yet.']]);
  });

  it('says why a run did not start, and shows a run someone else started', async () => {
    await render();

    button('Start a run…').click();
    await settle();
    button('Start run ($0.39)').click();
    (await nextRequest(RUNS, 'POST')).flush(
      { code: 'run_in_progress' },
      { status: 409, statusText: 'Conflict' },
    );
    (await nextRequest(RUNS)).flush([aRun({ id: 'theirs', status: 'Running' }), aRun()]);
    (await nextRequest(results('theirs'))).flush([]);
    await settle();

    expect(text(page.querySelector('[data-panel="start"] ui-alert'))).toBe(
      'A run is in progress. Wait until it has finished.',
    );
  });

  it('cannot start a run without golden questions', async () => {
    await render([], []);

    expect(button('Start a run…').disabled).toBe(true);
    expect(text(page.querySelector('#start-blocked'))).toBe('Import a golden file first.');
    expect(rows('Eval runs')).toEqual([
      ['No runs yet. A run asks every golden question and scores the answers.'],
    ]);
  });

  it('keeps asking while a run is going, and stops once it has finished', async () => {
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] });
    const running = aRun({ status: 'Running', passed: 3 });
    await render([running], aGoldenSet(35), [aResult()]);
    http.expectNone(RUNS);

    vi.advanceTimersByTime(POLL_MS);
    (await nextRequest(RUNS)).flush([aRun({ status: 'Running', passed: 9 })]);
    (await nextRequest(results(running.id))).flush([aResult(), aResult({ key: 'nw-002' })]);
    await settle();
    expect(rows('Eval runs')[0][3]).toBe('9 / 35');
    expect(rows('Results')).toHaveLength(2);

    vi.advanceTimersByTime(POLL_MS);
    const list = await nextRequest(RUNS);
    (await nextRequest(results(running.id))).flush([aResult(), aResult({ key: 'nw-002' })]);
    list.flush([aRun()]);
    // Finished: the status changed, so its results load once more, complete.
    (await nextRequest(results(running.id))).flush([
      aResult(),
      aResult({ key: 'nw-002' }),
      aResult({ key: 'nw-003' }),
    ]);
    await settle();
    expect(rows('Results')).toHaveLength(3);

    vi.advanceTimersByTime(POLL_MS * 3);
    TestBed.tick();
    http.expectNone(RUNS);
    expect(rows('Eval runs')[0][1]).toBe('Finished');
  });

  it('offers to try again when the runs cannot be loaded', async () => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(EvalsPage);
    page = fixture.nativeElement;
    (await nextRequest(RUNS)).flush(null, { status: 500, statusText: 'Server Error' });
    (await nextRequest(GOLDEN)).flush(aGoldenSet(35));
    await settle();

    expect(text(page.querySelector('ui-alert'))).toBe('Could not load the runs. Try again');
    button('Try again').click();
    (await nextRequest(RUNS)).flush([aRun()]);
    (await nextRequest(results(aRun().id))).flush([]);
    await settle();

    expect(page.querySelector('ui-alert')).toBeNull();
    expect(rows('Eval runs')).toHaveLength(1);
  });

  it('shows why a run failed', async () => {
    await render([aRun({ status: 'Failed', error: 'The monthly AI budget is used up.' })]);

    expect(rows('Eval runs')[0][1]).toBe('Failed');
    expect(text(page.querySelector('[data-panel="results"] ui-alert'))).toBe(
      'The monthly AI budget is used up.',
    );
  });
});
