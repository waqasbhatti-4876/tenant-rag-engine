import type {
  ChatHistoryMessage,
  ChatSessionSummary,
  SavedCitation,
} from '../../core/api/api-types';
import type { AskEvent } from '../../core/realtime/ask-events';

// Test data shared by the chat specs.

export const aSession = (change: Partial<ChatSessionSummary> = {}): ChatSessionSummary => ({
  id: 's1',
  title: 'What was revenue?',
  createdAt: '2026-12-24T10:00:00Z',
  ...change,
});

export const aCitation = (change: Partial<SavedCitation> = {}): SavedCitation => ({
  n: 1,
  documentId: 'd1',
  fileName: 'report.pdf',
  page: 4,
  boundingBoxes: [{ page: 4, x: 72, y: 400, width: 450, height: 90 }],
  snippet: 'Revenue was $5.2m.',
  ...change,
});

/** A saved chat: one question, one answer with one source. */
export const aHistory = (): ChatHistoryMessage[] => [
  {
    id: 'q1',
    role: 'User',
    content: 'What was revenue?',
    createdAt: '2026-12-24T10:00:00Z',
    citations: [],
  },
  {
    id: 'a1',
    role: 'Assistant',
    content: 'Revenue was $5.2m [1].',
    createdAt: '2026-12-24T10:00:02Z',
    citations: [aCitation()],
  },
];

let seq = 0;

/** One event of an answer, as the hub sends it. */
export function anEvent<T extends AskEvent['type']>(
  type: T,
  data: Extract<AskEvent, { type: T }>['data'],
): AskEvent {
  return { type, messageId: 'm1', seq: ++seq, data } as AskEvent;
}

export const doneEvent = (sessionId = 's-new', costUsd: number | null = null) =>
  anEvent('done', { messageId: 'm1', sessionId, costUsd, route: 'lookup' });
