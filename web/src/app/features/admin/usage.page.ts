import { HttpClient } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  linkedSignal,
  resource,
  signal,
} from '@angular/core';
import { firstValueFrom } from 'rxjs';
import type { UsageReport } from '../../core/api/api-types';
import { Alert, Button, Card, Progress, type ProgressTone } from '../../shared/ui';
import { CostChart } from './cost-chart';
import { count, lastDays, percent, purposes, tokens, usd } from './usage-format';

/** The ranges an admin can pick: the last 7, 30 or 90 days, today included. */
export const RANGES = [7, 30, 90] as const;
export type Range = (typeof RANGES)[number];

const budgetTones: Record<UsageReport['budget']['level'], ProgressTone> = {
  Ok: 'brand',
  Warning: 'warning',
  UsedUp: 'error',
};

/**
 * What the tenant's AI calls cost (06 §2, 07 §6): the budget of this month with its warning from
 * 80% (07 §7), the totals of the chosen days, cost per day, and by purpose and model.
 */
@Component({
  selector: 'app-usage-page',
  imports: [Alert, Button, Card, CostChart, Progress],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="mb-4 flex flex-wrap items-center gap-3">
      <h1 class="text-2xl font-semibold">Usage</h1>
      <div class="ml-auto flex gap-1" role="group" aria-label="Days">
        @for (option of ranges; track option) {
          <button
            uiButton
            size="sm"
            [variant]="option === range() ? 'secondary' : 'ghost'"
            [attr.aria-pressed]="option === range()"
            (click)="range.set(option)"
          >
            Last {{ option }} days
          </button>
        }
      </div>
    </div>

    @if (usage.error()) {
      <ui-alert tone="error" class="mb-4">
        Could not load the usage.
        <button uiButton variant="ghost" size="sm" class="ml-2" (click)="usage.reload()">
          Try again
        </button>
      </ui-alert>
    }

    @if (report(); as report) {
      @switch (report.budget.level) {
        @case ('Warning') {
          <ui-alert tone="warning" class="mb-4">
            <strong>Warning:</strong> {{ percent(report.budget.usedShare) }} of this month's AI
            budget is used ({{ usd(report.budget.spentUsd) }} of
            {{ usd(report.budget.budgetUsd) }}). At 100%, questions are refused until next month.
          </ui-alert>
        }
        @case ('UsedUp') {
          <ui-alert tone="error" class="mb-4">
            <strong>Budget used up:</strong> {{ usd(report.budget.spentUsd) }} of
            {{ usd(report.budget.budgetUsd) }} this month. Questions are refused until next month,
            or until the budget is raised.
          </ui-alert>
        }
      }

      <!-- While other days load, the old figures stay, dimmed: no jump, no flash. -->
      <div
        class="transition-opacity"
        [class.opacity-50]="usage.isLoading()"
        [attr.aria-busy]="usage.isLoading()"
      >
        <div class="mb-4 grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
          <ui-card data-tile="budget">
            <h2 class="text-sm text-ink-muted">Budget this month</h2>
            <p class="mt-1 text-2xl font-semibold">{{ percent(report.budget.usedShare) }}</p>
            <ui-progress
              class="mt-2"
              [value]="report.budget.usedShare"
              [tone]="budgetTone()"
              label="Budget used this month"
            />
            <p class="mt-2 text-sm text-ink-muted">
              {{ usd(report.budget.spentUsd) }} of {{ usd(report.budget.budgetUsd) }}
            </p>
          </ui-card>
          <ui-card data-tile="cost">
            <h2 class="text-sm text-ink-muted">Cost</h2>
            <p class="mt-1 text-2xl font-semibold">{{ usd(report.totals.costUsd) }}</p>
            <p class="mt-2 text-sm text-ink-muted">{{ count(report.totals.calls) }} AI calls</p>
          </ui-card>
          <ui-card data-tile="question">
            <h2 class="text-sm text-ink-muted">Cost per question</h2>
            <p class="mt-1 text-2xl font-semibold">
              {{ usd(report.totals.averageQuestionCostUsd) }}
            </p>
            <p class="mt-2 text-sm text-ink-muted">
              p95 {{ usd(report.totals.p95QuestionCostUsd) }} ·
              {{ count(report.totals.questions) }} questions
            </p>
          </ui-card>
          <ui-card data-tile="cache">
            <h2 class="text-sm text-ink-muted">Saved by prompt caching</h2>
            <p class="mt-1 text-2xl font-semibold">{{ usd(report.totals.cacheSavingsUsd) }}</p>
            <p class="mt-2 text-sm text-ink-muted">
              {{ percent(report.totals.cacheHitShare) }} of prompt tokens from the cache
            </p>
          </ui-card>
        </div>

        <ui-card class="mb-4">
          <h2 class="mb-4 font-medium">Cost per day</h2>
          <app-cost-chart [days]="report.days" [from]="report.from" [to]="report.to" />
        </ui-card>

        <div class="grid gap-4 lg:grid-cols-2">
          <ui-card class="overflow-x-auto">
            <h2 class="mb-2 font-medium">By purpose</h2>
            <table class="w-full text-left text-sm tabular-nums" aria-label="Cost by purpose">
              <thead class="border-b border-line text-ink-muted">
                <tr>
                  <th scope="col" class="py-2 pr-4 font-medium">Purpose</th>
                  <th scope="col" class="py-2 pr-4 text-right font-medium">Calls</th>
                  <th scope="col" class="py-2 pr-4 text-right font-medium">Tokens in / out</th>
                  <th scope="col" class="py-2 text-right font-medium">Cost</th>
                </tr>
              </thead>
              <tbody>
                @for (row of report.purposes; track row.purpose) {
                  <tr class="border-b border-line last:border-0">
                    <th scope="row" class="py-2 pr-4 font-normal">
                      <span class="flex items-center gap-2">
                        <span
                          class="size-2.5 rounded-sm"
                          [class]="purposes[row.purpose].colour"
                          aria-hidden="true"
                        ></span>
                        {{ purposes[row.purpose].label }}
                      </span>
                    </th>
                    <td class="py-2 pr-4 text-right">{{ count(row.calls) }}</td>
                    <td class="py-2 pr-4 text-right">
                      {{ tokens(row.inputTokens) }} / {{ tokens(row.outputTokens) }}
                    </td>
                    <td class="py-2 text-right font-medium">{{ usd(row.costUsd) }}</td>
                  </tr>
                } @empty {
                  <tr>
                    <td colspan="4" class="py-2 text-ink-muted">No AI calls on these days.</td>
                  </tr>
                }
              </tbody>
            </table>
          </ui-card>

          <ui-card class="overflow-x-auto">
            <h2 class="mb-2 font-medium">By model</h2>
            <table class="w-full text-left text-sm tabular-nums" aria-label="Cost by model">
              <thead class="border-b border-line text-ink-muted">
                <tr>
                  <th scope="col" class="py-2 pr-4 font-medium">Model</th>
                  <th scope="col" class="py-2 pr-4 text-right font-medium">Calls</th>
                  <th scope="col" class="py-2 pr-4 text-right font-medium">Cache read</th>
                  <th scope="col" class="py-2 pr-4 text-right font-medium">Saved</th>
                  <th scope="col" class="py-2 text-right font-medium">Cost</th>
                </tr>
              </thead>
              <tbody>
                @for (row of report.models; track row.model) {
                  <tr class="border-b border-line last:border-0">
                    <th scope="row" class="py-2 pr-4 font-normal">{{ row.model }}</th>
                    <td class="py-2 pr-4 text-right">{{ count(row.calls) }}</td>
                    <td class="py-2 pr-4 text-right">{{ tokens(row.cacheReadTokens) }}</td>
                    <td class="py-2 pr-4 text-right">{{ usd(row.cacheSavingsUsd) }}</td>
                    <td class="py-2 text-right font-medium">{{ usd(row.costUsd) }}</td>
                  </tr>
                } @empty {
                  <tr>
                    <td colspan="5" class="py-2 text-ink-muted">No AI calls on these days.</td>
                  </tr>
                }
              </tbody>
            </table>
          </ui-card>
        </div>
      </div>
    } @else if (usage.isLoading()) {
      <p class="text-ink-muted">Loading…</p>
    }
  `,
})
export class UsagePage {
  protected readonly ranges = RANGES;
  protected readonly purposes = purposes;
  protected readonly usd = usd;
  protected readonly tokens = tokens;
  protected readonly count = count;
  protected readonly percent = percent;

  protected readonly range = signal<Range>(30);

  private readonly http = inject(HttpClient);

  // resource() is in the app's first download already; httpResource and rxResource would add to
  // it. When other days are chosen, the answer for the old ones is ignored.
  protected readonly usage = resource({
    params: () => lastDays(this.range()),
    loader: ({ params }) =>
      firstValueFrom(this.http.get<UsageReport>('/api/v1/admin/usage', { params })),
  });

  /** The last report loaded: it stays while other days load, or when loading them fails. */
  protected readonly report = linkedSignal<UsageReport | undefined, UsageReport | undefined>({
    source: () => (this.usage.hasValue() ? this.usage.value() : undefined),
    computation: (next, previous) => next ?? previous?.value,
  });

  protected readonly budgetTone = computed(() => {
    const level = this.report()?.budget.level ?? 'Ok';
    return budgetTones[level];
  });
}
