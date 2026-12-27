import type { SavedCitation } from '../api/api-types';

// The Ask stream of the hub (05 §6.1). Not in the OpenAPI document, so written by hand.

export interface AskRequest {
  /** Null starts a new chat; its id comes back in "done". */
  sessionId: string | null;
  text: string;
  clientMessageId: string;
}

export type AskStepName = 'rewriting' | 'searching' | 'reranking' | 'answering';
export type AskErrorCode =
  'invalid_request' | 'budget_exceeded' | 'demo_paused' | 'rate_limited' | 'api_key' | 'internal';

interface Envelope<T extends string, D> {
  type: T;
  messageId: string;
  /** Grows by 1 per event. */
  seq: number;
  data: D;
}

export interface AskDone {
  messageId: string;
  sessionId: string;
  /** Admins only; null for users. */
  costUsd: number | null;
  route: 'lookup' | 'compare' | 'chat';
}

export type AskEvent =
  | Envelope<'step', { name: AskStepName }>
  | Envelope<'token', { text: string }>
  // A live citation has the saved shape, with every field set (05 §6.2).
  | Envelope<'citation', SavedCitation>
  | Envelope<'done', AskDone>
  | Envelope<'error', { code: AskErrorCode; message: string }>;
