import type {
  EvalReranker,
  EvalRunStatus,
  EvalRunView,
  GoldenCategory,
} from '../../core/api/api-types';
import type { BadgeTone } from '../../shared/ui';
import { percent } from './usage-format';

export const statuses: Record<EvalRunStatus, { label: string; tone: BadgeTone }> = {
  Queued: { label: 'Queued', tone: 'neutral' },
  Running: { label: 'Running', tone: 'info' },
  Finished: { label: 'Finished', tone: 'success' },
  Failed: { label: 'Failed', tone: 'error' },
};

export const rerankers: Record<EvalReranker, string> = {
  CrossEncoder: 'Cross-encoder',
  None: 'No reranker',
};

export const categories: Record<GoldenCategory, string> = {
  Lookup: 'Lookup',
  Compare: 'Compare',
  Unanswerable: 'Unanswerable',
  Injection: 'Injection',
};

/**
 * What one question cost in the first run with the judge (2026-12-26: $0.393 for 35), for the estimate
 * before there is a run of the tenant's own.
 */
export const COST_PER_QUESTION = 0.0112;

/** A run is going until it has finished or failed: the page then keeps loading it. */
export const isActive = (run: EvalRunView | undefined): boolean =>
  run?.status === 'Queued' || run?.status === 'Running';

/** Recall@5 and MRR, from 0 to 1: "0.71", or "–" when not measured. */
export const metric = (value: number | null): string => (value === null ? '–' : value.toFixed(2));

/** A judge score or average, from 1 to 5: "4.9", or "–" when not judged. */
export const score = (value: number | null): string => (value === null ? '–' : value.toFixed(1));

/**
 * Where the right page ranked, after hybrid search and after reranking: "13 → 6". "–" when it was
 * not found at that point; "Not found" when it was found at neither.
 */
export function ranks(search: number | null, reranked: number | null): string {
  if (search === null && reranked === null) {
    return 'Not found';
  }
  return `${search ?? '–'} → ${reranked ?? '–'}`;
}

/**
 * What a run would cost: the cost per question of the tenant's latest finished run with the judge, or
 * the measured figure when there is none yet.
 */
export function estimateUsd(questions: number, runs: readonly EvalRunView[]): number {
  const last = runs.find(
    (run) => run.status === 'Finished' && run.questions > 0 && run.judgePromptVersion !== null,
  );
  return questions * (last ? last.totalCostUsd / last.questions : COST_PER_QUESTION);
}

/** How far the judge's scores can be trusted (07 §4.3), in one line. */
export function calibration(run: EvalRunView): string {
  if (run.judgePromptVersion === null) {
    return 'Run before the judge: no judge scores.';
  }
  const { handScored, faithfulnessAgreement, relevanceAgreement } = run.calibration;
  if (handScored === 0) {
    return `Judge ${run.judgePromptVersion}, not calibrated yet: no answers scored by hand.`;
  }
  const share = (value: number | null) => (value === null ? '–' : percent(value));
  return (
    `Judge ${run.judgePromptVersion}, against ${handScored} answers scored by hand: within ±1 on ` +
    `${share(faithfulnessAgreement)} for faithfulness and ${share(relevanceAgreement)} for relevance (target 90%).`
  );
}

/** "Dec 26, 17:25", in the browser's time zone unless one is given. */
export function formatTime(iso: string, timeZone?: string): string {
  return new Intl.DateTimeFormat('en-US', {
    month: 'short',
    day: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
    hourCycle: 'h23',
    timeZone,
  }).format(new Date(iso));
}
