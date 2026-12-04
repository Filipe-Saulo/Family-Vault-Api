# Family Vault API

![CI](https://github.com/Filipe-Saulo/Family-Vault-Api/actions/workflows/ci.yml/badge.svg)

**Monolithic .NET 8 API** for managing users, accounts, categories, and transactions. It is the single owner of data and rules of **Family Vault**, serving two clients: the [web panel](https://github.com/Filipe-Saulo/Family-Vault-Web) (React, Administrator only) and the [mobile app](https://github.com/Filipe-Saulo/family-vault-app) (Expo).

**Live:** [familyvault.filipesaulo.com.br](https://familyvault.filipesaulo.com.br) (web panel) — public read-only demo account: `demo@familyvault.filipesaulo.com.br` / `Demo@Vault2026` (also shown on the login screen). Runs on a free tier that sleeps when idle, so the first request may take a few seconds.

```mermaid
flowchart LR
    App["App (Expo)"] -->|"/app/*"| API["API (.NET 8)"]
    Web["Web (React)"] -->|"/web/*"| API
    API --> DB[("SQL Server")]
```

## Highlights

- **Per-device sessions**: refresh tokens live in their own table, stored only as SHA-256 hashes and grouped in a family per login, so web, app and several devices coexist and logout ends only the current session
- **Refresh token rotation** with an atomic swap and **reuse detection**: a token replayed after a 10 s grace window revokes only its own session, while concurrent refreshes and lost responses don't log anyone out
- Account **lockout** (5 wrong passwords, 15 min) with a generic 401 that never reveals which accounts exist
- Password recovery by 6-digit **code** sent by SMS or e-mail (also used to confirm sign-up), with wrong guesses counting toward lockout
- Categories are **global or personal**; changing or deleting one in use answers **409**
- Standard error **envelope** (`ApiResponse<T>` with `traceId`), also for 401, 403 and 429
- **Rate limiting** on auth endpoints
- Read-only **MCP server** at `/mcp`: an AI client (Claude Code, MCP Inspector) queries your own finances with a personal token that only works there
- **649 unit tests** on the Service layer and **210 integration tests** (WebApplicationFactory + in-memory SQLite) through the real HTTP pipeline, run by CI on every push, with **88.9% line coverage**

---

## Features

- ASP.NET Core 8 Web API (monolithic architecture)
- JWT authentication with ASP.NET Core Identity
- Role-based authorization (`Administrator`, `User`) plus permission-claim policies (`ManageCategories`, `ManageTransactions`, `ManageTransactionTypes`, `ManageUsers`)
- Financial dashboard with income/expense totals and a per-category, per-type breakdown
- Entity Framework Core with SQL Server (Azure SQL in production, SQL Server in Docker locally)
- AutoMapper for DTO mapping
- Serilog logging (console sink + request logging)
- Swagger / OpenAPI documentation
- Health checks: `/health` (database connectivity) and `/health/live` (process only, for container probes)
- Rate limiting on auth endpoints (login, register, password forgot/reset, refresh token)
- Automated test suite (xUnit) covering the Service layer, run on every push via CI
- Multi-platform: web apps and mobile apps

## Architecture

Strict layered architecture: `Controller → Service → Repository → EF Core (SQL Server)`. Controllers only translate HTTP ↔ DTOs and delegate; business rules and authorization decisions (role, permission-claim, or resource-ownership checks) live in the Service layer; Repositories only persist/query.

## Requirements

- [.NET 8 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/8.0)
- [Docker](https://docs.docker.com/get-docker/) for the local SQL Server 2022 (`docker-compose.yml`)

## Getting Started

1. Clone the repository:

```bash
git clone <repo-url>
cd FamilyVaultApi
```

2. Start the local SQL Server and point the API at it. The `sa` password lives in `.env` (git-ignored; template in
   `.env.example`), and the connection string in user-secrets, never in `appsettings.json`:

```bash
cp .env.example .env          # then set MSSQL_SA_PASSWORD (8+ chars, upper, lower, digit and symbol)
docker compose up -d
cd FamilyVaultApi
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=localhost,1433;Database=FamilyVault;User Id=sa;Password=<same password>;TrustServerCertificate=True"
```

   JWT settings in `appsettings.json` (the key is not versioned, see below):

```json
"JwtSettings": {
  "Issuer": "FamilyVaultApi",
  "Audience": "FamilyVaultApiClient",
  "DurationInMinutes": 10
}
```

   The JWT signing key is not versioned. The API refuses to start if `JwtSettings:Key` is missing or has fewer than
   32 bytes. In development, set it with user-secrets; in other environments, use the `JwtSettings__Key` environment variable:

```bash
cd FamilyVaultApi
dotnet user-secrets set "JwtSettings:Key" "<32+ characters>"
```

3. Configure the first Administrator (only needed on an empty database; the account is created at startup when no
   Administrator exists). Use user-secrets, never `appsettings.json`:

```bash
cd FamilyVaultApi
dotnet user-secrets set "AdminSeed:Email" "admin@example.com"
dotnet user-secrets set "AdminSeed:Password" "ChangeMe123"
```

Public sign-up (`POST /api/register`) only creates regular users, by phone or e-mail confirmed with a code; further Administrators are created by an
Administrator through `POST /api/User`.

   Optional: to read uploaded bills with the AI (Claude), set the Anthropic key the same way. Without it the API
   still accepts uploads, but the documents stay `Pending`. The model is `Ai:Model` in `appsettings.json`, chosen by
   the evals in `FamilyVaultApi.Evals` (see its README):

```bash
cd FamilyVaultApi
dotnet user-secrets set "Ai:ApiKey" "<anthropic key>"
```

   Optional: Google sign-in for the app (`POST /api/app/google`) accepts ID tokens whose `aud` is one of the OAuth
   client IDs below (the web client ID, which the native SDK uses as audience, and the iOS one). Without them the
   route answers 503. Env vars elsewhere: `GoogleSignIn__ClientIds__0`, `GoogleSignIn__ClientIds__1`.

```bash
cd FamilyVaultApi
dotnet user-secrets set "GoogleSignIn:ClientIds:0" "<web client id>.apps.googleusercontent.com"
dotnet user-secrets set "GoogleSignIn:ClientIds:1" "<ios client id>.apps.googleusercontent.com"
```

4. Apply database migrations (the API never migrates at startup). `dotnet ef` builds the context through
   `Data/DesignTimeDbContextFactory.cs`, so it only needs the connection string (user-secrets or
   `ConnectionStrings__DefaultConnection`), not the JWT key or the SMS/e-mail credentials:

```bash
dotnet ef database update --project FamilyVaultApi
```

5. Run the API:

```bash
dotnet run --project FamilyVaultApi
```

This uses the `http` profile (`http://localhost:5090`), which is what the mobile app needs: under the `https` profile (`--launch-profile https`) `UseHttpsRedirection` answers the app's `http://` calls with a 307 to `https://localhost:7072`, which the device does not follow, and the app shows "Sem conexão com o servidor". With the `http` profile, start the web panel with its proxy pointed at it: `VITE_API_PROXY_TARGET=http://localhost:5090` (its default is `https://localhost:7072`).

6. Access Swagger UI (Development environment only):

- `http://localhost:5090/swagger`
- `https://localhost:7072/swagger`

## Endpoints

### Account

| Method | Endpoint | Description |
|---|---|---|
| POST | `/api/register/code` | Anonymous; body `{phoneNumber}` or `{email}` (exactly one, else 400); always answers 202 and sends a 6-digit code (valid 10 min) only if the destination has no account |
| POST | `/api/register` | Public sign-up of a regular User; body has `code` plus `phoneNumber` or `email` (exactly one) and the profile fields; the destination becomes the login and is confirmed; bad code -> 400; 201 on success |
| POST | `/api/web/login` | Authenticate; refresh token set as an HttpOnly, `SameSite=Lax`, `Path=/api` cookie (the web panel calls the API through its own origin via a proxy) |
| POST | `/api/app/login` | Authenticate; refresh token returned in the response body |
| POST | `/api/app/google` | Anonymous, app only; body `{idToken}` (Google ID token from the native SDK). Creates a User without password or links the account with the same verified e-mail; Administrators get 403; invalid token 401; not configured 503. Same response as `/api/app/login` |
| POST | `/api/logout` | Anonymous; ends only the session of the given refresh token (body `{refreshToken}` or the web cookie) and clears the cookie; always 200, even with a missing or unknown token |
| POST | `/api/web/refreshtoken` | Refresh access token; reads/writes the refresh token via cookie |
| POST | `/api/app/refreshtoken` | Refresh access token; reads/writes the refresh token via request/response body |
| POST | `/api/password/forgot` | Anonymous; body `{phone}` or `{email}` (exactly one, else 400); always answers 202 (never reveals whether the account exists) and sends a 6-digit code by SMS or e-mail |
| POST | `/api/password/reset` | Anonymous; body `{phone}` or `{email}`, plus `code, password, passwordConfirm`; invalid/expired code or locked account -> 400; a wrong code counts as a failed attempt; unlocks the account and revokes its sessions |
| POST | `/api/password/change` | Administrator, User; body `{currentPassword, password, passwordConfirm}`; revokes the sessions (log in again) |

> Codes go out by Twilio (SMS) and Resend (e-mail) outside Development/Testing; the API refuses to start without `Sms__Twilio__AccountSid`, `Sms__Twilio__AuthToken`, `Sms__Twilio__From`, `Email__Resend__ApiKey` and `Email__Resend__From`. In Development/Testing `LoggingVerificationCodeSender` is used instead and writes the code to the log (`Código de verificação (PasswordReset, Sms) para ***1234: 123456`) **only in Development**; elsewhere it logs just that a code was generated. Send limit per phone/e-mail: `VerificationCode:SendLimit` (1/min, 5/day).

### Category

| Method | Endpoint | Roles |
|---|---|---|
| POST | `/api/category` | Administrator (creates a global category), User (creates a personal one) |
| GET | `/api/category` | Administrator (global categories), User (global + own) |
| GET | `/api/category/lookup` | Administrator, User — every category, unpaginated, ordered by description (for selects) |
| PUT | `/api/category/{id}` | Global: Administrator or `ManageCategories`; personal: its owner too. 409 when changing the purpose of a category in use |
| DELETE | `/api/category/{id}` | Same as PUT; 409 when the category has transactions |

### Transaction

| Method | Endpoint | Roles |
|---|---|---|
| POST | `/api/transaction` | Administrator, User |
| GET | `/api/transaction` | Administrator, User — a `User` without `ManageTransactions` only sees their own; filters `description`, `startDate`/`endDate` (`YYYY-MM-DD`, end date inclusive), category, type, amount range |
| PUT | `/api/transaction/{id}` | Administrator, `ManageTransactions`, or the owner |
| DELETE | `/api/transaction/{id}` | Administrator, `ManageTransactions`, or the owner |

### Charge (bills by upload)

| Method | Endpoint | Roles |
|---|---|---|
| POST | `/api/charge/upload` | Administrator, User — multipart `file` (PDF, JPEG or PNG, up to 10 MB); answers 202 `{documentId}`, 429 over the daily limit; the same file sent twice returns the existing `documentId` (if that document failed, it goes back to the queue) |
| GET | `/api/charge` | Administrator, User — only the caller's own charges (with `suggestedNewCategoryName` in the request language when the AI proposes a new category); filter `status` (`PendingReview`, `Confirmed`, `Dismissed`) |
| GET | `/api/charge/{id}` | Administrator, User — owner only (404 missing, 403 other user's) |
| GET | `/api/charge/failures` | Administrator, User — the caller's documents that failed, with the visible reason |
| GET | `/api/charge/documents/{documentId}` | Administrator, User — owner only (404 missing, 403 other user's); `{documentId, source, sender, receivedAt, state, chargeId?, chargeStatus?, failureReason?, passwordAttemptsRemaining?}` where `state` is `Processing`, `Charge`, `NotACharge`, `Duplicate`, `Failed` or `PasswordRequired` |
| POST | `/api/charge/{id}/confirm` | Administrator, User — owner only; `description`, `amount`, optional `currency` (the currency of `amount`: the user's = already converted; absent or the bill's = original, converted at today's rate, 400 without any rate), `dueDate` and exactly one of `categoryId` / `newCategoryName` (creates or reuses the user's expense category in the same transaction); creates the expense (date = due date), 201 with the transaction, 409 if already decided |
| GET | `/api/charge/{id}/duplicate-check` | Administrator, User — owner only; `{matches: [{kind: Transaction\|Charge, id, description, amount, date}]}`: same amount, due month and similar name (accent/case-insensitive) |
| POST | `/api/charge/{id}/use-existing` | Administrator, User — owner only; exactly one of `transactionId` / `chargeId`; confirms this charge with an existing expense (or confirms the other pending charge and shares its expense); 200 with the transaction, 409 if already decided |
| POST | `/api/charge/{id}/dismiss` | Administrator, User — owner only; optional `{ignoreSender}` (ignored for now), 204, 409 if already decided |

### TransactionType / CategoryPurpose (lookups)

| Method | Endpoint | Roles |
|---|---|---|
| GET | `/api/transactiontype` | Administrator, User |
| POST / PUT | `/api/transactiontype` | `ManageTransactionTypes` permission |
| GET | `/api/categorypurpose` | Administrator, User |
| POST / PUT | `/api/categorypurpose` | `ManageCategories` permission |

### User

| Method | Endpoint | Roles |
|---|---|---|
| GET | `/api/User` | `ManageUsers` permission — `search` matches name, e-mail or phone |
| POST | `/api/User` | Administrator — creates an Administrator (e-mail) or a User (phone), `role` in the body |
| GET | `/api/User/me` | Administrator, User — the caller's own profile |
| PUT | `/api/User/me/currency` | Administrator, User — `{currency}` from `GET /api/currency`; 204, 400 outside the list (403 for the demo); only affects what is created afterwards |
| PUT | `/api/User/{id}` | Administrator, the user themselves, or `ManageUsers` on a non-Administrator account (403 on an Administrator); optional `currency` |
| DELETE | `/api/User/{id}` | Same as PUT; 409 for the last Administrator |
| POST | `/api/User/{id}/password` | Administrator — sets a new password for the user (body `{password, passwordConfirm}`) and revokes their sessions |
| GET | `/api/User/{userId}/permissions` | Administrator |
| POST | `/api/User/{userId}/permissions` | Administrator — body `{permission}`, the number (`4`) or the name (`"ManageUsers"`) |
| DELETE | `/api/User/{userId}/permissions/{permission}` | Administrator |

### Currency

| Method | Endpoint | Roles |
|---|---|---|
| GET | `/api/currency` | Authenticated — `[{code, decimals}]`: BRL, USD, EUR, GBP, JPY, CAD, AUD, CHF, CNY, MXN |

Each user has a currency (`BRL` by default); every transaction is born in its owner's currency (the body of `POST`/`PUT /api/transaction` ignores any currency) and keeps it. Rates are the ECB reference rates (EUR base) from Frankfurter (`ExchangeRates:BaseUrl`), cached in `exchange_rates` and filled by a daily worker (`ExchangeRates:WorkerEnabled`). The dashboard converts each transaction at the rate of its own date and answers `currency` and `approximate`.

### Voice entry

| Method | Endpoint | Roles |
|---|---|---|
| POST | `/api/assistant/interpret` | User — `{text}` (1-500 chars, already transcribed on the phone); 200 `{items, unrecognized}` proposals, nothing is saved (saving uses the transaction / recurring-transaction / category routes); 429 after 30 per São Paulo day; 503 without `Ai:ApiKey` or when the AI is down. Open to the demo (saving is still 403). A `Recurring` item with a known category carries `existingRecurring`: the user's active recurring of the same type and category (latest start), or null |
| POST | `/api/recurring-transaction/{id}/replace` | Administrator, User — `{effectiveDate, amount, description?, dayRule?, dayValue?, endDate?}`: after the old one's start, it ends the day before and a new one starts with the new amount, and the months already generated from that date move to it with the new amount; on or before the start, the old one is corrected in place. 200 `{ended, current, correctedCount}`; 400 (too old, after the end, schedule, decimals); 409 when not active |


### Dashboard

| Method | Endpoint | Roles |
|---|---|---|
| GET | `/api/dashboard/summary` | Administrator, User (scoped to own data for `User`); `startDate`/`endDate` as `YYYY-MM-DD`, current month by default |

### MCP tokens

| Method | Endpoint | Roles |
|---|---|---|
| GET | `/api/user/me/mcp-tokens` | Administrator, User — the caller's tokens that were not revoked (expired ones included, with `isExpired`); never the value |
| POST | `/api/user/me/mcp-tokens` | Administrator, User — `{name, expiresInDays?}` (30, 90 or 365; default 90); 201 with `token` (`fv_pat_...`), shown only this once; 409 above 5 active tokens |
| DELETE | `/api/user/me/mcp-tokens/{id}` | Administrator, User — owner only (404 otherwise), 204 |

### MCP server (`/mcp`)

Streamable HTTP, stateless, authenticated **only** by a personal token (`Authorization: Bearer fv_pat_...`); the JWT is refused there, and the personal token is refused everywhere else. Tools are read-only and always return the token owner's data, even for an Administrator:

| Tool | Arguments |
|---|---|
| `get_financial_summary` | `startDate`, `endDate` (`YYYY-MM-DD`) |
| `search_transactions` | `startDate`, `endDate`, `categoryId?`, `description?`, `page?` (20 per page) |
| `list_categories` | — |
| `list_pending_charges` | — (issuer and description are trimmed: they come from third-party documents) |

60 requests per minute per token (`Mcp:CallsPerMinute`, 429 above it). Each tool call is logged with tool, user, token and duration.

#### Demo

1. Run the API (`dotnet run --project FamilyVaultApi`) and log in (`POST /api/app/login` in Swagger).
2. `POST /api/user/me/mcp-tokens` with `{"name": "Claude Code"}` and copy `data.token`.
3. **Claude Code**: `claude mcp add --transport http family-vault http://localhost:5090/mcp --header "Authorization: Bearer fv_pat_..."`, then ask, e.g., "How much did I spend last month by category?".
4. **MCP Inspector** (alternative): `npx @modelcontextprotocol/inspector`, transport *Streamable HTTP*, URL `http://localhost:5090/mcp`, header `Authorization: Bearer fv_pat_...`, then *List Tools* and run `get_financial_summary`.
5. Revoke with `DELETE /api/user/me/mcp-tokens/{id}`: the next call answers 401.

### Health

| Method | Endpoint | Description |
|---|---|---|
| GET | `/health` | Database connectivity check |
| GET | `/health/live` | Liveness only (no database), for container probes |

## Tests

The `FamilyVaultApi.UnitTests` project (xUnit + Moq + FluentAssertions + Bogus) covers the Service layer — business rules, authorization decisions (ownership vs. permission-based access), and validation, with all dependencies mocked (no database required to run it).

```bash
dotnet test FamilyVaultApi.UnitTests
```

The `FamilyVaultApi.IntegrationTests` project boots the whole API with `WebApplicationFactory` in the `Testing` environment, swapping SQL Server for an in-memory SQLite database (schema and seeded roles from `EnsureCreated`), and checks the startup admin seed (`Data/AdminSeeder.cs`) and the main flows over HTTP (`Http/`): login of the seeded admin, the `ApiResponse` envelope with `traceId` on 401/403, granting permissions (an unknown number answers 400), and category and transaction CRUD with the owner rule (a User never sees or changes another User's records). It needs no running database either.

```bash
dotnet test FamilyVaultApi.IntegrationTests
```

### Coverage

**Line coverage: 88.9%** (branch 82.7%), unit and integration tests combined, measured on the `FamilyVaultApi` project without the generated `Migrations/`. CI prints the report in the job summary; the number above is updated by hand from it. To measure locally (needs `dotnet tool install -g dotnet-reportgenerator-globaltool`; delete `coverage/` first so old runs don't mix in):

```bash
rm -rf coverage
dotnet test FamilyVaultApi.UnitTests --collect:"XPlat Code Coverage" --settings coverage.runsettings --results-directory coverage
dotnet test FamilyVaultApi.IntegrationTests --collect:"XPlat Code Coverage" --settings coverage.runsettings --results-directory coverage
reportgenerator -reports:"coverage/**/coverage.cobertura.xml" -targetdir:coverage/report -reporttypes:TextSummary
```

There is no lint step; `dotnet build` is the static check (also run by CI).

## CI/CD

A GitHub Actions workflow ([`.github/workflows/ci.yml`](.github/workflows/ci.yml)) runs on every push/PR to `main`:

- `build-and-test`: builds the solution, runs the unit and integration tests with coverage and writes the coverage summary (ReportGenerator) to the job page.
- `image`: builds the Docker image and smoke-tests it against a throwaway SQL Server 2022 (password generated in the run): applies the migrations with the image's `/app/efbundle`, starts the API as the non-root user and checks `/health/live` and `/health`. On push to `main` it pushes `ghcr.io/<owner>/family-vault-api:<sha>` and `:latest` to the GitHub Container Registry.
- `deploy` (commented out until the Azure resources exist): Azure login through OIDC (no stored secret), migrations as a separate Container Apps Job, then the API image update.

## Container

The [`Dockerfile`](Dockerfile) is multi-stage (SDK build, EF Core migrations bundle, ASP.NET runtime) and runs as the
non-root user of the .NET image on port 8080, with `ForwardedHeaders__Enabled=true` (it always sits behind the Container
Apps ingress). The same image carries `/app/efbundle`, the migrations executable, run as its own deploy step with
`ConnectionStrings__DefaultConnection` set; the API itself never migrates. Environment variables outside Development are
listed, without values, in [`deploy/api.env.example`](deploy/api.env.example).

```bash
docker build -t family-vault-api .
docker run --rm --network host -e ConnectionStrings__DefaultConnection="<connection string>" --entrypoint /app/efbundle family-vault-api
```

Container probes should use `/health/live`: `/health` opens a database connection, which would keep the serverless
Azure SQL awake (and spend its free monthly quota).

## Known trade-offs

This is a portfolio project meant to run at zero cost, and some choices follow from that. Each one is deliberate,
with the path a production system would take:

- **Bill import worker inside the API.** `ChargeProcessingWorker` is a `BackgroundService` in the API process, woken
  by a 10 s timer, and the Container App scales to zero. So documents are only processed while the API is awake (any
  request wakes it, and a scan always starts with one); work left halfway is safe in the database and resumes on the
  next wake-up. Kept always on, it would cost roughly US$ 10-15/month for the container, and the database polling
  every 10 s would keep the serverless Azure SQL from ever pausing, which moves it off the free tier. In production
  the same code would run as a scheduled Container Apps Job on a provisioned database, and later behind a message
  queue (Service Bus, scaled 0 to N by KEDA) fed by Gmail push notifications (`watch` + Pub/Sub) instead of polling.
- **The database is the queue.** `inbound_documents` works as a job queue: a document is claimed with a conditional
  `UPDATE ... WHERE Status = Pending`, retried 3 times 60 s apart and reset when stuck for 10 min. No broker to run or
  pay for; the claim keeps it correct with several workers. The Gmail scan itself is picked with a plain read, which
  is safe only because the API runs with a maximum of 1 replica; scaling out would need the same conditional claim
  there.
- **Clients poll for progress.** `POST /api/gmail/scans` answers 202 with the scan id and the app polls
  `GET /api/gmail/scans/{id}` every 3 s for at most 2 minutes (asynchronous request-reply). It is bounded and only
  runs with the screen open; at scale, push (FCM) or server-sent events would replace it.
- **Cold starts.** Scaling to zero means the first request after a quiet period takes a few seconds (the login
  screens say so). A minimum of 1 replica removes it, at the cost above.

## Technologies

- .NET 8, C#
- ASP.NET Core Web API
- Entity Framework Core (SQL Server)
- AutoMapper
- Serilog
- Swagger / OpenAPI
- xUnit, Moq, FluentAssertions, Bogus (testing)
- GitHub Actions (CI)

---

Built by [Filipe Saulo](https://github.com/Filipe-Saulo) as a portfolio project.
