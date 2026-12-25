import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
  TestRequest,
} from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import type { UsageReport } from '../../core/api/api-types';
import { aUsageReport } from './admin.testing';
import { UsagePage } from './usage.page';

describe('UsagePage', () => {
  let fixture: ComponentFixture<UsagePage>;
  let http: HttpTestingController;
  let page: HTMLElement;

  beforeEach(() => {
    // Only the clock: the report is asked for by UTC day.
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-03-11T10:00:00Z'));
  });

  afterEach(() => {
    http.verify();
    vi.useRealTimers();
  });

  async function render(report: UsageReport = aUsageReport()): Promise<TestRequest> {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(UsagePage);
    page = fixture.nativeElement;
    const request = await nextRequest();
    request.flush(report);
    await fixture.whenStable();
    return request;
  }

  /**
   * The page's next request. Not after whenStable(): the page is not stable while the report
   * loads, so that would wait for ever (as in pdf-viewer.spec).
   */
  async function nextRequest(): Promise<TestRequest> {
    TestBed.tick();
    return vi.waitFor(() => http.expectOne((r) => r.url === '/api/v1/admin/usage'));
  }

  const text = (element: Element | null) => element?.textContent?.replace(/\s+/g, ' ').trim();
  /** A tile's lines (title, figure, note), one after the other. */
  const tile = (name: string) =>
    [...(page.querySelector(`[data-tile="${name}"]`)?.children ?? [])]
      .map((line) => text(line))
      .filter(Boolean)
      .join(' ');
  const alert = () => page.querySelector('ui-alert');
  const button = (label: string) =>
    [...page.querySelectorAll('button')].find((b) => b.textContent?.trim() === label)!;
  const rows = (table: string) =>
    [...page.querySelectorAll(`table[aria-label="${table}"] tbody tr`)].map((row) =>
      [...row.children].map((cell) => text(cell)),
    );

  it('asks for the last 30 days, today included, by UTC day', async () => {
    const request = await render();

    expect(request.request.params.get('from')).toBe('2026-02-10');
    expect(request.request.params.get('to')).toBe('2026-03-11');
    expect(button('Last 30 days').getAttribute('aria-pressed')).toBe('true');
  });

  it('shows the budget and the totals of the days', async () => {
    await render();

    expect(tile('budget')).toBe('Budget this month 33% $1.00 of $3.00');
    expect(tile('cost')).toBe('Cost $0.017 5 AI calls');
    expect(tile('question')).toBe('Cost per question $0.0085 p95 $0.012 · 2 questions');
    expect(tile('cache')).toBe(
      'Saved by prompt caching $0.0018 20% of prompt tokens from the cache',
    );
    expect(alert()).toBeNull(); // a third of the budget: nothing to warn about
  });

  it('warns from 80% of the monthly budget', async () => {
    await render(
      aUsageReport({
        budget: { spentUsd: 3.0171, budgetUsd: 3.5, usedShare: 0.862, level: 'Warning' },
      }),
    );

    expect(alert()?.getAttribute('role')).toBe('status');
    expect(text(alert())).toBe(
      "Warning: 86% of this month's AI budget is used ($3.02 of $3.50). At 100%, questions are refused until next month.",
    );
    const bar = page.querySelector('[data-tile="budget"] [role="progressbar"]')!;
    expect(bar.className).toContain('bg-amber-100');
  });

  it('says so at once when the budget is used up', async () => {
    await render(
      aUsageReport({
        budget: { spentUsd: 3.52, budgetUsd: 3.5, usedShare: 1.0057, level: 'UsedUp' },
      }),
    );

    expect(alert()?.getAttribute('role')).toBe('alert');
    expect(text(alert())).toContain('Budget used up: $3.52 of $3.50 this month.');
    expect(tile('budget')).toContain('100%');
  });

  it('loads other days, keeping the old figures dimmed until they come', async () => {
    await render();

    button('Last 7 days').click();
    const request = await nextRequest();

    expect(request.request.params.get('from')).toBe('2026-03-05');
    expect(tile('cost')).toContain('$0.017'); // still the 30 days
    expect(page.querySelector('[aria-busy="true"]')?.classList).toContain('opacity-50');

    request.flush(aUsageReport({ totals: { ...aUsageReport().totals, costUsd: 0.5 } }));
    await fixture.whenStable();

    expect(tile('cost')).toContain('$0.50');
    expect(page.querySelector('[aria-busy="true"]')).toBeNull();
    expect(button('Last 7 days').getAttribute('aria-pressed')).toBe('true');
  });

  it('says so when the report cannot be loaded, and tries again', async () => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(UsagePage);
    page = fixture.nativeElement;
    (await nextRequest()).flush(null, { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();

    expect(text(alert())).toContain('Could not load the usage.');

    button('Try again').click();
    (await nextRequest()).flush(aUsageReport());
    await fixture.whenStable();

    expect(alert()).toBeNull();
    expect(tile('cost')).toContain('$0.017');
  });

  it('splits the cost by purpose and by model', async () => {
    await render();

    expect(rows('Cost by purpose')).toEqual([
      ['Answers', '2', '1.8K / 120', '$0.014'],
      ['Question planning', '2', '1.8K / 120', '$0.003'],
      ['Document embeddings', '1', '900 / 0', '$0.0001'],
    ]);
    expect(rows('Cost by model')).toEqual([['claude-sonnet-5-5', '2', '1K', '$0.0018', '$0.014']]);
  });
});
