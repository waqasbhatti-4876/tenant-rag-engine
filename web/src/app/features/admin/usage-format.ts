import type { LlmPurpose } from '../../core/api/api-types';

/**
 * How each purpose is named and coloured. A purpose keeps its colour in every chart, whatever else
 * is shown; the order is the stack order from the baseline (the costliest usually first).
 */
export const purposes: Record<LlmPurpose, { label: string; colour: string }> = {
  Answer: { label: 'Answers', colour: 'bg-series-1' },
  Route: { label: 'Question planning', colour: 'bg-series-2' },
  EmbedQuery: { label: 'Question embeddings', colour: 'bg-series-3' },
  EmbedIngest: { label: 'Document embeddings', colour: 'bg-series-4' },
  Rewrite: { label: 'Rewrites', colour: 'bg-series-5' },
  Judge: { label: 'Eval judge', colour: 'bg-series-6' },
  RerankLlm: { label: 'LLM reranking', colour: 'bg-series-7' },
};

export const purposeOrder = Object.keys(purposes) as LlmPurpose[];

const dollars = new Intl.NumberFormat('en-US', {
  style: 'currency',
  currency: 'USD',
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
});
const fractions = new Intl.NumberFormat('en-US', {
  style: 'currency',
  currency: 'USD',
  maximumSignificantDigits: 2,
});
const compact = new Intl.NumberFormat('en-US', { notation: 'compact', maximumFractionDigits: 1 });
const whole = new Intl.NumberFormat('en-US');
const dayLabel = new Intl.DateTimeFormat('en-US', {
  month: 'short',
  day: 'numeric',
  timeZone: 'UTC',
});

/**
 * Money: $12.34 and $0.25, but $0.017 and $0.0001 (one question costs about half a cent). Less
 * than a hundredth of a cent (one embedded question) is shown as such, not as $0.0000016.
 */
export function usd(value: number): string {
  if (value === 0) {
    return '$0.00';
  }
  if (value < 0.0001) {
    return '<$0.0001';
  }
  return value >= 0.1 ? dollars.format(value) : fractions.format(value);
}

/** Token counts: 900, 1.8K, 2.4M. */
export const tokens = (value: number): string => compact.format(value);

export const count = (value: number): string => whole.format(value);

/** A share as a whole percentage, rounded down: 79.9% of the budget must not read as 80%. */
export const percent = (share: number): string => `${Math.floor(share * 100 + 1e-9)}%`;

/** "Dec 3", for a UTC day such as "2026-12-03". */
export const formatDay = (day: string): string => dayLabel.format(utc(day));

/** Every day from the first to the last, both included. */
export function daysBetween(from: string, to: string): string[] {
  const days: string[] = [];
  for (let day = utc(from); day <= utc(to); day.setUTCDate(day.getUTCDate() + 1)) {
    days.push(isoDay(day));
  }
  return days;
}

/** The last n days, today included, as the Api counts them: UTC days. */
export function lastDays(n: number, now = new Date()): { from: string; to: string } {
  const first = new Date(now);
  first.setUTCDate(first.getUTCDate() - (n - 1));
  return { from: isoDay(first), to: isoDay(now) };
}

const utc = (day: string) => new Date(`${day}T00:00:00Z`);
const isoDay = (date: Date) => date.toISOString().slice(0, 10);
