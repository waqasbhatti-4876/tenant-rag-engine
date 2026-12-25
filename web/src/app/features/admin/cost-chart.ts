import { ChangeDetectionStrategy, Component, computed, input, linkedSignal } from '@angular/core';
import type { DailyCost, LlmPurpose } from '../../core/api/api-types';
import { daysBetween, formatDay, purposeOrder, purposes, usd } from './usage-format';

interface Part {
  purpose: LlmPurpose;
  label: string;
  colour: string;
  cost: number;
  /** Its share of the day, in percent: what it grows by in the stack. */
  percent: number;
}

/** One day: its parts in purpose order, from the baseline up. */
interface Column {
  day: string;
  label: string;
  total: number;
  parts: Part[];
}

/** A round top for the axis, in at most four steps of 1, 2 or 5 times a power of ten. */
export function niceScale(max: number): { top: number; ticks: number[] } {
  if (max <= 0) {
    return { top: 1, ticks: [0] };
  }
  const rough = max / 4;
  const power = 10 ** Math.floor(Math.log10(rough));
  const step = [1, 2, 5, 10].map((m) => m * power).find((s) => s >= rough)!;
  const steps = Math.ceil(max / step - 1e-9);
  const ticks = Array.from({ length: steps + 1 }, (_, i) => Number((i * step).toPrecision(12)));
  return { top: ticks[steps], ticks };
}

/**
 * Cost per day, stacked by purpose (07 §6). Every day of the range has a column, also the days
 * without calls. Hover or the arrow keys show a day's figures; the table below has them all.
 */
@Component({
  selector: 'app-cost-chart',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'block' },
  template: `
    @if (shown().length === 0) {
      <p class="py-8 text-center text-sm text-ink-muted">No AI calls on these days.</p>
    } @else {
      <ul class="mb-4 flex flex-wrap gap-x-4 gap-y-1 text-sm text-ink-muted" aria-label="Purposes">
        @for (item of shown(); track item.purpose) {
          <li class="flex items-center gap-1.5">
            <span class="size-2.5 rounded-sm" [class]="item.colour" aria-hidden="true"></span>
            {{ item.label }}
          </li>
        }
      </ul>

      <div class="flex gap-2">
        <div
          class="relative h-56 w-14 shrink-0 text-right text-xs tabular-nums text-ink-muted"
          aria-hidden="true"
        >
          @for (tick of scale().ticks; track tick) {
            <span class="absolute right-0 translate-y-1/2" [style.bottom.%]="height(tick)">
              {{ usd(tick) }}
            </span>
          }
        </div>

        <div class="min-w-0 flex-1">
          <div
            class="relative h-56"
            tabindex="0"
            role="group"
            aria-label="Cost per day. Use the arrow keys to read each day."
            (keydown)="move($event)"
            (focus)="active() === null && active.set(columns().length - 1)"
            (blur)="active.set(null)"
            (pointerleave)="active.set(null)"
          >
            @for (tick of scale().ticks; track tick) {
              <div
                class="absolute inset-x-0 border-t"
                [class]="tick === 0 ? 'border-ink-muted/40' : 'border-line'"
                [style.bottom.%]="height(tick)"
                aria-hidden="true"
              ></div>
            }

            <div class="absolute inset-0 flex" aria-hidden="true">
              @for (column of columns(); track column.day; let i = $index) {
                <div
                  data-day
                  class="flex h-full flex-1 items-end justify-center transition-opacity"
                  [class.opacity-40]="active() !== null && active() !== i"
                  (pointerenter)="active.set(i)"
                >
                  @if (column.total > 0) {
                    <!-- The gaps show the surface: 2px between the parts of a day. -->
                    <div
                      class="flex w-[70%] max-w-6 flex-col-reverse gap-[2px] overflow-hidden rounded-t bg-surface"
                      [style.height.%]="height(column.total)"
                    >
                      @for (part of column.parts; track part.purpose) {
                        <div
                          data-part
                          [attr.data-purpose]="part.purpose"
                          class="min-h-px basis-0"
                          [class]="part.colour"
                          [style.flex-grow]="part.percent"
                        ></div>
                      }
                    </div>
                  }
                </div>
              }
            </div>

            @if (activeColumn(); as column) {
              <div
                role="status"
                class="pointer-events-none absolute top-0 z-10 w-max min-w-40 rounded-control border border-line bg-surface px-3 py-2 text-sm shadow-md"
                [class]="tooltipAlign()"
                [style.left.%]="tooltipLeft()"
              >
                <div class="text-ink-muted">{{ column.label }}</div>
                <div class="font-semibold">{{ usd(column.total) }}</div>
                @for (part of column.parts; track part.purpose) {
                  <div class="flex items-center gap-2">
                    <span class="h-0.5 w-3" [class]="part.colour" aria-hidden="true"></span>
                    <span class="font-medium tabular-nums">{{ usd(part.cost) }}</span>
                    <span class="text-ink-muted">{{ part.label }}</span>
                  </div>
                }
              </div>
            }
          </div>

          <div class="mt-1 flex h-4 text-xs text-ink-muted" aria-hidden="true">
            @for (column of columns(); track column.day; let i = $index) {
              <span class="relative flex-1">
                @if (i % labelEvery() === 0) {
                  <span class="absolute left-1/2 -translate-x-1/2 whitespace-nowrap">
                    {{ column.label }}
                  </span>
                }
              </span>
            }
          </div>
        </div>
      </div>

      <details class="mt-4 text-sm">
        <summary class="cursor-pointer text-ink-muted hover:text-ink">Show as a table</summary>
        <div class="mt-2 max-h-80 overflow-auto">
          <table class="w-full text-left tabular-nums">
            <thead class="border-b border-line text-ink-muted">
              <tr>
                <th scope="col" class="py-2 pr-4 font-medium">Day</th>
                @for (item of shown(); track item.purpose) {
                  <th scope="col" class="py-2 pr-4 text-right font-medium">{{ item.label }}</th>
                }
                <th scope="col" class="py-2 text-right font-medium">Total</th>
              </tr>
            </thead>
            <tbody>
              @for (column of columns(); track column.day) {
                <tr class="border-b border-line last:border-0">
                  <th scope="row" class="py-1.5 pr-4 font-normal">{{ column.label }}</th>
                  @for (item of shown(); track item.purpose) {
                    <td class="py-1.5 pr-4 text-right">{{ usd(costOf(column, item.purpose)) }}</td>
                  }
                  <td class="py-1.5 text-right font-medium">{{ usd(column.total) }}</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      </details>
    }
  `,
})
export class CostChart {
  readonly days = input.required<DailyCost[]>();
  /** The report's first and last day: every day between gets a column. */
  readonly from = input.required<string>();
  readonly to = input.required<string>();

