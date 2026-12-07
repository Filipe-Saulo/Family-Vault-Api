# API endpoints

Every route answers the standard `ApiResponse<T>` envelope. Swagger UI (`/swagger`) is available in Development.

## Account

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

## Category

| Method | Endpoint | Roles |
|---|---|---|
| POST | `/api/category` | Administrator (creates a global category), User (creates a personal one) |
| GET | `/api/category` | Administrator (global categories), User (global + own) |
| GET | `/api/category/lookup` | Administrator, User — every category, unpaginated, ordered by description (for selects) |
| PUT | `/api/category/{id}` | Global: Administrator or `ManageCategories`; personal: its owner too. 409 when changing the purpose of a category in use |
| DELETE | `/api/category/{id}` | Same as PUT; 409 when the category has transactions |

## Transaction

| Method | Endpoint | Roles |
|---|---|---|
| POST | `/api/transaction` | Administrator, User |
| GET | `/api/transaction` | Administrator, User — a `User` without `ManageTransactions` only sees their own; filters `description`, `startDate`/`endDate` (`YYYY-MM-DD`, end date inclusive), category, type, amount range |
| PUT | `/api/transaction/{id}` | Administrator, `ManageTransactions`, or the owner |
| DELETE | `/api/transaction/{id}` | Administrator, `ManageTransactions`, or the owner |

## Charge (bills by upload or Gmail)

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
| POST | `/api/charge/documents/{documentId}/password` | Administrator, User — owner only; password-protected PDF: the password is checked in the same request (limited attempts per document) and, when right, the document goes to extraction; 202 |
| POST | `/api/charge/documents/{documentId}/manual` | Administrator, User — owner only; password-protected PDF without the password: amount and due date typed by hand create the expense directly; 201 with the transaction |

## Gmail import

Read-only Gmail access (`gmail.readonly`), connected by the user through OAuth. The mailbox is read when it is connected and when the user asks, never on a schedule. The refresh token is stored encrypted.

| Method | Endpoint | Roles |
|---|---|---|
| POST | `/api/gmail/connect` | Administrator, User — returns the Google consent URL |
| GET | `/api/gmail/callback` | Anonymous (Google redirects the browser here); validated by a single-use `state`, then redirects back to the client |
| GET | `/api/gmail/status` | Administrator, User — whether the caller has a connection and when it was last checked |
| DELETE | `/api/gmail/connection` | Administrator, User — disconnects; 204 |
| POST | `/api/gmail/scans` | Administrator, User — starts a scan for new bills; 202 with the scan id |
| GET | `/api/gmail/scans/{id}` | Administrator, User — progress of a scan (the app polls it) |
| GET | `/api/gmail/ignored-senders` | Administrator, User — senders the caller chose to ignore |
| DELETE | `/api/gmail/ignored-senders/{id}` | Administrator, User — stops ignoring a sender; 204 |

## TransactionType / CategoryPurpose (lookups)

| Method | Endpoint | Roles |
|---|---|---|
| GET | `/api/transactiontype` | Administrator, User |
| POST / PUT | `/api/transactiontype` | `ManageTransactionTypes` permission |
| GET | `/api/categorypurpose` | Administrator, User |
| POST / PUT | `/api/categorypurpose` | `ManageCategories` permission |

## User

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

## Currency

| Method | Endpoint | Roles |
|---|---|---|
| GET | `/api/currency` | Authenticated — `[{code, decimals}]`: BRL, USD, EUR, GBP, JPY, CAD, AUD, CHF, CNY, MXN |

Each user has a currency (`BRL` by default); every transaction is born in its owner's currency (the body of `POST`/`PUT /api/transaction` ignores any currency) and keeps it. Rates are the ECB reference rates (EUR base) from Frankfurter (`ExchangeRates:BaseUrl`), cached in `exchange_rates` and filled by a daily worker (`ExchangeRates:WorkerEnabled`). The dashboard converts each transaction at the rate of its own date and answers `currency` and `approximate`.

## Recurring transactions

Monthly income or expenses (salary, rent). Months are generated from the start month on, including past ones.

