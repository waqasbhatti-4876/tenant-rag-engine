import { aRun } from './admin.testing';
import {
  calibration,
  COST_PER_QUESTION,
  estimateUsd,
  formatTime,
  isActive,
  metric,
  ranks,
  score,
} from './evals-format';

describe('evals format', () => {
  it('shows scores with their precision, and a dash for what was not measured', () => {
    expect(metric(0.7096)).toBe('0.71');
    expect(metric(null)).toBe('–');
    expect(score(4.943)).toBe('4.9');
    expect(score(5)).toBe('5.0');
    expect(score(null)).toBe('–');
  });

  it('shows where the right page ranked before and after reranking', () => {
    expect(ranks(13, 6)).toBe('13 → 6');
    expect(ranks(18, null)).toBe('18 → –'); // found by search, dropped by the reranker
    expect(ranks(null, null)).toBe('Not found');
  });

  it('knows which runs are still going', () => {
    expect(isActive(aRun({ status: 'Queued' }))).toBe(true);
    expect(isActive(aRun({ status: 'Running' }))).toBe(true);
    expect(isActive(aRun({ status: 'Finished' }))).toBe(false);
    expect(isActive(aRun({ status: 'Failed' }))).toBe(false);
    expect(isActive(undefined)).toBe(false);
  });

  it('estimates a run from the latest finished run with the judge, else from the measured cost', () => {
    const runs = [
      aRun({ status: 'Running', totalCostUsd: 0.05, questions: 35 }),
      aRun({ status: 'Finished', totalCostUsd: 0.4, questions: 20 }), // $0.02 a question
      aRun({ status: 'Finished', totalCostUsd: 0.1, questions: 20 }),
    ];

    expect(estimateUsd(35, runs)).toBeCloseTo(0.7);
    expect(estimateUsd(35, [])).toBeCloseTo(35 * COST_PER_QUESTION);
    // A run from before the judge cost less than one with it: not a basis.
    expect(estimateUsd(10, [aRun({ judgePromptVersion: null, totalCostUsd: 0.1 })])).toBeCloseTo(
      10 * COST_PER_QUESTION,
    );
  });

  it('says how far the judge can be trusted', () => {
    expect(calibration(aRun({ judgePromptVersion: null }))).toBe(
      'Run before the judge: no judge scores.',
    );
    expect(calibration(aRun())).toBe(
      'Judge judge.v1, not calibrated yet: no answers scored by hand.',
    );
    expect(
      calibration(
        aRun({
          calibration: { handScored: 20, faithfulnessAgreement: 0.9, relevanceAgreement: 0.7 },
        }),
      ),
    ).toBe(
      'Judge judge.v1, against 20 answers scored by hand: within ±1 on 90% for faithfulness and 70% for relevance (target 90%).',
    );
  });

  it('shows a time as day and 24-hour clock', () => {
    expect(formatTime('2026-12-26T17:25:37Z', 'UTC')).toBe('Dec 26, 17:25');
  });
});
