# Tenant RAG Engine

[![CI](https://github.com/waqasbhatti-4876/tenant-rag-engine/actions/workflows/ci.yml/badge.svg)](https://github.com/waqasbhatti-4876/tenant-rag-engine/actions/workflows/ci.yml)

Ask questions about your company's PDF reports and get answers you can check. Every answer cites its
sources, and clicking a citation opens the PDF on the right page with the passage highlighted.

Many companies (tenants) share one installation, and the database itself keeps their data apart.

**Stack:** .NET 10 · Angular 22 · PostgreSQL 18 + pgvector · Python (FastAPI, Docling) · SignalR · Claude ·
OpenAI embeddings · Docker

## What it does

- **Answers with sources:** answers stream in live, with citations linked to the page and passage.
- **Hybrid search:** combines search by meaning and by keyword, then a second model reorders the results.
- **Tenant isolation:** PostgreSQL Row-Level Security blocks other tenants' rows, even if a query forgets to filter.
- **Document processing:** background jobs parse, split and embed PDFs, with retries and live status.
- **Measured quality:** golden questions test retrieval, answers, "not in the documents" and prompt injection.
- **Cost control:** every AI call is priced and saved. There are tenant budgets, rate limits and a daily spending cap.

## Architecture

```mermaid
flowchart LR
    U["Browser"] --> WEB["Caddy + Angular app"]
    WEB -->|"REST and SignalR"| API["API (.NET 10)"]
    API --> PG[("PostgreSQL + pgvector")]
    API --> S3[("S3-compatible storage")]
    API -->|"rerank"| PARSER["Parser service (Python)"]
    API -->|"route, answer, judge"| CL["Claude"]
    API -->|"embed question"| OAI["OpenAI embeddings"]
    PG -->|"queued jobs"| WK["Worker (Hangfire)"]
    WK -->|"parse PDF"| PARSER
    WK -->|"embed chunks"| OAI
    WK --> S3
    WK -->|"save chunks"| PG
```

**How a question is answered**

1. Check the daily spending cap and the tenant's monthly budget.
2. Claude Haiku rewrites follow-up questions and picks a route: lookup, compare or chat.
3. Vector and full-text search run in one SQL query, merged with Reciprocal Rank Fusion (30 candidates).
4. A local cross-encoder reranks them and keeps the best 6.
5. Claude Sonnet streams an answer from the larger sections around those passages.
6. Citations are checked against the real sources, then the answer and its cost are saved.

## Results

Latest evaluation: 26 December 2026, 35 questions about public real estate reports.

| Measure | Result |
|---|---|
| Questions passed | **28 of 35 (80%)** |
| "Not in the documents" questions passed | 4 of 4 |
| Prompt-injection questions passed | 3 of 3 |
| Average time for a full answer | about 4 s, on a development machine |
| Average cost per question | about $0.011, including the judge |

| Retrieval (31 answerable questions) | Hybrid search | After reranking |
|---|---|---|
| Recall@5: a correct page is in the top 5 | 0.65 | **0.71** |
| MRR: how high the first correct result ranks | 0.49 | **0.57** |

This is a small test set, and its expected answers are still being reviewed by hand. An LLM judge also scores
the answers, but those scores are left out until they have been compared with human scores.

**Why 7 questions failed**

- **Figures missing after parsing (3):** the answers lacked large numbers printed on infographic-style pages.
- **Correct page not used (3):** search missed it twice, and the reranker dropped it once.
- **Table cut from its headers (1):** the model could not tell which column held the full-year figure.

## Design decisions

| Decision | Why | Trade-off |
|---|---|---|
| Row-Level Security **and** EF Core filters | Hybrid search uses raw SQL, which EF Core filters do not cover | Two layers to maintain and test |
| One PostgreSQL database for data, vectors and text search | The same isolation rules cover vectors, and hybrid search is one query | A dedicated vector database scales further |
| Reranker runs locally | No cost per call, and no extra vendor sees tenant documents | Uses CPU and makes the parser image larger |
| pgvector iterative index scans | Without them, a small tenant beside a large one can get too few results | Results need sorting again after the scan |
| Fixed pipeline in plain C#, no agent framework | The steps never change, so it is easier to test and debug | New kinds of tasks need new code |

## Run it

You need Docker with Compose, an [Anthropic](https://console.anthropic.com/) API key and an
[OpenAI](https://platform.openai.com/) API key. Questions and uploads are billed to your keys. The first build
downloads several GB.

**1. Get the code and create your settings file**

```bash
git clone https://github.com/waqasbhatti-4876/tenant-rag-engine.git
cd tenant-rag-engine
cp .env.example .env
```

Fill in the empty values in `.env`. Use only letters and numbers in the database passwords. For
`JWT_SIGNING_KEY`, use a random value of at least 32 characters, for example from `openssl rand -base64 48`.
For `TENANT_KEYS_MASTER_KEY`, use the output of `openssl rand -base64 32`. It encrypts the API keys that companies
save themselves. If you leave it empty, they cannot save any.

**2. Start everything**

```bash
docker compose --profile infra --profile app up -d --build
```

**3. Create the storage bucket (first time only)**

Open the storage console at <http://localhost:9001/rustfs/console/>, sign in with `S3_ACCESS_KEY` and `S3_SECRET_KEY` from
`.env`, and create a bucket named `tenant-rag-documents`.

**4. Add the demo companies and users (first time only)**

```bash
# Bash
docker compose exec -T postgres psql -U postgres -d tenantrag < deploy/postgres/seed/dev-seed.sql
```

```powershell
# PowerShell
Get-Content deploy/postgres/seed/dev-seed.sql | docker compose exec -T postgres psql -U postgres -d tenantrag
```

**5. Try it**

Open <http://localhost>, choose a demo company, upload a PDF (up to 50 MB) and ask about it once its status is
**Ready**. Traces are at <http://localhost:18888>.

A company can also use its own API keys: an admin saves them under **Admin → Settings**. Its questions and
uploads are then billed to its own accounts. Do not save a real key in a demo company that other people can open.

The demo users share a public password, so do not put this setup on the internet.

To stop the app: `docker compose --profile infra --profile app down`. Your data is kept.

## Tests

The integration tests run against real PostgreSQL and storage containers, so Docker must be running. They
include attempts to read another tenant's data. The tests in CI make no paid AI calls.

```bash
dotnet test --project tests/Domain.UnitTests
dotnet test --project tests/Application.UnitTests
dotnet test --project tests/Infrastructure.IntegrationTests
dotnet test --project tests/Api.IntegrationTests

cd web && npm ci && npx ng test --watch=false
```

CI runs these plus the parser tests, formatting checks and dependency audits on every push to `main` and every
pull request.

## Project structure

| Path | Contents |
|---|---|
| `src/Domain`, `src/Application` | Business rules and use cases |
| `src/Infrastructure` | Database, search, storage and AI clients |
| `src/Api`, `src/Worker` | Web API and background jobs |
| `web` | Angular app |
| `services/parser` | PDF parsing and reranking |
| `tests/golden` | Evaluation questions and the prompt-injection PDF |

## Limitations and next steps

- Fix the parsing, retrieval and table problems above, then measure again.
- Finish reviewing the golden questions, and evaluate the second demo company (30 questions).
- Compare the LLM judge with human scores.
- Create the storage bucket and demo data automatically.
- There is no hosted demo. The app runs locally with your own API keys.