| Method | Endpoint | Roles |
|---|---|---|
| POST | `/api/recurring-transaction` | Administrator, User |
| GET | `/api/recurring-transaction` | Administrator, User |
| GET | `/api/recurring-transaction/{id}` | Administrator, User |
| PUT | `/api/recurring-transaction/{id}` | Administrator, User |
| POST | `/api/recurring-transaction/{id}/replace` | Administrator, User — see Voice entry below |
| POST | `/api/recurring-transaction/{id}/pause` | Administrator, User |
| POST | `/api/recurring-transaction/{id}/resume` | Administrator, User |
| DELETE | `/api/recurring-transaction/{id}` | Administrator, User |

## Voice entry

| Method | Endpoint | Roles |
|---|---|---|
| POST | `/api/assistant/interpret` | User — `{text}` (1-500 chars, already transcribed on the phone); 200 `{items, unrecognized}` proposals, nothing is saved (saving uses the transaction / recurring-transaction / category routes); 429 after 30 per São Paulo day; 503 without `Ai:ApiKey` or when the AI is down. Open to the demo (saving is still 403). A `Recurring` item with a known category carries `existingRecurring`: the user's active recurring of the same type and category (latest start), or null |
| POST | `/api/recurring-transaction/{id}/replace` | Administrator, User — `{effectiveDate, amount, description?, dayRule?, dayValue?, endDate?}`: after the old one's start, it ends the day before and a new one starts with the new amount, and the months already generated from that date move to it with the new amount; on or before the start, the old one is corrected in place. 200 `{ended, current, correctedCount}`; 400 (too old, after the end, schedule, decimals); 409 when not active |


## Dashboard

| Method | Endpoint | Roles |
|---|---|---|
| GET | `/api/dashboard/summary` | Administrator, User (scoped to own data for `User`); `startDate`/`endDate` as `YYYY-MM-DD`, current month by default |

## MCP tokens

| Method | Endpoint | Roles |
|---|---|---|
| GET | `/api/user/me/mcp-tokens` | Administrator, User — the caller's tokens that were not revoked (expired ones included, with `isExpired`); never the value |
| POST | `/api/user/me/mcp-tokens` | Administrator, User — `{name, expiresInDays?}` (30, 90 or 365; default 90); 201 with `token` (`fv_pat_...`), shown only this once; 409 above 5 active tokens |
| DELETE | `/api/user/me/mcp-tokens/{id}` | Administrator, User — owner only (404 otherwise), 204 |

## MCP server (`/mcp`)

Streamable HTTP, stateless, authenticated **only** by a personal token (`Authorization: Bearer fv_pat_...`); the JWT is refused there, and the personal token is refused everywhere else. Tools are read-only and always return the token owner's data, even for an Administrator:

| Tool | Arguments |
|---|---|
| `get_financial_summary` | `startDate`, `endDate` (`YYYY-MM-DD`) |
| `search_transactions` | `startDate`, `endDate`, `categoryId?`, `description?`, `page?` (20 per page) |
| `list_categories` | — |
| `list_pending_charges` | — (issuer and description are trimmed: they come from third-party documents) |

60 requests per minute per token (`Mcp:CallsPerMinute`, 429 above it). Each tool call is logged with tool, user, token and duration.

### Demo

1. Run the API (`dotnet run --project FamilyVaultApi`) and log in (`POST /api/app/login` in Swagger).
2. `POST /api/user/me/mcp-tokens` with `{"name": "Claude Code"}` and copy `data.token`.
3. **Claude Code**: `claude mcp add --transport http family-vault http://localhost:5090/mcp --header "Authorization: Bearer fv_pat_..."`, then ask, e.g., "How much did I spend last month by category?".
4. **MCP Inspector** (alternative): `npx @modelcontextprotocol/inspector`, transport *Streamable HTTP*, URL `http://localhost:5090/mcp`, header `Authorization: Bearer fv_pat_...`, then *List Tools* and run `get_financial_summary`.
5. Revoke with `DELETE /api/user/me/mcp-tokens/{id}`: the next call answers 401.

## Health

| Method | Endpoint | Description |
|---|---|---|
| GET | `/health` | Database connectivity check |
| GET | `/health/live` | Liveness only (no database), for container probes |
