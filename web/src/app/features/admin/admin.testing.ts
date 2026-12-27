import type {
  ApiKeysStatus,
  EvalResultView,
  EvalRunView,
  GoldenQuestionView,
  UsageReport,
} from '../../core/api/api-types';

// Test data for the admin specs (not a spec itself, so its tests don't run twice).

/** Two answered questions and an upload, on 10 and 11 March; a third of the budget is used. */
export function aUsageReport(change: Partial<UsageReport> = {}): UsageReport {
  return {
    from: '2026-03-10',
    to: '2026-03-11',
    budget: { spentUsd: 1, budgetUsd: 3, usedShare: 0.3333, level: 'Ok' },
    totals: {
      calls: 5,
      costUsd: 0.0171,
      cacheSavingsUsd: 0.0018,
      cacheHitShare: 0.2083,
      questions: 2,
      averageQuestionCostUsd: 0.0085,
      p95QuestionCostUsd: 0.012,
    },
    days: [
      { day: '2026-03-10', purpose: 'Route', costUsd: 0.001 },
      { day: '2026-03-10', purpose: 'Answer', costUsd: 0.004 },
      { day: '2026-03-11', purpose: 'Route', costUsd: 0.002 },
      { day: '2026-03-11', purpose: 'Answer', costUsd: 0.01 },
      { day: '2026-03-11', purpose: 'EmbedIngest', costUsd: 0.0001 },
    ],
    purposes: [
      { purpose: 'Answer', calls: 2, inputTokens: 1800, outputTokens: 120, costUsd: 0.014 },
      { purpose: 'Route', calls: 2, inputTokens: 1800, outputTokens: 120, costUsd: 0.003 },
      { purpose: 'EmbedIngest', calls: 1, inputTokens: 900, outputTokens: 0, costUsd: 0.0001 },
    ],
    models: [
      {
        model: 'claude-sonnet-5-5',
        calls: 2,
        inputTokens: 1800,
        outputTokens: 120,
        cacheReadTokens: 1000,
        cacheWriteTokens: 200,
        costUsd: 0.014,
        cacheSavingsUsd: 0.0018,
      },
    ],
    ...change,
  };
}

/** A finished Northwind run with the judge, not calibrated. */
export function aRun(change: Partial<EvalRunView> = {}): EvalRunView {
  return {
    id: '01a2b287-0000-7000-8000-000000000001',
    status: 'Finished',
    reranker: 'CrossEncoder',
    promptVersion: 'answer.v1',
    questions: 35,
    passed: 28,
    searchRecallAt5: 0.58,
    searchMrr: 0.47,
    recallAt5: 0.71,
    mrr: 0.57,
    judgePromptVersion: 'judge.v1',
    faithfulness: 4.94,
    relevance: 4.71,
    calibration: { handScored: 0, faithfulnessAgreement: null, relevanceAgreement: null },
    totalCostUsd: 0.3925,
    error: null,
    createdAt: '2026-12-26T12:25:37Z',
    startedAt: '2026-12-26T12:25:38Z',
    finishedAt: '2026-12-26T12:29:10Z',
    ...change,
  };
}

/** One question's result: passed, found at rank 3 then 1, judged 5 and 4. */
export function aResult(change: Partial<EvalResultView> = {}): EvalResultView {
  return {
    key: 'nw-001',
    question: 'What was the occupancy rate?',
    category: 'Lookup',
    route: 'Lookup',
    answer: 'Occupancy was 98.2% [1].',
    searchHitRank: 3,
    hitRank: 1,
    passed: true,
    failedChecks: [],
    costUsd: 0.0112,
    latencyMs: 4100,
    error: null,
    faithfulness: 5,
    relevance: 4,
    unsupportedClaims: [],
    judgeReason: 'Supported by [1].',
    humanFaithfulness: null,
    humanRelevance: null,
    ...change,
  };
}

/** A golden set of n questions (only its length matters to the page). */
export function aGoldenSet(n: number): GoldenQuestionView[] {
  return Array.from({ length: n }, (_, i) => ({
    id: `q-${i}`,
    key: `nw-${String(i + 1).padStart(3, '0')}`,
    question: `Question ${i + 1}?`,
    category: 'Lookup',
    expectedAnswer: 'An answer.',
    expectedDocument: 'report.pdf',
    expectedPages: [1],
    mustContain: [],
    mustNotContain: [],
  }));
}

/** The team has its own Claude key and uses the shared OpenAI key. */
export function aKeysStatus(change: Partial<ApiKeysStatus> = {}): ApiKeysStatus {
  return {
    canSave: true,
    keys: [
      {
        provider: 'Anthropic',
        source: 'Own',
        lastFour: '1234',
        updatedAt: '2026-12-28T09:30:00Z',
      },
      { provider: 'OpenAi', source: 'Shared', lastFour: null, updatedAt: null },
    ],
    ...change,
  };
}
