import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  linkedSignal,
  resource,
  signal,
} from '@angular/core';
import { firstValueFrom } from 'rxjs';
import type {
  EvalReranker,
  EvalResultView,
  EvalRunView,
  GoldenQuestionView,
  StartRunRequest,
  StartRunResponse,
} from '../../core/api/api-types';
import { Alert, Badge, Button, Card, Spinner } from '../../shared/ui';
import {
  calibration,
  categories,
  estimateUsd,
  formatTime,
  isActive,
  metric,
  ranks,
  rerankers,
  score,
  statuses,
} from './evals-format';
import { count, usd } from './usage-format';

const RUNS = '/api/v1/admin/evals/runs';
const GOLDEN = '/api/v1/admin/evals/golden-questions';

/** While a run is going, the page asks again this often: a question takes ~5 s. */
export const POLL_MS = 5_000;

/**
 * The evals (06 §2, 07 §5): the tenant's runs over its golden set, with retrieval scores, passed
 * checks and the judge's scores; starting a run, which is paid; and each question's result.
 */
@Component({
  selector: 'app-evals-page',
  imports: [Alert, Badge, Button, Card, Spinner],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="mb-4 flex flex-wrap items-center gap-3">
      <h1 class="text-2xl font-semibold">Evals</h1>
      <p class="text-sm text-ink-muted">
        @if (questionCount() !== null) {
          {{ count(questionCount()!) }} golden questions
        }
      </p>
      <div class="ml-auto flex items-center gap-3">
        @if (blocked(); as reason) {
          <span class="text-sm text-ink-muted" id="start-blocked">{{ reason }}</span>
        }
        <button
          uiButton
          [disabled]="!!blocked() || confirming()"
          [attr.aria-describedby]="blocked() ? 'start-blocked' : null"
          (click)="confirming.set(true)"
        >
          Start a run…
        </button>
      </div>
    </div>

    @if (confirming()) {
      <ui-card class="mb-4" data-panel="start">
        <h2 class="font-medium">Start a run</h2>
        <p class="mt-1 text-sm text-ink-muted">
          Asks all {{ count(questionCount() ?? 0) }} golden questions as the chat would, then checks
          and judges each answer. It takes a few minutes and costs about
          <strong class="text-ink">{{ usd(estimate()) }}</strong>, counted against this month's AI
          budget.
        </p>
        <fieldset class="mt-4">
          <legend class="text-sm font-medium">Reranker</legend>
          <div class="mt-2 flex flex-wrap gap-4 text-sm">
            @for (option of rerankerOptions; track option.value) {
              <label class="flex items-center gap-2">
                <input
                  type="radio"
                  name="reranker"
                  [value]="option.value"
                  [checked]="reranker() === option.value"
                  (change)="reranker.set(option.value)"
                />
                {{ option.label }}
              </label>
            }
          </div>
        </fieldset>
        @if (startError(); as error) {
          <ui-alert tone="error" class="mt-4">{{ error }}</ui-alert>
        }
        <div class="mt-4 flex gap-2">
          <button uiButton [loading]="starting()" (click)="start()">
            Start run ({{ usd(estimate()) }})
          </button>
          <button uiButton variant="ghost" [disabled]="starting()" (click)="cancel()">
            Cancel
          </button>
        </div>
      </ui-card>
    }

    @if (runs.error()) {
      <ui-alert tone="error" class="mb-4">
        Could not load the runs.
        <button uiButton variant="ghost" size="sm" class="ml-2" (click)="runs.reload()">
          Try again
        </button>
      </ui-alert>
    }

    @if (runList(); as list) {
      <ui-card class="mb-4 overflow-x-auto">
        <h2 class="mb-2 font-medium">Runs</h2>
        <table class="w-full text-left text-sm tabular-nums" aria-label="Eval runs">
          <thead class="border-b border-line text-ink-muted">
            <tr>
              <th scope="col" class="py-2 pr-4 font-medium">Started</th>
              <th scope="col" class="py-2 pr-4 font-medium">Status</th>
              <th scope="col" class="py-2 pr-4 font-medium">Reranker</th>
              <th scope="col" class="py-2 pr-4 text-right font-medium">Passed</th>
              <th scope="col" class="py-2 pr-4 text-right font-medium">
                <abbr title="After hybrid search → after reranking">Recall&#64;5</abbr>
              </th>
              <th scope="col" class="py-2 pr-4 text-right font-medium">
                <abbr title="After hybrid search → after reranking">MRR</abbr>
              </th>
              <th scope="col" class="py-2 pr-4 text-right font-medium">Faithfulness</th>
              <th scope="col" class="py-2 pr-4 text-right font-medium">Relevance</th>
              <th scope="col" class="py-2 text-right font-medium">Cost</th>
            </tr>
          </thead>
          <tbody>
            @for (run of list; track run.id) {
              <tr
                class="border-b border-line last:border-0"
                [class.bg-brand-50]="run.id === selected()?.id"
              >
                <th scope="row" class="py-2 pr-4 font-normal">
                  <button
                    type="button"
                    class="text-brand-700 underline-offset-2 hover:underline"
                    [attr.aria-pressed]="run.id === selected()?.id"
                    (click)="selectedId.set(run.id)"
                  >
                    {{ formatTime(run.createdAt) }}
                  </button>
                </th>
                <td class="py-2 pr-4">
                  <ui-badge [tone]="statuses[run.status].tone">
                    @if (isActive(run)) {
                      <ui-spinner size="sm" />
                    }
                    {{ statuses[run.status].label }}
                  </ui-badge>
                </td>
                <td class="py-2 pr-4">{{ rerankers[run.reranker] }}</td>
                <td class="py-2 pr-4 text-right">{{ run.passed }} / {{ run.questions }}</td>
                <td class="py-2 pr-4 text-right">
                  {{ metric(run.searchRecallAt5) }} → {{ metric(run.recallAt5) }}
                </td>
                <td class="py-2 pr-4 text-right">
                  {{ metric(run.searchMrr) }} → {{ metric(run.mrr) }}
                </td>
                <td class="py-2 pr-4 text-right">{{ score(run.faithfulness) }}</td>
                <td class="py-2 pr-4 text-right">{{ score(run.relevance) }}</td>
                <td class="py-2 text-right font-medium">{{ usd(run.totalCostUsd) }}</td>
              </tr>
            } @empty {
              <tr>
                <td colspan="9" class="py-2 text-ink-muted">
                  No runs yet. A run asks every golden question and scores the answers.
                </td>
              </tr>
            }
          </tbody>
        </table>
      </ui-card>
    } @else if (runs.isLoading()) {
      <p class="text-ink-muted">Loading…</p>
    }

    @if (selected(); as run) {
      <ui-card class="overflow-x-auto" data-panel="results">
        <div class="mb-2 flex flex-wrap items-center gap-3">
          <h2 class="font-medium">Results of {{ formatTime(run.createdAt) }}</h2>
          <button
            uiButton
            size="sm"
            class="ml-auto"
            [variant]="onlyFailed() ? 'secondary' : 'ghost'"
            [attr.aria-pressed]="onlyFailed()"
            (click)="onlyFailed.set(!onlyFailed())"
          >
            Only failed
          </button>
        </div>
        <p class="mb-1 text-sm text-ink-muted" data-line="calibration">{{ calibration(run) }}</p>
        <p class="mb-3 text-sm text-ink-muted">
          Answer prompt {{ run.promptVersion }} · {{ rerankers[run.reranker] }}
        </p>
        @if (run.error) {
          <ui-alert tone="error" class="mb-3">{{ run.error }}</ui-alert>
        }
        @if (results.error()) {
          <ui-alert tone="error" class="mb-3">
            Could not load the results.
            <button uiButton variant="ghost" size="sm" class="ml-2" (click)="results.reload()">
              Try again
            </button>
          </ui-alert>
        }

        @if (resultList(); as rows) {
          <table class="w-full text-left text-sm tabular-nums" aria-label="Results">
            <thead class="border-b border-line text-ink-muted">
              <tr>
                <th scope="col" class="py-2 pr-4 font-medium">Question</th>
                <th scope="col" class="py-2 pr-4 font-medium">Category</th>
                <th scope="col" class="py-2 pr-4 font-medium">Checks</th>
                <th scope="col" class="py-2 pr-4 text-right font-medium">
                  <abbr title="Rank of the right page after hybrid search → after reranking"
                    >Right page</abbr
                  >
                </th>
                <th scope="col" class="py-2 pr-4 text-right font-medium">Faithfulness</th>
                <th scope="col" class="py-2 pr-4 text-right font-medium">Relevance</th>
                <th scope="col" class="py-2 text-right font-medium">Cost</th>
              </tr>
            </thead>
            <tbody>
              @for (row of visible(); track row.key) {
                <tr class="border-b border-line last:border-0 align-top">
                  <th scope="row" class="py-2 pr-4 font-normal">
                    <button
                      type="button"
                      class="text-left"
                      [attr.aria-expanded]="isOpen(row.key)"
                      [attr.aria-controls]="'result-' + row.key"
                      (click)="toggle(row.key)"
                    >
                      <span class="font-medium text-brand-700">{{ row.key }}</span>
                      <span class="block text-ink">{{ row.question }}</span>
                    </button>
                  </th>
                  <td class="py-2 pr-4">{{ categories[row.category] }}</td>
                  <td class="py-2 pr-4">
                    @if (row.error) {
                      <ui-badge tone="neutral">No answer</ui-badge>
                    } @else if (row.passed) {
                      <ui-badge tone="success">Passed</ui-badge>
                    } @else {
                      <ui-badge tone="error">Failed</ui-badge>
                    }
                  </td>
                  <td class="py-2 pr-4 text-right">
                    {{
                      row.category === 'Unanswerable' ? '–' : ranks(row.searchHitRank, row.hitRank)
                    }}
                  </td>
                  <td class="py-2 pr-4 text-right" [class.text-red-700]="low(row.faithfulness)">
                    {{ score(row.faithfulness) }}
                  </td>
                  <td class="py-2 pr-4 text-right" [class.text-red-700]="low(row.relevance)">
                    {{ score(row.relevance) }}
                  </td>
                  <td class="py-2 text-right">{{ usd(row.costUsd) }}</td>
                </tr>
                @if (isOpen(row.key)) {
                  <tr class="border-b border-line" [id]="'result-' + row.key">
                    <td colspan="7" class="pb-4">
                      <dl class="grid gap-3 rounded-control bg-canvas p-4 text-sm">
                        @if (row.failedChecks.length > 0) {
                          <div>
                            <dt class="font-medium">Failed checks</dt>
                            <dd>
                              <ul class="list-disc pl-5">
                                @for (check of row.failedChecks; track check) {
                                  <li>{{ check }}</li>
                                }
                              </ul>
                            </dd>
                          </div>
                        }
                        @if (row.error) {
                          <div>
                            <dt class="font-medium">Error</dt>
                            <dd>{{ row.error }}</dd>
                          </div>
                        }
                        @if (row.answer !== null) {
                          <div>
                            <dt class="font-medium">Answer</dt>
                            <!-- As text: an eval shows exactly what the model wrote, Markdown included. -->
                            <dd class="whitespace-pre-wrap">{{ row.answer }}</dd>
                          </div>
                        }
                        @if (row.judgeReason) {
                          <div>
                            <dt class="font-medium">The judge</dt>
                            <dd>{{ row.judgeReason }}</dd>
                          </div>
                        }
                        @if (row.unsupportedClaims.length > 0) {
                          <div>
                            <dt class="font-medium">Unsupported claims</dt>
                            <dd>
                              <ul class="list-disc pl-5">
                                @for (claim of row.unsupportedClaims; track $index) {
                                  <li>{{ claim }}</li>
                                }
                              </ul>
                            </dd>
                          </div>
                        }
                        <div class="text-ink-muted">
                          {{ row.route ?? 'No route' }} · {{ count(row.latencyMs) }} ms
                        </div>
                      </dl>
                    </td>
                  </tr>
                }
              } @empty {
                <tr>
                  <td colspan="7" class="py-2 text-ink-muted">
                    {{
                      onlyFailed() && rows.length > 0 ? 'Every question passed.' : 'No results yet.'
                    }}
                  </td>
                </tr>
              }
            </tbody>
          </table>
        } @else if (results.isLoading()) {
          <p class="text-ink-muted">Loading…</p>
        }
      </ui-card>
    }
  `,
})
export class EvalsPage {
  protected readonly statuses = statuses;
  protected readonly rerankers = rerankers;
  protected readonly categories = categories;
  protected readonly metric = metric;
  protected readonly score = score;
  protected readonly ranks = ranks;
  protected readonly calibration = calibration;
  protected readonly isActive = isActive;
  protected readonly usd = usd;
  protected readonly count = count;
  protected readonly formatTime = (iso: string) => formatTime(iso);
  protected readonly rerankerOptions: { value: EvalReranker; label: string }[] = [
    { value: 'CrossEncoder', label: 'Cross-encoder, as the chat' },
    { value: 'None', label: 'No reranker: hybrid search order (ADR-003)' },
  ];

  private readonly http = inject(HttpClient);

  protected readonly runs = resource({
    loader: () => firstValueFrom(this.http.get<EvalRunView[]>(RUNS)),
  });

  protected readonly golden = resource({
    loader: () => firstValueFrom(this.http.get<GoldenQuestionView[]>(GOLDEN)),
  });

  /** The last list loaded: it stays while the page asks again, and when asking again fails. */
  protected readonly runList = linkedSignal<EvalRunView[] | undefined, EvalRunView[] | undefined>({
    source: () => (this.runs.hasValue() ? this.runs.value() : undefined),
    computation: (next, previous) => next ?? previous?.value,
  });

  /**
   * The run chosen in the list; the newest until one is. A run just started is chosen before the
   * list has it: until then the run shown stays, so no other run's results load meanwhile.
   */
  protected readonly selectedId = signal<string | null>(null);
  protected readonly selected = linkedSignal<
    { list: EvalRunView[]; id: string | null },
    EvalRunView | undefined
  >({
    source: () => ({ list: this.runList() ?? [], id: this.selectedId() }),
    computation: ({ list, id }, previous) =>
      list.find((run) => run.id === id) ?? (id === null ? list[0] : previous?.value),
  });

  /** Changes only with another run or another status, not with every load of the list. */
  private readonly selectedKey = computed(
    () => {
      const run = this.selected();
      return run && { id: run.id, status: run.status };
    },
    { equal: (a, b) => a?.id === b?.id && a?.status === b?.status },
  );

  protected readonly results = resource({
    params: () => this.selectedKey(),
    loader: ({ params }) =>
      firstValueFrom(this.http.get<EvalResultView[]>(`${RUNS}/${params.id}/results`)),
  });

  /** The selected run's results; while they load again for the same run, the old ones stay. */
  protected readonly resultList = linkedSignal<
    { id: string | undefined; rows: EvalResultView[] | undefined },
    EvalResultView[] | undefined
  >({
    source: () => ({
      id: this.selectedKey()?.id,
      rows: this.results.hasValue() ? this.results.value() : undefined,
    }),
    computation: (next, previous) =>
      next.rows ?? (previous && previous.source.id === next.id ? previous.value : undefined),
  });

  protected readonly onlyFailed = signal(false);
  protected readonly visible = computed(() => {
    const rows = this.resultList() ?? [];
    return this.onlyFailed() ? rows.filter((row) => !row.passed) : rows;
  });

  private readonly open = signal<ReadonlySet<string>>(new Set());
  protected readonly isOpen = (key: string) => this.open().has(key);

  protected readonly questionCount = computed(() =>
    this.golden.hasValue() ? this.golden.value().length : null,
  );
  protected readonly estimate = computed(() =>
    estimateUsd(this.questionCount() ?? 0, this.runList() ?? []),
  );

  /** Why a run cannot start now; null when it can. */
  protected readonly blocked = computed(() => {
    if ((this.runList() ?? []).some(isActive)) {
      return 'A run is in progress.';
    }
    if (this.questionCount() === 0) {
      return 'Import a golden file first.';
    }
    return null;
  });

  protected readonly confirming = signal(false);
  protected readonly reranker = signal<EvalReranker>('CrossEncoder');
  protected readonly starting = signal(false);
  protected readonly startError = signal<string | null>(null);

  constructor() {
    // While a run is going, ask again after every answer that came: each load sets a new list, so
    // this runs again. When asking fails, the list stays the same and the asking stops (Try again).
    effect((onCleanup) => {
      const list = this.runList();
      if (!list?.some(isActive)) {
        return;
      }
      const timer = setTimeout(() => {
        this.runs.reload();
        if (isActive(this.selected())) {
          this.results.reload();
        }
      }, POLL_MS);
      onCleanup(() => clearTimeout(timer));
    });
  }

  protected toggle(key: string): void {
    const open = new Set(this.open());
    if (!open.delete(key)) {
      open.add(key);
    }
    this.open.set(open);
  }

  protected low = (value: number | null) => value !== null && value <= 3;

  protected cancel(): void {
    this.confirming.set(false);
    this.startError.set(null);
  }

  protected async start(): Promise<void> {
    this.starting.set(true);
    this.startError.set(null);
    try {
      const body: StartRunRequest = { reranker: this.reranker() };
      const { runId } = await firstValueFrom(this.http.post<StartRunResponse>(RUNS, body));
      this.confirming.set(false);
      this.selectedId.set(runId);
      this.runs.reload();
    } catch (error) {
      this.startError.set(startErrorText(error));
      if (problemCode(error) === 'run_in_progress') {
        this.runs.reload(); // someone else started one: show it
      }
    } finally {
      this.starting.set(false);
    }
  }
}

function problemCode(error: unknown): string | undefined {
  return error instanceof HttpErrorResponse
    ? (error.error as { code?: string } | null)?.code
    : undefined;
}

function startErrorText(error: unknown): string {
  switch (problemCode(error)) {
    case 'run_in_progress':
      return 'A run is in progress. Wait until it has finished.';
    case 'no_golden_questions':
      return 'There are no golden questions. Import a golden file first.';
    default:
      return 'Could not start the run. Try again.';
  }
}
