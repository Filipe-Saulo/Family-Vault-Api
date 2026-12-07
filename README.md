# Family Vault API

![CI](https://github.com/Filipe-Saulo/Family-Vault-Api/actions/workflows/ci.yml/badge.svg)

The backend of **Family Vault**, a family finance tracker where bills are read by AI and a person always confirms before anything is saved. A .NET 8 API that owns all data and rules and serves two clients: a [mobile app](https://github.com/Filipe-Saulo/family-vault-app) (Expo) for family members and a [web panel](https://github.com/Filipe-Saulo/Family-Vault-Web) (React) for the administrator.

| | |
|---|---|
| **Live demo** | [familyvault.filipesaulo.com.br](https://familyvault.filipesaulo.com.br) — read-only demo account `demo@familyvault.filipesaulo.com.br` / `Demo@Vault2026` (also on the login screen) |
| **Video** | [8-minute walkthrough of the app and the panel](https://youtu.be/L8fWF9lsuII) |
| **Case study** | [filipesaulo.com.br](https://filipesaulo.com.br) |

> The demo runs on a free tier that scales to zero: the first request after a quiet period can take a minute or more, then it is fast.

<p>
<a href="docs/screenshots/app-bill-review.jpg"><img src="docs/screenshots/app-bill-review.jpg" alt="Bills read from Gmail, each with amount, due date, suggested category and Approve and Review buttons" width="200"></a>
<a href="docs/screenshots/app-ai-review.jpg"><img src="docs/screenshots/app-ai-review.jpg" alt="Review screen with the entries proposed by the AI and Discard, Edit and Save buttons" width="200"></a>
<a href="docs/screenshots/web-dashboard.jpg"><img src="docs/screenshots/web-dashboard.jpg" alt="Dashboard with income, expenses and balance cards and totals by category" width="420"></a>
</p>

In the app, bills read from Gmail wait for approval and AI proposals are saved only after review; on the right, the admin panel. More screens in the [app](https://github.com/Filipe-Saulo/family-vault-app) and [web](https://github.com/Filipe-Saulo/Family-Vault-Web) repositories.

```mermaid
flowchart LR
    App["Mobile app (Expo)"] -->|"/api/app/*"| API
    Web["Web panel (React + nginx)"] -->|"/api/web/*"| API
    MCP["AI client (Claude Code, MCP Inspector)"] -->|"/mcp, personal token, read-only"| API

    subgraph Azure["Azure Container Apps (scale to zero)"]
        API["API (.NET 8)"]
        Worker["Bill import worker"]
    end

    API --> DB[("Azure SQL")]
    Worker --> DB
    Worker -->|"PDF, photo or e-mail body"| Claude["Claude (Anthropic API)"]
    Worker -->|"OAuth, read-only"| Gmail["Gmail API"]
    API -->|"voice text to proposals"| Claude
    API --> Codes["Twilio (SMS) / Resend (e-mail)"]
    CI["GitHub Actions"] -->|"image to GHCR, OIDC deploy"| Azure
```

## Highlights

**AI with a human in the loop**

- **Bills from Gmail or from a photo/PDF**: a background worker sends each document to Claude, which extracts issuer, amount, due date, payment line and a suggested category. The result waits in a review list; only the user's approval creates the expense
- **Model output is never trusted as is**: the payment line, amount, date and category are validated in code, and documents and e-mail bodies are treated as third-party text. An eval suite of **31 fictional cases** (bills, non-bills, illegible scans and prompt-injection attempts) compares models and runs on demand in GitHub Actions
- **Password-protected PDFs**: tries the password saved for that sender, then the e-mail body, and only then asks the user for the password or the amount
- **Duplicate detection** between pending bills and against expenses already recorded; it only warns, nothing is discarded on its own
- **Voice entry**: speech is transcribed on the phone, the API turns the text into proposed transactions or recurring entries, and nothing is saved until the user confirms each card
- **Read-only MCP server** at `/mcp`: an AI client queries the owner's finances with a personal token that works only there

**Security**

- **Per-device sessions**: refresh tokens live in their own table, stored only as SHA-256 hashes and grouped in a family per login, so web, app and several devices coexist and logout ends only the current session
- **Refresh token rotation** with an atomic swap and **reuse detection**: a token replayed after a 10 s grace window revokes only its own session, while concurrent refreshes and lost responses don't log anyone out
- Account **lockout** (5 wrong passwords, 15 min) with a generic 401 that never reveals which accounts exist, and **rate limiting** on auth endpoints
- Sign-up and password recovery by 6-digit **code** sent by SMS or e-mail; Google sign-in for the app
- Ownership rules live in the Service layer: a user never sees or changes another user's records
- Gmail refresh tokens and saved PDF passwords are stored encrypted; secrets never live in the repository

**Cloud and cost**

- Runs on **Azure Container Apps scaling to zero** with **Azure SQL** on the free tier, behind a budget with an automatic cut-off
- **CI/CD with no stored cloud secret**: GitHub Actions builds, tests, smoke-tests the image against a real SQL Server, pushes to GHCR and deploys through OIDC; migrations run as a separate job before the new image goes live

**Quality**

- **780 unit tests** on the Service layer and **427 integration tests** through the real HTTP pipeline (WebApplicationFactory + in-memory SQLite), run by CI on every push, with **91.1% line coverage**
- Standard error **envelope** (`ApiResponse<T>` with `traceId`), also for 401, 403 and 429
- Portuguese and English responses by `Accept-Language`; per-user currency with conversion at each transaction's date

## Architecture

Strict layered architecture: `Controller → Service → Repository → EF Core (SQL Server)`. Controllers only translate HTTP ↔ DTOs and delegate; business rules and authorization decisions (role, permission-claim, or resource-ownership checks) live in the Service layer; Repositories only persist and query.

Bill import is asynchronous. An upload or a Gmail scan answers 202 and stores the document in `inbound_documents`, which works as the job queue. `ChargeProcessingWorker` claims each document with a conditional `UPDATE`, calls the extractor, validates the result and leaves a charge in `PendingReview`. Failures are retried 3 times and then shown to the user with the reason. The reasons behind this design, and what a production system would do instead, are in [Known trade-offs](#known-trade-offs).

## Requirements

- [.NET 8 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/8.0)
- [Docker](https://docs.docker.com/get-docker/) for the local SQL Server 2022 (`docker-compose.yml`)
- The EF Core command-line tool, for the migrations: `dotnet tool install --global dotnet-ef --version 8.*`

## Getting Started

### Quickstart

Two steps from the clone to a running API. Only two settings are required: the connection string and the JWT
signing key. Both live in user-secrets, never in `appsettings.json`.

**1. Database.** Copy the template, set `MSSQL_SA_PASSWORD` in `.env` (8+ characters, with upper case, lower case,
a digit and a symbol) and only then start the container, which refuses an empty password:

```bash
git clone https://github.com/Filipe-Saulo/Family-Vault-Api.git
cd Family-Vault-Api
cp .env.example .env
# edit .env, then:
docker compose up -d          # local SQL Server 2022
```

**2. Configure and run.** Replace the two placeholders:

```bash
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=localhost,1433;Database=FamilyVault;User Id=sa;Password=<same password>;TrustServerCertificate=True" --project FamilyVaultApi
dotnet user-secrets set "JwtSettings:Key" "<32+ characters>" --project FamilyVaultApi

dotnet ef database update --project FamilyVaultApi
dotnet run --project FamilyVaultApi
```

Swagger UI (Development environment only): `http://localhost:5090/swagger`.

Notes on the steps above:

- **`.env`** is git-ignored (template in `.env.example`) and holds only the `sa` password of the local SQL Server.
- **JWT key**: the API refuses to start if `JwtSettings:Key` is missing or has fewer than 32 bytes. Outside
  development, use the `JwtSettings__Key` environment variable. The other JWT settings are versioned in
  `appsettings.json`:

```json
"JwtSettings": {
  "Issuer": "FamilyVaultApi",
  "Audience": "FamilyVaultApiClient",
  "DurationInMinutes": 10
}
```

- **Migrations**: the API never migrates at startup. `dotnet ef` builds the context through
  `Data/DesignTimeDbContextFactory.cs`, so it only needs the connection string (user-secrets or
  `ConnectionStrings__DefaultConnection`), not the JWT key or the SMS/e-mail credentials.
- **Launch profile**: `dotnet run` uses the `http` profile (`http://localhost:5090`), which is what the mobile app
  needs: under the `https` profile (`--launch-profile https`) `UseHttpsRedirection` answers the app's `http://` calls
  with a 307 to `https://localhost:7072`, which the device does not follow, and the app shows "Sem conexão com o
  servidor". With the `http` profile, start the web panel with its proxy pointed at it:
  `VITE_API_PROXY_TARGET=http://localhost:5090` (its default is `https://localhost:7072`). Under the `https` profile
  Swagger is also at `https://localhost:7072/swagger`.

### Optional settings

The API starts without any of these; each one turns on a feature. All of them go in user-secrets, never in
`appsettings.json`.

**First Administrator.** The account is created at startup when no Administrator exists, so it is only needed on an
empty database. Without it the API still runs, but there is no Administrator to sign in to the web panel:

```bash
dotnet user-secrets set "AdminSeed:Email" "admin@example.com" --project FamilyVaultApi
dotnet user-secrets set "AdminSeed:Password" "ChangeMe123" --project FamilyVaultApi
```

Public sign-up (`POST /api/register`) only creates regular users, by phone or e-mail confirmed with a code; further
Administrators are created by an Administrator through `POST /api/User`.

**AI bill reading (Claude).** Without the Anthropic key the API still accepts uploads, but the documents stay
`Pending`. The model is `Ai:Model` in `appsettings.json`, chosen by the evals in `FamilyVaultApi.Evals` (see its
README):

```bash
dotnet user-secrets set "Ai:ApiKey" "<anthropic key>" --project FamilyVaultApi
```

**Google sign-in for the app** (`POST /api/app/google`). It accepts ID tokens whose `aud` is one of the OAuth client
IDs below (the web client ID, which the native SDK uses as audience, and the iOS one). Without them the route answers
503. Env vars elsewhere: `GoogleSignIn__ClientIds__0`, `GoogleSignIn__ClientIds__1`.

```bash
dotnet user-secrets set "GoogleSignIn:ClientIds:0" "<web client id>.apps.googleusercontent.com" --project FamilyVaultApi
dotnet user-secrets set "GoogleSignIn:ClientIds:1" "<ios client id>.apps.googleusercontent.com" --project FamilyVaultApi
```

**Gmail bill import.** It needs `Gmail:ClientId`, `Gmail:ClientSecret` and `Gmail:TokenEncryptionKey`; the full list
of keys, in environment-variable form, is in [`deploy/api.env.example`](deploy/api.env.example).

## Endpoints

The full reference, with roles, payloads and status codes, is in [`docs/endpoints.md`](docs/endpoints.md). In short:

| Area | Routes |
|---|---|
| Account and sessions | `/api/register`, `/api/web/login`, `/api/app/login`, `/api/app/google`, `/api/*/refreshtoken`, `/api/logout`, `/api/password/*` |
| Finance | `/api/transaction`, `/api/recurring-transaction`, `/api/category`, `/api/dashboard/summary`, `/api/currency` |
| Bills read by AI | `/api/charge/*` (upload, review, confirm, dismiss, duplicates, password-protected PDFs), `/api/gmail/*` |
| Voice entry | `/api/assistant/interpret` |
| Users and permissions | `/api/User`, `/api/User/{id}/permissions` |
| MCP | `/api/user/me/mcp-tokens`, `/mcp` |
| Health | `/health`, `/health/live` |

## Tests

The `FamilyVaultApi.UnitTests` project (xUnit + Moq + FluentAssertions + Bogus) covers the Service layer — business rules, authorization decisions (ownership vs. permission-based access), and validation, with all dependencies mocked (no database required to run it).

```bash
dotnet test FamilyVaultApi.UnitTests
```

The `FamilyVaultApi.IntegrationTests` project boots the whole API with `WebApplicationFactory` in the `Testing` environment, swapping SQL Server for an in-memory SQLite database (schema and seeded roles from `EnsureCreated`), and checks the startup admin seed (`Data/AdminSeeder.cs`) and the main flows over HTTP (`Http/`): login of the seeded admin, the `ApiResponse` envelope with `traceId` on 401/403, granting permissions (an unknown number answers 400), and category and transaction CRUD with the owner rule (a User never sees or changes another User's records). It needs no running database either.

```bash
dotnet test FamilyVaultApi.IntegrationTests
```

Counts on 2026-12-07: 780 unit tests and 427 integration tests passing (one more integration test only runs against a real SQL Server).

### Coverage

**Line coverage: 91.1%** (branch 81.4%, measured on 2026-12-07), unit and integration tests combined, measured on the `FamilyVaultApi` project without the generated `Migrations/`. CI prints the report in the job summary; the number above is updated by hand from it. To measure locally (needs `dotnet tool install -g dotnet-reportgenerator-globaltool`; delete `coverage/` first so old runs don't mix in):

```bash
rm -rf coverage
dotnet test FamilyVaultApi.UnitTests --collect:"XPlat Code Coverage" --settings coverage.runsettings --results-directory coverage
dotnet test FamilyVaultApi.IntegrationTests --collect:"XPlat Code Coverage" --settings coverage.runsettings --results-directory coverage
reportgenerator -reports:"coverage/**/coverage.cobertura.xml" -targetdir:coverage/report -reporttypes:TextSummary
```

There is no lint step; `dotnet build` is the static check (also run by CI).

### Evals

`FamilyVaultApi.Evals` measures the real extractor against 31 fictional documents: field accuracy on bills, classification of documents that are not bills, illegible scans (the model must not invent values) and prompt injection through the document or the e-mail body. It calls the real model and costs money, so it is not part of `dotnet test`: it runs by hand locally or through the manual `Evals` workflow in GitHub Actions, which compares models side by side. The production model (`Ai:Model`) was chosen from these results. Details in [`FamilyVaultApi.Evals/README.md`](FamilyVaultApi.Evals/README.md) (in Portuguese).

## CI/CD

A GitHub Actions workflow ([`.github/workflows/ci.yml`](.github/workflows/ci.yml)) runs on every push/PR to `main`:

- `build-and-test`: builds the solution, runs the unit and integration tests with coverage and writes the coverage summary (ReportGenerator) to the job page.
- `image`: builds the Docker image and smoke-tests it against a throwaway SQL Server 2022 (password generated in the run): applies the migrations with the image's `/app/efbundle`, starts the API as the non-root user and checks `/health/live` and `/health`. On push to `main` it pushes `ghcr.io/<owner>/family-vault-api:<sha>` and `:latest` to the GitHub Container Registry.
- `deploy` (push to `main` only): Azure login through OIDC, with no stored secret and a custom role limited to this resource group; runs the migrations as a separate Container Apps Job and, when it succeeds, updates the API image.

A second workflow, [`evals.yml`](.github/workflows/evals.yml), runs the AI evals on demand (see [Evals](#evals)).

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
- **Cold starts.** Scaling to zero means the first request after a quiet period can take a minute or more (the login
  screens say so). A minimum of 1 replica removes it, at the cost above.

## Technologies

- .NET 8, C#, ASP.NET Core Web API, ASP.NET Core Identity (JWT)
- Entity Framework Core (SQL Server; Azure SQL in production)
- Anthropic C# SDK (Claude), Gmail API, Model Context Protocol (`ModelContextProtocol.AspNetCore`)
- AutoMapper, Serilog, Swagger / OpenAPI
- xUnit, Moq, FluentAssertions, Bogus
- Docker, GitHub Actions, GitHub Container Registry, Azure Container Apps

## License

[MIT](LICENSE)

---

Built by [Filipe Saulo](https://filipesaulo.com.br) as a portfolio project.
