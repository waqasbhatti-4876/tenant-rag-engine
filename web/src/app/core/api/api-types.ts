import type { components } from './schema';

// Short names for the generated API types. schema.d.ts is generated: never edit it by hand,
// run "npm run api:types" with the Api running (see web/README.md).
type Schemas = components['schemas'];

export type LoginRequest = Schemas['LoginRequest'];
export type LoginResponse = Schemas['LoginResponse'];
export type UserResponse = Schemas['UserResponse'];
export type DocumentPage = Schemas['DocumentPage'];
export type DocumentSummary = Schemas['DocumentSummary'];
export type DocumentStatus = Schemas['DocumentStatus'];
export type ProblemDetails = Schemas['ProblemDetails'];
export type DemoAccount = Schemas['DemoAccountResponse'];
export type DemoLoginRequest = Schemas['DemoLoginRequest'];
export type ChatSessionSummary = Schemas['ChatSessionSummary'];
export type ChatHistoryMessage = Schemas['ChatHistoryMessage'];
export type MessageRole = Schemas['MessageRole'];
export type SavedCitation = Schemas['SavedCitation'];