  protected readonly usd = usd;

  protected readonly columns = computed<Column[]>(() => {
    const costs = new Map<string, number>();
    for (const { day, purpose, costUsd } of this.days()) {
      costs.set(`${day} ${purpose}`, (costs.get(`${day} ${purpose}`) ?? 0) + costUsd);
    }
    return daysBetween(this.from(), this.to()).map((day) => {
      const costed = purposeOrder
        .map((purpose) => ({
          purpose,
          ...purposes[purpose],
          cost: costs.get(`${day} ${purpose}`) ?? 0,
        }))
        .filter((part) => part.cost > 0);
      const total = costed.reduce((sum, part) => sum + part.cost, 0);
      // Shares in percent add up to 100: flex-grow values under 1 in total would leave the bar empty.
      const parts = costed.map((part) => ({ ...part, percent: (part.cost / total) * 100 }));
      return { day, label: formatDay(day), total, parts };
    });
  });

  /** The purposes with any cost on these days, for the legend and the table. */
  protected readonly shown = computed(() =>
    purposeOrder
      .filter((purpose) => this.days().some((d) => d.purpose === purpose && d.costUsd > 0))
      .map((purpose) => ({ purpose, ...purposes[purpose] })),
  );

  protected readonly scale = computed(() =>
    niceScale(Math.max(0, ...this.columns().map((c) => c.total))),
  );

  /** About six day labels, so they never run into each other. */
  protected readonly labelEvery = computed(() => Math.ceil(this.columns().length / 6));

  /** The day shown in the tooltip; none again when other days come. */
  protected readonly active = linkedSignal<Column[], number | null>({
    source: this.columns,
    computation: () => null,
  });
  protected readonly activeColumn = computed(() => {
    const index = this.active();
    return index === null ? null : (this.columns()[index] ?? null);
  });

  protected readonly tooltipLeft = computed(
    () => (((this.active() ?? 0) + 0.5) / this.columns().length) * 100,
  );
  /** Centred over its day, but kept inside the chart at both ends. */
  protected readonly tooltipAlign = computed(() => {
    const share = this.tooltipLeft() / 100;
    return share < 0.2 ? '-translate-x-4' : share > 0.8 ? '-translate-x-full' : '-translate-x-1/2';
  });

  protected height(value: number): number {
    return (value / this.scale().top) * 100;
  }

  protected costOf(column: Column, purpose: LlmPurpose): number {
    return column.parts.find((part) => part.purpose === purpose)?.cost ?? 0;
  }

  protected move(event: KeyboardEvent): void {
    const last = this.columns().length - 1;
    const current = this.active() ?? last;
    const next: Record<string, number> = {
      ArrowLeft: current - 1,
      ArrowRight: current + 1,
      Home: 0,
      End: last,
    };
    if (!(event.key in next)) {
      return;
    }
    event.preventDefault();
    this.active.set(Math.min(last, Math.max(0, next[event.key])));
  }
}
