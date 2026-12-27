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
export type DemoAccounts = Schemas['DemoAccountsResponse'];
export type DemoLoginRequest = Schemas['DemoLoginRequest'];
export type ChatSessionSummary = Schemas['ChatSessionSummary'];
export type ChatHistoryMessage = Schemas['ChatHistoryMessage'];
export type MessageRole = Schemas['MessageRole'];
export type SavedCitation = Schemas['SavedCitation'];
export type UsageReport = Schemas['UsageReport'];
export type UsageBudget = Schemas['UsageBudget'];
export type BudgetLevel = Schemas['BudgetLevel'];
export type DailyCost = Schemas['DailyCost'];
export type LlmPurpose = Schemas['LlmPurpose'];
export type PurposeUsage = Schemas['PurposeUsage'];
export type ModelUsage = Schemas['ModelUsage'];
export type GoldenQuestionView = Schemas['GoldenQuestionView'];
export type GoldenCategory = Schemas['GoldenCategory'];
export type EvalRunView = Schemas['EvalRunView'];
export type EvalRunStatus = Schemas['EvalRunStatus'];
export type EvalReranker = Schemas['EvalReranker'];
export type EvalCalibration = Schemas['EvalCalibration'];
export type EvalResultView = Schemas['EvalResultView'];
export type StartRunRequest = Schemas['StartRunRequest'];
export type StartRunResponse = Schemas['StartRunResponse'];
export type AiProvider = Schemas['AiProvider'];
export type ApiKeysStatus = Schemas['ApiKeysStatus'];
export type ApiKeyStatus = Schemas['ApiKeyStatus'];
export type SaveApiKeyRequest = Schemas['SaveApiKeyRequest'];
