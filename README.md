# Cashman API

Back-end microservice for the Cashman personal-finance design. It is built on top of the
`BaseApi` project (kept as a vendored submodule under `src/BaseApi`) and implements every
service the Cashman workbench implies: accounts and auth, monthly ledger, budgets, savings
goals, notification center, dashboard, settings/currency and the offline outbox sync.

This document lists every endpoint with its request and response DTOs and every DTO
property (name, type, nullable or not).

## Contents

1. [Quick start](#quick-start)
2. [API conventions](#api-conventions)
3. [Endpoint index](#endpoint-index)
4. [Auth and profile endpoints](#auth-and-profile-endpoints)
5. [Category endpoints](#category-endpoints)
6. [Transaction endpoints](#transaction-endpoints)
7. [Budget endpoints](#budget-endpoints)
8. [Goal endpoints](#goal-endpoints)
9. [Notification endpoints](#notification-endpoints)
10. [Dashboard endpoints](#dashboard-endpoints)
11. [Settings and currency endpoints](#settings-and-currency-endpoints)
12. [Sync endpoints](#sync-endpoints)
13. [Infrastructure endpoints](#infrastructure-endpoints)
14. [Observability: Seq and Vector](#observability-seq-and-vector)
15. [CI/CD pipeline](#cicd-pipeline)
16. [Response DTO reference](#response-dto-reference)
17. [Error responses](#error-responses)
18. [Layout and implementation notes](#layout-and-implementation-notes)

## Quick start

```bash
dotnet run --project src/Cashman.Api           # launch profile: http://localhost:6100
dotnet test                                 # 5 integration tests over the InMemory database
```

* Swagger UI: `http://localhost:6100/swagger` (available in all environments).
* OpenAPI document: `http://localhost:6100/swagger/v1/swagger.json`.
* The default configuration uses the EF InMemory provider (`CashmanDb`), so the app starts with
  no external services, including when run as a container in Production. Data is lost when the
  process restarts. Configure `ConnectionStrings__DefaultConnection`, `ConnectionStrings__Redis`
  and `ConnectionStrings__Mongo` to use external services in a persistent deployment.

## API conventions

### Base URL and format

* Base URL: `http://localhost:6100`.
* All request and response bodies are JSON with **camelCase** property names.
* Times are UTC and serialized as ISO-8601 (`2026-11-19T08:30:00Z`).
* All amounts are stored in **IRR**. A foreign-currency entry keeps the entered currency,
  the entered amount and the IRR-per-unit rate used at save time.

### Authentication

Every endpoint except the four auth endpoints (`register`, `login`, `forgot-password`,
`reset-password`) and `GET /api/health` requires a bearer token:

```
Authorization: Bearer <token returned by /api/auth/register or /api/auth/login>
```

A missing/invalid/expired token returns `401` with an enveloped error (`error.code = auth.token_invalid`). Wrong login credentials return `401` with `error.code = auth.invalid_credentials`.

### Response envelope

Every JSON `/api/*` endpoint returns the same envelope (except `GET /api/profile/export` = raw `text/csv`, and `GET /api/health` = bare health payload).

**Success (2xx, payload in `data`, `error` is `null`):**
```json
{
  "isSuccess": true,
  "message": "",
  "errors": [],
  "data": { },
  "error": null,
  "meta": { "requestId": "...", "traceId": "...", "spanId": "...", "serverTime": "2026-12-10T10:00:00Z", "apiVersion": "1" }
}
```

**Failure (non-2xx, `data` is `null`, structured `error`):**
```json
{
  "isSuccess": false,
  "message": "Transaction not found.",
  "errors": ["Transaction not found."],
  "data": null,
  "error": { "code": "transaction.not_found", "category": "not_found", "message": "Transaction not found.", "retryable": false, "retryAfterSeconds": null, "fieldErrors": [], "details": null, "docsUrl": null },
  "meta": { "requestId": "...", "traceId": "...", "spanId": "...", "serverTime": "2026-12-10T10:00:00Z", "apiVersion": "1" }
}
```

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `isSuccess` | `boolean` | No | `true` on success, `false` on failure. |
| 2 | `message` | `string` | No | Human-readable (legacy mirror of `error.message` on failure; empty on success). |
| 3 | `errors` | `string[]` | No | Legacy mirror (empty on success). Prefer `error`. |
| 4 | `data` | `T` | Yes | Success payload; `null` on failure. |
| 5 | `error` | `object` | Yes | `null` on success; structured error on failure (`code`, `category`, `message`, `retryable`, `fieldErrors`, `details`, `retryAfterSeconds`, `docsUrl`). |
| 6 | `meta` | `object` | No | Always present (`requestId`, `traceId`, `spanId`, `serverTime`, `apiVersion`). `X-Request-Id` matches `meta.requestId`. |

### Validation / error failures

Validation and domain/framework failures use the same envelope (`isSuccess:false`, `data:null`, `error` set). Validation failures return `error.code="validation.failed"` with per-field issues in `error.fieldErrors` (`field`, `code`, `message`); `message`/`errors[]` are legacy mirrors.

```json
{
  "isSuccess": false,
  "message": "One or more validation errors occurred.",
  "errors": ["Use at least 8 characters."],
  "data": null,
  "error": { "code": "validation.failed", "category": "validation", "message": "One or more validation errors occurred.", "retryable": false, "fieldErrors": [{ "field": "password", "code": "validation.too_short", "message": "Use at least 8 characters." }], "details": null },
  "meta": { "requestId": "...", "traceId": "...", "serverTime": "2026-12-10T10:00:00Z", "apiVersion": "1" }
}
```

Error codes are stable/machine-readable (e.g. `auth.invalid_credentials`, `auth.token_invalid`, `profile.not_found`, `category.unknown`, `budget.duplicate_category`, `request.invalid_month`, `server.internal`). HTTP status remains the transport authority.

### Supported values

| Concept | Allowed values |
| --- | --- |
| Transaction kind | `expense`, `income` |
| Budget status | `onTrack` (< 80%), `nearLimit` (>= 80%), `over` (>= 100%) |
| Notification types | `welcome`, `budget_warning`, `budget_over`, `goal_reached` |
| Icon tones | `ok`, `warn`, `danger`, `info` |
| Languages | `en`, `fa`, `fr` (`fa` is right-to-left) |
| Appearance | `system`, `light`, `dark` |
| Categories (slug / kind) | `groceries`, `dining`, `transport`, `subscriptions`, `bills`, `shopping`, `fun`, `housing`, `other` (expense); `salary` (income) |

Currencies and the IRR reference rate per 1 unit:

| Code | Decimals | Rate to IRR |
| --- | --- | --- |
| `IRR` | 0 | 1 |
| `USD` | 2 | 1,042,000 |
| `EUR` | 2 | 1,128,000 |
| `AED` | 2 | 283,700 |
| `TRY` | 2 | 30,200 |

### Month parameters

Endpoints that report a month accept optional `year` and `month`; both default to the current
UTC month. `month` must be 1-12.

## Endpoint index

Auth column: **Public** = no token, **Bearer** = JWT required.

| # | Method | Route | Auth | Request DTO | Success | Response data |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | POST | `/api/auth/register` | Public | `RegisterRequest` (body) | 201 | `AuthResponseDto` |
| 2 | POST | `/api/auth/login` | Public | `LoginRequest` (body) | 200 | `AuthResponseDto` |
| 3 | POST | `/api/auth/forgot-password` | Public | `ForgotPasswordRequest` (body) | 200 | `ForgotPasswordResponseDto` |
| 4 | POST | `/api/auth/reset-password` | Public | `ResetPasswordRequest` (body) | 200 | `bool` |
| 5 | POST | `/api/auth/change-password` | Bearer | `ChangePasswordRequest` (body) | 200 | `bool` |
| 6 | GET | `/api/auth/me` | Bearer | none | 200 | `ProfileDto` |
| 7 | PUT | `/api/auth/profile` | Bearer | `UpdateProfileRequest` (body) | 200 | `ProfileDto` |
| 8 | DELETE | `/api/auth/account` | Bearer | `DeleteAccountRequest` (body) | 200 | `bool` |
| 9 | GET | `/api/profile/stats` | Bearer | none | 200 | `ProfileStatsDto` |
| 10 | GET | `/api/profile/accounts` | Bearer | none | 200 | `AccountDto[]` |
| 11 | GET | `/api/profile/export` | Bearer | none | 200 | CSV file |
| 12 | GET | `/api/categories` | Bearer | `ListCategoriesRequest` (query) | 200 | `CategoryRefDto[]` |
| 13 | GET | `/api/transactions` | Bearer | `ListTransactionsRequest` (query) | 200 | `TransactionListDto` |
| 14 | GET | `/api/transactions/summary` | Bearer | `MonthRequest` (query) | 200 | `TransactionSummaryDto` |
| 15 | GET | `/api/transactions/insights/weekly` | Bearer | none | 200 | `WeeklyInsightDto` |
| 16 | POST | `/api/transactions` | Bearer | `SaveTransactionRequest` (body) | 201 | `TransactionDto` |
| 17 | PUT | `/api/transactions/{id}` | Bearer | `UpdateTransactionRequest` (body + route) | 200 | `TransactionDto` |
| 18 | DELETE | `/api/transactions/{id}` | Bearer | `DeleteTransactionRequest` (route) | 200 | `bool` |
| 19 | GET | `/api/budgets/overview` | Bearer | `BudgetOverviewRequest` (query) | 200 | `BudgetOverviewDto` |
| 20 | GET | `/api/budgets` | Bearer | none | 200 | `BudgetDto[]` |
| 21 | GET | `/api/budgets/categories` | Bearer | none | 200 | `CategoryRefDto[]` |
| 22 | POST | `/api/budgets` | Bearer | `SaveBudgetRequest` (body) | 201 | `BudgetDto` |
| 23 | PUT | `/api/budgets/{id}` | Bearer | `UpdateBudgetRequest` (body + route) | 200 | `BudgetDto` |
| 24 | DELETE | `/api/budgets/{id}` | Bearer | `DeleteBudgetRequest` (route) | 200 | `bool` |
| 25 | GET | `/api/goals` | Bearer | `ListGoalsRequest` (query) | 200 | `GoalDto[]` |
| 26 | POST | `/api/goals` | Bearer | `CreateGoalRequest` (body) | 201 | `GoalDto` |
| 27 | PUT | `/api/goals/{id}` | Bearer | `UpdateGoalRequest` (body + route) | 200 | `GoalDto` |
| 28 | DELETE | `/api/goals/{id}` | Bearer | `DeleteGoalRequest` (route) | 200 | `bool` |
| 29 | POST | `/api/goals/{id}/contributions` | Bearer | `ContributeGoalRequest` (body + route) | 200 | `GoalDto` |
| 30 | GET | `/api/notifications` | Bearer | `ListNotificationsRequest` (query) | 200 | `NotificationListDto` |
| 31 | POST | `/api/notifications/{id}/read` | Bearer | `{id}` route | 200 | `NotificationReadDto` |
| 32 | POST | `/api/notifications/{id}/unread` | Bearer | `{id}` route | 200 | `NotificationReadDto` |
| 33 | POST | `/api/notifications/read-all` | Bearer | none | 200 | `int` |
| 34 | GET | `/api/dashboard` | Bearer | `DashboardRequest` (query) | 200 | `DashboardDto` |
| 35 | GET | `/api/settings` | Bearer | none | 200 | `SettingsDto` |
| 36 | PUT | `/api/settings` | Bearer | `UpdateSettingsRequest` (body) | 200 | `SettingsDto` |
| 37 | GET | `/api/settings/currencies` | Bearer | none | 200 | `CurrencyDto[]` |
| 38 | GET | `/api/rates` | Bearer | none | 200 | `CurrencyDto[]` |
| 39 | GET | `/api/settings/locales` | Bearer | none | 200 | `LocaleDto[]` |
| 40 | POST | `/api/settings/convert` | Bearer | `ConvertCurrencyRequest` (body) | 200 | `ConversionDto` |
| 41 | POST | `/api/sync/push` | Bearer | `SyncPushRequest` (body) | 200 | `SyncPushResultDto` |
| 42 | GET | `/api/sync/pull` | Bearer | `SyncPullRequest` (query) | 200 | `SyncPullDto` |
| 43 | GET | `/api/health` | Public | none | 200 / 503 | `HealthCheckResponse` (no envelope) |

`Success` is the HTTP status. Every documented JSON success returns the `Result<T>` envelope
described above with the listed DTO in `data`.

## Auth and profile endpoints

### POST `/api/auth/register`

Create an account and return a bearer token. Creates the identity user, the Cashman profile,
three starter accounts (Cash — default, Card, Auto-pay, all at "Melli") and a welcome
notification.

* Auth: Public · Success: `201` · Data: `AuthResponseDto` · Errors: `400` (validation or
  password policy).

Request body — `RegisterRequest`:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `email` | `string` | No | Unique login address, valid email. |
| 2 | `password` | `string` | No | Min 8 chars, must contain a lowercase letter and a digit. |
| 3 | `displayName` | `string` | No | Max 120 chars; initials are derived from it. |
| 4 | `homeCurrency` | `string` | Yes | `IRR`, `USD`, `EUR`, `AED` or `TRY`; defaults to `IRR`. |

### POST `/api/auth/login`

Exchange email and password for a bearer token.

* Auth: Public · Success: `200` · Data: `AuthResponseDto` · Errors: `401` (wrong
  credentials), `409` (identity exists but has no Cashman profile).

Request body — `LoginRequest`:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `email` | `string` | No | Email used at registration. |
| 2 | `password` | `string` | No | Account password. |

### POST `/api/auth/forgot-password`

Request a password reset token. Always returns the same message so accounts cannot be
enumerated; in Development the token is also returned in `developmentToken`.

* Auth: Public · Success: `200` · Data: `ForgotPasswordResponseDto`.

Request body — `ForgotPasswordRequest`:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `email` | `string` | No | Address to send reset instructions to. |

### POST `/api/auth/reset-password`

Finish a password reset with the token from the previous step.

* Auth: Public · Success: `200` · Data: `bool` (`true`) · Errors: `400` (invalid/expired
  token or password policy).

Request body — `ResetPasswordRequest`:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `email` | `string` | No | Email that requested the reset. |
| 2 | `token` | `string` | No | Reset token. |
| 3 | `newPassword` | `string` | No | Min 8 chars. |

### POST `/api/auth/change-password`

Change the signed-in user's password.

* Auth: Bearer · Success: `200` · Data: `bool` (`true`) · Errors: `400` (wrong current
  password or new password fails policy), `404` (user missing).

Request body — `ChangePasswordRequest`:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `currentPassword` | `string` | No | Existing password, verified. |
| 2 | `newPassword` | `string` | No | Min 8 chars. |

### GET `/api/auth/me`

Current profile plus ledger counts.

* Auth: Bearer · Success: `200` · Data: `ProfileDto` · Errors: `404`.

No request body or parameters.

### PUT `/api/auth/profile`

Update name, home currency, secondary display, language, appearance or quiet hours. Only the
fields you send change; sending `displayName` also refreshes the stored initials.

* Auth: Bearer · Success: `200` · Data: `ProfileDto` · Errors: `400` (validation), `404`.

Request body — `UpdateProfileRequest`:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `displayName` | `string` | Yes | Max 120 chars. |
| 2 | `homeCurrency` | `string` | Yes | `IRR`, `USD`, `EUR`, `AED` or `TRY`. |
| 3 | `secondaryDisplay` | `boolean` | Yes | Show a secondary currency beside IRR amounts. |
| 4 | `language` | `string` | Yes | `en`, `fa` or `fr`. |
| 5 | `appearance` | `string` | Yes | `system`, `light` or `dark`. |
| 6 | `quietHours` | `string` | Yes | Window such as `22:00-07:00`. |

### DELETE `/api/auth/account`

Permanently delete the account and every Cashman record (transactions, budgets, goals,
contributions, notifications, accounts, profile, then the identity user).

* Auth: Bearer · Success: `200` · Data: `bool` (`true`) · Errors: `400` (confirmation or
  password wrong), `404`.

Request body — `DeleteAccountRequest`:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `confirm` | `string` | No | Must be the literal `DELETE` (case-insensitive). |
| 2 | `password` | `string` | Yes | When supplied it is verified before deletion. |

### GET `/api/profile/stats`

Ledger counts shown on the profile and goals screens.

* Auth: Bearer · Success: `200` · Data: `ProfileStatsDto`.

No request body or parameters.

### GET `/api/profile/accounts`

Accounts available to the expense form, default account first, then by creation date.

* Auth: Bearer · Success: `200` · Data: `AccountDto[]`.

No request body or parameters.

### GET `/api/profile/export`

Download every transaction as CSV.

* Auth: Bearer · Success: `200`
* Content type: `text/csv; charset=utf-8`
* Content-Disposition: `attachment; filename="cashman-transactions-yyyyMMdd.csv"`
* No `Result` envelope.

CSV columns: `Date, Kind, Category, Account, Note, AmountIrr, EnteredCurrency,
EnteredAmount, FxRate`. Values containing commas, quotes or newlines are quoted.

## Category endpoints

### GET `/api/categories`

Expense and income categories used by the ledger.

* Auth: Bearer · Success: `200` · Data: `CategoryRefDto[]` · Errors: `400` (invalid `kind`).

Request — `ListCategoriesRequest` (query):

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `kind` | `string` | Yes | `expense`, `income` or `all` (default). |

Use the `slug` when posting transactions and the `id` when creating budgets.

## Transaction endpoints

### GET `/api/transactions`

Month ledger grouped by day, newest day first.

* Auth: Bearer · Success: `200` · Data: `TransactionListDto` · Errors: `400` (month or kind
  invalid).

Request — `ListTransactionsRequest` (query):

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `year` | `integer` | Yes | Defaults to the current UTC year. |
| 2 | `month` | `integer` | Yes | 1-12; defaults to the current UTC month. |
| 3 | `kind` | `string` | Yes | `all` (default), `expense` or `income`. |
| 4 | `page` | `integer` | No | 1-based page number; default `1`. |
| 5 | `pageSize` | `integer` | No | Default `50`; clamped to 1-100. |
| 6 | `search` | `string` | Yes | Case-insensitive match on the note or the category name. |

Day groups use labels such as `Today · 12 Nov`. `totalSpentIrr`, `totalIncomeIrr` and
`spentDeltaPercent` always describe the whole month, not the page.

### GET `/api/transactions/summary`

Month totals, previous-month delta, days left and the implied daily allowance
(`(income - spent) / days left`, floored at zero).

* Auth: Bearer · Success: `200` · Data: `TransactionSummaryDto` · Errors: `400`.

Request — `MonthRequest` (query):

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `year` | `integer` | Yes | Defaults to the current UTC year. |
| 2 | `month` | `integer` | Yes | 1-12; defaults to the current UTC month. |

### GET `/api/transactions/insights/weekly`

Spend per day for the current Monday-start week, with the delta versus the previous week.

* Auth: Bearer · Success: `200` · Data: `WeeklyInsightDto`.

No request body or parameters.

### POST `/api/transactions`

Record an expense or income. Expense saves re-evaluate the category budget and may raise a
near-limit or over-budget notification.

* Auth: Bearer · Success: `201` · Data: `TransactionDto` · Errors: `400` (validation,
  unknown/mismatched category), `404` (profile missing).

Request body — `SaveTransactionRequest`:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `kind` | `string` | No | `expense` (default) or `income`. |
| 2 | `amount` | `number` | No | In `currency`; must be > 0. |
| 3 | `currency` | `string` | Yes | Display currency; defaults to the profile home currency (`IRR` if unset). |
| 4 | `categorySlug` | `string` | Yes | From `GET /api/categories`; defaults to `other` (expense) or `salary` (income); must match `kind`. Max 40 chars. |
| 5 | `accountId` | `uuid` | Yes | From `GET /api/profile/accounts`. |
| 6 | `note` | `string` | Yes | Max 80 chars. |
| 7 | `occurredAt` | `date-time` | Yes | Defaults to now (UTC). |
| 8 | `clientUpdatedAt` | `date-time` | Yes | Sync stamp; defaults to now (UTC). |

### PUT `/api/transactions/{id}`

Edit a transaction (full replacement of the editable fields) and re-evaluate the budget for
expenses.

* Auth: Bearer · Success: `200` · Data: `TransactionDto` · Errors: `400`, `404` (transaction
  does not belong to you).

Path parameter:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Transaction id (also present in the body as `id`; keep both equal). |

Request body — `UpdateTransactionRequest` (all fields of `SaveTransactionRequest` plus):

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Transaction id. |
| 2 | `kind` | `string` | No | `expense` (default) or `income`. |
| 3 | `amount` | `number` | No | In `currency`; must be > 0. |
| 4 | `currency` | `string` | Yes | Display currency; defaults to the profile home currency. |
| 5 | `categorySlug` | `string` | Yes | Defaults to `other` / `salary`; must match `kind`. |
| 6 | `accountId` | `uuid` | Yes | Account reference. |
| 7 | `note` | `string` | Yes | Max 80 chars. |
| 8 | `occurredAt` | `date-time` | Yes | Defaults to the stored value. |
| 9 | `clientUpdatedAt` | `date-time` | Yes | Defaults to the server time. |

### DELETE `/api/transactions/{id}`

Delete a transaction. Budget notifications already raised are kept.

* Auth: Bearer · Success: `200` · Data: `bool` (`true`) · Errors: `404`.

Request — `DeleteTransactionRequest` (route-bound, no body):

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Transaction id. |

## Budget endpoints

### GET `/api/budgets/overview`

Budget usage, status and per-day allowance for a month.

* Auth: Bearer · Success: `200` · Data: `BudgetOverviewDto` · Errors: `400`.

Request — `BudgetOverviewRequest` (query):

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `year` | `integer` | Yes | Defaults to the current UTC year. |
| 2 | `month` | `integer` | Yes | 1-12; defaults to the current UTC month. |

Status is `onTrack` (< 80%), `nearLimit` (>= 80%) or `over` (>= 100%).

### GET `/api/budgets`

Every budget with its category, oldest first.

* Auth: Bearer · Success: `200` · Data: `BudgetDto[]`.

No request body or parameters.

### GET `/api/budgets/categories`

Expense categories that can receive a budget, ordered for the wizard.

* Auth: Bearer · Success: `200` · Data: `CategoryRefDto[]`.

No request body or parameters.

### POST `/api/budgets`

Create a monthly budget for one expense category. One budget per category.

* Auth: Bearer · Success: `201` · Data: `BudgetDto` · Errors: `400` (income category or
  validation), `404` (unknown category), `409` (category already has a budget).

Request body — `SaveBudgetRequest`:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `categoryId` | `uuid` | Yes | Expense category id. Send this or `categorySlug`. |
| 2 | `categorySlug` | `string` | Yes | Used when `categoryId` is omitted. |
| 3 | `monthlyLimitIrr` | `number` | No | Limit in IRR; must be > 0. |
| 4 | `rollover` | `boolean` | No | Carry unspent budget into the next month; default `false`. |

### PUT `/api/budgets/{id}`

Change a budget limit or rollover flag.

* Auth: Bearer · Success: `200` · Data: `BudgetDto` · Errors: `400` (limit not > 0), `404`.

Path parameter:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Budget id (also present in the body; keep both equal). |

Request body — `UpdateBudgetRequest`:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Budget id. |
| 2 | `monthlyLimitIrr` | `number` | No | Limit in IRR; must be > 0. |
| 3 | `rollover` | `boolean` | No | Carry unspent budget into the next month. |

### DELETE `/api/budgets/{id}`

Delete a budget. Transactions are untouched.

* Auth: Bearer · Success: `200` · Data: `bool` (`true`) · Errors: `404`.

Request — `DeleteBudgetRequest` (route-bound, no body):

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Budget id. |

## Goal endpoints

### GET `/api/goals`

Savings goals with progress, active first, then soonest target date.

* Auth: Bearer · Success: `200` · Data: `GoalDto[]`.

Request — `ListGoalsRequest` (query):

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `includeArchived` | `boolean` | No | Default `false`; `true` also returns archived goals. |

### POST `/api/goals`

Create a savings goal.

* Auth: Bearer · Success: `201` · Data: `GoalDto` · Errors: `400` (validation).

Request body — `CreateGoalRequest`:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `name` | `string` | No | Max 80 chars. |
| 2 | `targetIrr` | `number` | No | Target in IRR; must be > 0. |
| 3 | `savedIrr` | `number` | Yes | Opening balance; also recorded as the first contribution. Must be >= 0. |
| 4 | `targetDate` | `date-time` | Yes | Optional target date (UTC). |
| 5 | `iconKey` | `string` | Yes | Max 30 chars; defaults to `goal`. |

### PUT `/api/goals/{id}`

Rename, retarget, re-date or archive a goal. Only the fields you send change.

* Auth: Bearer · Success: `200` · Data: `GoalDto` · Errors: `400`, `404`.

Path parameter:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Goal id (also present in the body; keep both equal). |

Request body — `UpdateGoalRequest`:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Goal id. |
| 2 | `name` | `string` | Yes | Max 80 chars. |
| 3 | `targetIrr` | `number` | Yes | Must be > 0. |
| 4 | `targetDate` | `date-time` | Yes | New target date. |
| 5 | `iconKey` | `string` | Yes | Max 30 chars. |
| 6 | `isArchived` | `boolean` | Yes | Archive or restore the goal. |

Reaching the target raises a `goal_reached` notification once.

### DELETE `/api/goals/{id}`

Delete a goal and its contribution history.

* Auth: Bearer · Success: `200` · Data: `bool` (`true`) · Errors: `404`.

Request — `DeleteGoalRequest` (route-bound, no body):

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Goal id. |

### POST `/api/goals/{id}/contributions`

Add money to a goal. The amount is converted to IRR, added to the saved total, stored as a
contribution and the goal is re-checked for the reached notification.

* Auth: Bearer · Success: `200` · Data: `GoalDto` · Errors: `400`, `404`.

Path parameter:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Goal id (also present in the body; keep both equal). |

Request body — `ContributeGoalRequest`:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Goal id. |
| 2 | `amount` | `number` | No | Amount in `currency`; must be > 0. |
| 3 | `currency` | `string` | Yes | Display currency; defaults to the profile home currency. |
| 4 | `occurredAt` | `date-time` | Yes | Defaults to now (UTC). |

## Notification endpoints

### GET `/api/notifications`

Notification center grouped into Today, Yesterday and Earlier, newest first. `unreadCount`
always counts every unread notification, regardless of scope.

* Auth: Bearer · Success: `200` · Data: `NotificationListDto` · Errors: `400` (invalid
  scope).

Request — `ListNotificationsRequest` (query):

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `scope` | `string` | Yes | `all` (default) or `unread`. |

### POST `/api/notifications/{id}/read`

Mark one notification as read.

* Auth: Bearer · Success: `200` · Data: `NotificationReadDto` · Errors: `400` (invalid id),
  `404`.

Path parameter:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Notification id. |

No request body.

### POST `/api/notifications/{id}/unread`

Mark one notification as unread again (the Undo action).

* Auth: Bearer · Success: `200` · Data: `NotificationReadDto` · Errors: `400`, `404`.

Path parameter:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Notification id. |

No request body.

### POST `/api/notifications/read-all`

Mark every notification as read.

* Auth: Bearer · Success: `200` · Data: `integer` (how many changed).

No request body or parameters.

## Dashboard endpoints

### GET `/api/dashboard`

Compose the whole home screen for a month.

* Auth: Bearer · Success: `200` · Data: `DashboardDto` · Errors: `400`, `404` (profile
  missing).

Request — `DashboardRequest` (query):

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `year` | `integer` | Yes | Defaults to the current UTC year. |
| 2 | `month` | `integer` | Yes | 1-12; defaults to the current UTC month. |

`safeToSpend` is the smaller of the remaining budget and (income - spent), split per remaining
day.

## Settings and currency endpoints

### GET `/api/settings`

Everything the settings screen needs: profile preferences, app version, privacy path, rates
timestamp, supported currencies and locales.

* Auth: Bearer · Success: `200` · Data: `SettingsDto` · Errors: `404`.

No request body or parameters.

### PUT `/api/settings`

Update name, home currency, secondary display, language, appearance or quiet hours. Only sent
fields change; sending `displayName` also refreshes the initials.

* Auth: Bearer · Success: `200` · Data: `SettingsDto` · Errors: `400` (validation), `404`.

Request body — `UpdateSettingsRequest`:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `displayName` | `string` | Yes | Max 120 chars. |
| 2 | `homeCurrency` | `string` | Yes | `IRR`, `USD`, `EUR`, `AED` or `TRY`. |
| 3 | `secondaryDisplay` | `boolean` | Yes | Show a secondary currency beside IRR amounts. |
| 4 | `language` | `string` | Yes | `en`, `fa` or `fr`. |
| 5 | `appearance` | `string` | Yes | `system`, `light` or `dark`. |
| 6 | `quietHours` | `string` | Yes | Max 20 chars, e.g. `22:00-07:00`. |

### GET `/api/settings/currencies`

Supported display currencies with code, decimals, symbol, IRR-per-unit rate and localized
names.

* Auth: Bearer · Success: `200` · Data: `CurrencyDto[]`.

No request body or parameters.

### GET `/api/rates`

Latest IRR reference rates (same catalog as `/api/settings/currencies`).

* Auth: Bearer · Success: `200` · Data: `CurrencyDto[]`.

No request body or parameters.

### GET `/api/settings/locales`

Languages and text direction (`fa` is `rtl`).

* Auth: Bearer · Success: `200` · Data: `LocaleDto[]`.

No request body or parameters.

### POST `/api/settings/convert`

Convert an amount between two supported currencies through the IRR reference rates.

* Auth: Bearer · Success: `200` · Data: `ConversionDto` · Errors: `400`.

Request body — `ConvertCurrencyRequest`:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `from` | `string` | No | Source currency code; default `IRR`. |
| 2 | `to` | `string` | No | Target currency code; default `USD`. |
| 3 | `amount` | `number` | No | Amount in `from`; must be >= 0. |

## Sync endpoints

### POST `/api/sync/push`

Flush the offline outbox. Applies queued transactions with last-write-wins by
`clientUpdatedAt`; invalid items go to `skipped`.

* Auth: Bearer · Success: `200` · Data: `SyncPushResultDto` · Errors: `404` (profile
  missing).

Request body — `SyncPushRequest`:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `items` | `SyncTransactionItem[]` | No | Default empty array. |

`SyncTransactionItem`:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Client-generated id; also the server row id (upsert key). |
| 2 | `kind` | `string` | No | `expense` (default) or `income`. |
| 3 | `amountIrr` | `number` | No | Amount in IRR; preferred. |
| 4 | `categorySlug` | `string` | No | Default `other` (expense) or `salary` (income); must match `kind`. |
| 5 | `accountId` | `uuid` | Yes | Optional account. |
| 6 | `note` | `string` | Yes | Optional note. |
| 7 | `occurredAt` | `date-time` | Yes | Defaults to now (UTC) for new rows. |
| 8 | `clientUpdatedAt` | `date-time` | Yes | Decides last-write-wins precedence; defaults to now (UTC). |
| 9 | `enteredCurrency` | `string` | Yes | Currency typed by the user; defaults to the home currency. |
| 10 | `enteredAmount` | `number` | Yes | Converted to IRR when `amountIrr` is zero. |
| 11 | `fxRate` | `number` | Yes | Rate kept for display. |

An existing row is skipped when its stored `clientUpdatedAt` is newer than the incoming one.
Items with an invalid kind, unknown/mismatched category or non-positive amount are also
skipped. Applied expense items re-evaluate budgets.

### GET `/api/sync/pull`

Fetch server changes since the last sync.

* Auth: Bearer · Success: `200` · Data: `SyncPullDto` · Errors: `404`.

Request — `SyncPullRequest` (query):

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `since` | `date-time` | Yes | ISO UTC timestamp. Transactions are limited to `clientUpdatedAt >= since`, budgets and goals to their last modification. Omit for a full pull. |

At most 500 transactions are returned. The call stamps `lastSyncedAt` on the profile.

## Infrastructure endpoints

### GET `/api/health`

Health checks for the configured dependencies. Public, no envelope.

* Auth: Public · Success: `200` when healthy, `503` otherwise · Data:
  `HealthCheckResponse`.

No request body or parameters. In the InMemory configuration no dependency checks are
registered, so the response is:

```json
{ "status": "Healthy", "totalDuration": "00:00:00.0000308", "entries": [] }
```

Additional infrastructure endpoints provided by BaseApi:

| Route | Purpose |
| --- | --- |
| `GET /health/live` | Liveness probe. |
| `GET /health/ready` | Readiness probe over the configured dependencies. |
| `GET /health-ui` | Health Checks UI dashboard. |
| `GET /metrics` | OpenTelemetry metrics in Prometheus text format. |

## Observability: Seq and Vector

Cashman API emits structured logs through Serilog. Each event is a compact CLEF JSON object
(`@t`, `@mt`, `@l`, plus structured properties), so the same record can go to the console, to
Seq, or through Vector without reformatting.

```
                          ┌──────────────► Seq (http://localhost:5341)        direct sink (local dev)
Serilog ──► console       │
   │                      │
   └──► logs/cashman-api-YYYYMMDD.log ──► Vector ──► Seq (CLEF over HTTP)        container stack
```

### What is logged

* Startup and shutdown, unhandled exceptions, IdentityServer/EF warnings and application events.
* One completion event per HTTP request with `RequestMethod`, `RequestPath`, `StatusCode`,
  `Elapsed`, `RequestHost`, `RequestScheme`, `RequestId`, `TraceId`, `SpanId` and, for
  authenticated calls, `UserId`.
* Health, Swagger and `/metrics` requests are logged at `Debug` so probes do not flood Seq.
* Request bodies are logged only at `Debug`, only for JSON bodies up to 8 KB, and the values of
  `password`, `currentPassword`, `newPassword`, `confirmPassword`, `token`, `refreshToken`,
  `accessToken`, `apiKey` and `secret` are replaced with `***`.

### Files

| Path | Purpose |
| --- | --- |
| `src/Cashman.Api/Infrastructure/Logging/ObservabilitySetup.cs` | Serilog configuration (console, CLEF file, Seq sinks). |
| `src/Cashman.Api/Dockerfile` | Container image used by the compose stack. |
| `monitoring/vector.toml` | Vector source, CLEF remap transform and Seq HTTP sink for the Docker stack. |
| `monitoring/vector.local.toml` | Same pipeline for running Vector natively against host paths. |
| `docker-compose.yml` | Cashman API + Seq + Vector, with shared log and checkpoint volumes. |
| `vector-data/.gitkeep` | Keeps the native Vector checkpoint directory present. |
| `src/Cashman.Api/logs/cashman-api-YYYYMMDD.log` | Compact CLEF JSON, retained for 7 days (local runs). |

### Run the full stack with Docker

```bash
docker compose up --build
```

| Service | URL |
| --- | --- |
| Seq UI | `http://localhost:5341` |
| Cashman API / Swagger | `http://localhost:6100/swagger` |
| Vector API (GraphQL) | `http://localhost:8686/graphql` |
| Vector health | `http://localhost:8686/health` |

In this stack the API writes JSON logs to the shared `cashman-logs` volume, Vector tails that
volume and forwards the events to Seq. The direct Seq sink is disabled with
`Monitoring__Seq__Enabled=false` so the same event is not ingested twice.

### Run the API locally

```bash
docker compose up -d seq          # Seq only; logs go directly to Seq
dotnet run --project src/Cashman.Api
```

To exercise the file pipeline with a host-run API, use the native Vector binary (the compose
Vector service reads the container log volume, not the host working tree):

```bash
docker compose up -d seq
Monitoring__Seq__Enabled=false dotnet run --project src/Cashman.Api   # terminal 1
vector --config monitoring/vector.local.toml                        # terminal 2
```

`monitoring/vector.local.toml` tails `src/Cashman.Api/logs` and sends to Seq on
`http://localhost:5341`.

### Configuration

| Key | Environment variable | Default | Meaning |
| --- | --- | --- | --- |
| `Monitoring:Seq:Enabled` | `Monitoring__Seq__Enabled` | `true` | Write directly to Seq. |
| `Monitoring:Seq:ServerUrl` | `Monitoring__Seq__ServerUrl` | `http://localhost:5341` | Seq base URL. |
| `Monitoring:Seq:ApiKey` | `Monitoring__Seq__ApiKey` | empty | Ingestion API key when Seq authentication is enabled. |
| `Monitoring:Seq:SelfLog` | `Monitoring__Seq__SelfLog` | `false` | Write Seq sink transport errors to stderr (Development only). |
| `Monitoring:File:Enabled` | `Monitoring__File__Enabled` | `true` | Write the CLEF JSON file that Vector tails. |
| `Monitoring:File:Directory` | `Monitoring__File__Directory` | `logs` | Log directory, relative to the content root or absolute. |
| `Monitoring:ConsoleJson` | `Monitoring__ConsoleJson` | `false` | `true` emits compact JSON to the console; `false` uses readable text. |
| `Serilog:MinimumLevel:Default` | `Serilog__MinimumLevel__Default` | `Information` | Global minimum level. |
| `Serilog:MinimumLevel:Override:*` | `Serilog__MinimumLevel__Override__*` | AspNetCore/EF = `Warning` | Per-category overrides. |

The Seq sink queues events and retries when Seq is unreachable, so the API starts and serves
requests normally without the monitoring stack.

### Seq query examples

```sql
select * from stream where @Level = 'Error'
select RequestPath, count(*) from stream where @mt like 'HTTP%' group by RequestPath
select count(*) from stream where StatusCode >= 500
```

Vector forwards the CLEF events to Seq at `POST /api/events/raw` with
`Content-Type: application/vnd.serilog.clef`; its GraphQL API can introspect the pipeline at
`http://localhost:8686/graphql`.

## CI/CD pipeline

`.github/workflows/ci-cd.yml` runs on pushes and pull requests to `main` and `develop`, and can be
started manually with `workflow_dispatch`.

| Stage | Job | Trigger | What it does |
| --- | --- | --- | --- |
| 1. Build | `build` | every run | Restores, builds `CashmanApi.sln` in `Release`, publishes the API and uploads the `cashman-api-publish` artifact. |
| 2. Test | `test` | after `build` | Runs the xUnit suite with `builder.sh test` and uploads the TRX results. Tests gate the staging job. |
| 3. Stage | `stage` | pushes to `main` | Builds the container image, pushes `latest`, `staging` and `<commit-sha>` tags to GHCR, then optionally deploys over SSH. |

The image is `ghcr.io/<owner>/<repository>` and is pulled by the staging host
through the `CASHMAN_IMAGE` variable in `docker-compose.yml`.

### builder.sh

All CI commands and local workflows use the same script:

```bash
bash builder.sh restore     # dotnet restore
bash builder.sh build       # Release build
bash builder.sh test        # tests + artifacts/test-results/cashman-api.trx
bash builder.sh publish     # artifacts/publish
bash builder.sh docker      # cashman-api:<short-sha>
bash builder.sh all         # restore + build + test + publish
bash builder.sh clean       # clean build outputs and artifacts
```

`CONFIGURATION`, `IMAGE`, `TAG`, `ARTIFACTS_DIR`, `PUBLISH_DIR` and the project paths can be
overridden through environment variables.

### Staging secrets

Create a GitHub environment named `staging`, then add these environment secrets:

| Secret | Required | Purpose |
| --- | --- | --- |
| `STAGING_HOST` | for SSH deploy | Staging server hostname or IP. |
| `STAGING_USER` | for SSH deploy | SSH user. |
| `STAGING_SSH_KEY` | for SSH deploy | Private key allowed to run Docker on the host. |
| `STAGING_KNOWN_HOSTS` | no | Pinned `known_hosts` entry; when omitted the workflow uses `ssh-keyscan`. |
| `STAGING_PATH` | no | Compose project directory on the host (default `/opt/cashman`). |

If the three required SSH secrets are absent, the image is still built and pushed to GHCR and the
deploy step is skipped. The host checkout must contain the current `docker-compose.yml`; the
deploy command runs `docker compose pull` and `docker compose up -d --no-build` for the API service
with `CASHMAN_IMAGE` pointing at the commit image.

The workflow uses `GITHUB_TOKEN` with `packages: write`; no extra registry secret is needed. Make
sure the GHCR package allows the repository to publish it.

### Dependabot

Version updates are currently **disabled**: the policy is kept as
`.github/dependabot.yml.disabled`, which Dependabot ignores.

To enable or disable it yourself:

1. Open **Actions → Dependabot Toggle → Run workflow** on `main`.
2. Choose `enabled` or `disabled`, then run the workflow.

The workflow renames the file between `dependabot.yml` and
`dependabot.yml.disabled` and commits the change. Dependabot security alerts and
security updates are separate repository settings and are not affected.

When enabled, `.github/dependabot.yml` opens weekly grouped pull requests for:

* NuGet packages (minor and patch updates grouped; major updates stay separate),
* GitHub Actions used by the workflow,
* the .NET base image in `src/Cashman.Api/Dockerfile`.

Compose services pin `latest` images (`seq`, `vector`), so there is no Docker update
entry for the repository root — Dependabot requires a Dockerfile or Kubernetes
manifest in the configured directory.

## Response DTO reference

Properties use the JSON (camelCase) names. `T[]` means a JSON array.

### Shared DTOs

#### CategoryRefDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Category id (used for budgets). |
| 2 | `slug` | `string` | No | Category slug (used for transactions). |
| 3 | `name` | `string` | No | Display name. |
| 4 | `iconKey` | `string` | No | Icon token, e.g. `cart`, `wallet`, `car`. |
| 5 | `tone` | `string` | No | `ok`, `warn`, `danger` or `info`. |
| 6 | `kind` | `string` | No | `expense` or `income`. |

#### AccountRefDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Account id. |
| 2 | `name` | `string` | No | Account name. |
| 3 | `institution` | `string` | No | Bank/institution name. |
| 4 | `kind` | `string` | No | `cash`, `card` or `auto`. |

#### AccountDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Account id. |
| 2 | `name` | `string` | No | Account name. |
| 3 | `institution` | `string` | No | Bank/institution name. |
| 4 | `kind` | `string` | No | `cash`, `card` or `auto`. |
| 5 | `isDefault` | `boolean` | No | `true` for the default account (Cash). |

#### CurrencyDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `code` | `string` | No | ISO code: `IRR`, `USD`, `EUR`, `AED`, `TRY`. |
| 2 | `decimals` | `integer` | No | Decimal places for display. |
| 3 | `symbol` | `string` | No | Display symbol. |
| 4 | `rateToIrr` | `number` | No | IRR per 1 unit. |
| 5 | `names` | `object` | No | Map of language code (`en`, `fa`, `fr`) to localized name. |

#### LocaleDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `code` | `string` | No | `en`, `fa` or `fr`. |
| 2 | `name` | `string` | No | English name. |
| 3 | `nativeName` | `string` | No | Name in the language itself. |
| 4 | `direction` | `string` | No | `ltr` or `rtl`. |

#### ProfileStatsDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `transactions` | `integer` | No | All transactions. |
| 2 | `budgets` | `integer` | No | All budgets. |
| 3 | `goals` | `integer` | No | Non-archived goals. |

#### ProfileDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Profile id. |
| 2 | `displayName` | `string` | No | Full display name. |
| 3 | `firstName` | `string` | No | First token of the display name. |
| 4 | `email` | `string` | No | Account email. |
| 5 | `avatarInitials` | `string` | No | Initials derived from the name. |
| 6 | `homeCurrency` | `string` | No | Preferred display currency. |
| 7 | `secondaryDisplay` | `boolean` | No | Show a secondary currency. |
| 8 | `language` | `string` | No | `en`, `fa` or `fr`. |
| 9 | `appearance` | `string` | No | `system`, `light` or `dark`. |
| 10 | `quietHours` | `string` | No | Defaults to `22:00-07:00`. |
| 11 | `lastSyncedAt` | `date-time` | Yes | Last sync stamp; `null` before the first sync. |
| 12 | `stats` | `ProfileStatsDto` | No | Ledger counters. |

#### AuthResponseDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `token` | `string` | No | Bearer JWT. |
| 2 | `expiresAtUtc` | `date-time` | No | Token expiry. |
| 3 | `profile` | `ProfileDto` | No | Full profile. |

#### ForgotPasswordResponseDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `message` | `string` | No | Neutral confirmation message. |
| 2 | `developmentToken` | `string` | Yes | Reset token, only populated in Development. |

### Transaction DTOs

#### TransactionDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Transaction id. |
| 2 | `kind` | `string` | No | `expense` or `income`. |
| 3 | `amountIrr` | `number` | No | Amount in IRR. |
| 4 | `category` | `CategoryRefDto` | No | Category. |
| 5 | `account` | `AccountRefDto` | Yes | Account, when one was set. |
| 6 | `note` | `string` | Yes | Free-text note. |
| 7 | `occurredAt` | `date-time` | No | When the money moved (UTC). |
| 8 | `enteredCurrency` | `string` | No | Currency the user typed. |
| 9 | `enteredAmount` | `number` | Yes | Amount in `enteredCurrency`. |
| 10 | `fxRate` | `number` | Yes | IRR per unit; `null` for IRR entries. |

#### TransactionDayGroupDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `date` | `string` | No | `yyyy-MM-dd`. |
| 2 | `label` | `string` | No | `Today · 12 Nov` style label. |
| 3 | `totalIrr` | `number` | No | Sum of the day's transactions. |
| 4 | `items` | `TransactionDto[]` | No | Transactions in the day. |

#### TransactionListDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `year` | `integer` | No | Month year. |
| 2 | `month` | `integer` | No | Month number. |
| 3 | `page` | `integer` | No | Current page. |
| 4 | `pageSize` | `integer` | No | Page size (1-100). |
| 5 | `totalCount` | `integer` | No | Matching transactions across all pages. |
| 6 | `totalPages` | `integer` | No | Ceiling of `totalCount / pageSize`; `0` when empty. |
| 7 | `totalSpentIrr` | `number` | No | Month expenses. |
| 8 | `totalIncomeIrr` | `number` | No | Month income. |
| 9 | `spentDeltaPercent` | `number` | Yes | Change vs previous month; `null` when the previous month had no spend. |
| 10 | `groups` | `TransactionDayGroupDto[]` | No | Day groups, newest first. |

#### TransactionSummaryDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `year` | `integer` | No | Month year. |
| 2 | `month` | `integer` | No | Month number. |
| 3 | `spentIrr` | `number` | No | Month expenses. |
| 4 | `incomeIrr` | `number` | No | Month income. |
| 5 | `netIrr` | `number` | No | `incomeIrr - spentIrr`. |
| 6 | `spentDeltaPercent` | `number` | Yes | Change vs previous month; `null` when previous spend is zero. |
| 7 | `transactionCount` | `integer` | No | Month transactions. |
| 8 | `daysInMonth` | `integer` | No | Days in the month. |
| 9 | `daysLeft` | `integer` | No | Remaining days including today. |
| 10 | `dailyAllowanceIrr` | `number` | No | `max(0, income - spent) / daysLeft`, rounded. |

#### WeekDayDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `date` | `string` | No | `yyyy-MM-dd`. |
| 2 | `label` | `string` | No | Single weekday letter. |
| 3 | `amountIrr` | `number` | No | Spend on that day. |
| 4 | `isToday` | `boolean` | No | Marks the current UTC day. |

#### WeeklyInsightDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `weekStart` | `date-time` | No | Monday 00:00 UTC. |
| 2 | `spentIrr` | `number` | No | Week expenses. |
| 3 | `deltaPercent` | `number` | Yes | Change vs previous week; `null` when previous spend is zero. |
| 4 | `days` | `WeekDayDto[]` | No | Seven day buckets, Monday first. |

### Budget DTOs

#### BudgetItemDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Budget id. |
| 2 | `categoryId` | `uuid` | No | Category id. |
| 3 | `categorySlug` | `string` | No | Category slug. |
| 4 | `categoryName` | `string` | No | Category name. |
| 5 | `iconKey` | `string` | No | Category icon key. |
| 6 | `limitIrr` | `number` | No | Monthly limit. |
| 7 | `spentIrr` | `number` | No | Spend in the month. |
| 8 | `remainingIrr` | `number` | No | `limit - spent`. |
| 9 | `percentUsed` | `number` | No | `spent / limit * 100`, one decimal. |
| 10 | `status` | `string` | No | `onTrack`, `nearLimit` or `over`. |
| 11 | `statusLabel` | `string` | No | `On track`, `Near limit` or `Over budget`. |
| 12 | `rollover` | `boolean` | No | Rollover flag. |

#### BudgetOverviewDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `year` | `integer` | No | Month year. |
| 2 | `month` | `integer` | No | Month number. |
| 3 | `totalLimitIrr` | `number` | No | Sum of limits. |
| 4 | `totalSpentIrr` | `number` | No | Total spend in budgeted categories. |
| 5 | `totalRemainingIrr` | `number` | No | `totalLimit - totalSpent`. |
| 6 | `percentUsed` | `number` | No | Overall percent used. |
| 7 | `status` | `string` | No | Overall status. |
| 8 | `statusLabel` | `string` | No | Label for the overall status. |
| 9 | `daysLeft` | `integer` | No | Days left in the month. |
| 10 | `perDayLeftIrr` | `number` | No | Remaining budget per remaining day. |
| 11 | `resetsOn` | `date-time` | No | First day of the next month. |
| 12 | `categories` | `BudgetItemDto[]` | No | One item per budget. |

#### BudgetDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Budget id. |
| 2 | `categoryId` | `uuid` | No | Category id. |
| 3 | `categorySlug` | `string` | No | Category slug. |
| 4 | `categoryName` | `string` | No | Category name. |
| 5 | `iconKey` | `string` | No | Category icon key. |
| 6 | `monthlyLimitIrr` | `number` | No | Monthly limit. |
| 7 | `rollover` | `boolean` | No | Rollover flag. |

### Goal DTO

#### GoalDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Goal id. |
| 2 | `name` | `string` | No | Goal name. |
| 3 | `targetIrr` | `number` | No | Target amount. |
| 4 | `savedIrr` | `number` | No | Saved so far. |
| 5 | `remainingIrr` | `number` | No | `max(0, target - saved)`. |
| 6 | `percent` | `number` | No | `saved / target * 100`, one decimal; `0` when target is 0. |
| 7 | `targetDate` | `date-time` | Yes | Optional target date. |
| 8 | `iconKey` | `string` | No | Icon key. |
| 9 | `isReached` | `boolean` | No | `savedIrr >= targetIrr`. |
| 10 | `isArchived` | `boolean` | No | Archived flag. |

### Notification DTOs

#### NotificationDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Notification id. |
| 2 | `type` | `string` | No | `welcome`, `budget_warning`, `budget_over` or `goal_reached`. |
| 3 | `title` | `string` | No | Title line. |
| 4 | `body` | `string` | No | Body text. |
| 5 | `iconTone` | `string` | No | `ok` or `warn` for notifications. |
| 6 | `isRead` | `boolean` | No | Read flag. |
| 7 | `occurredAt` | `date-time` | No | When it was raised. |
| 8 | `relativeTime` | `string` | No | Human relative time, e.g. `2 hours ago`, `Yesterday`, `12 Nov`. |

#### NotificationGroupDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `label` | `string` | No | `Today`, `Yesterday` or `Earlier`. |
| 2 | `items` | `NotificationDto[]` | No | Notifications in the group. |

#### NotificationListDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `scope` | `string` | No | Scope that produced the list: `all` or `unread`. |
| 2 | `unreadCount` | `integer` | No | Unread notifications overall. |
| 3 | `groups` | `NotificationGroupDto[]` | No | Grouped notifications. |

#### NotificationReadDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Notification id. |
| 2 | `isRead` | `boolean` | No | New read flag. |
| 3 | `unreadCount` | `integer` | No | Unread notifications after the change. |

### Dashboard DTOs

#### DashboardOwnerDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `displayName` | `string` | No | Full display name. |
| 2 | `firstName` | `string` | No | First name for the greeting. |
| 3 | `initials` | `string` | No | Avatar initials. |
| 4 | `homeCurrency` | `string` | No | Display currency. |
| 5 | `language` | `string` | No | UI language. |

#### DashboardMonthDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `year` | `integer` | No | Month year. |
| 2 | `month` | `integer` | No | Month number. |
| 3 | `daysInMonth` | `integer` | No | Days in the month. |
| 4 | `daysLeft` | `integer` | No | Remaining days. |

#### SafeToSpendDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `amountIrr` | `number` | No | Safe-to-spend amount. |
| 2 | `dailyAllowanceIrr` | `number` | No | Amount per remaining day. |
| 3 | `percentOfBudget` | `number` | No | `amountIrr / totalLimit * 100`, one decimal; `0` without budgets. |
| 4 | `status` | `string` | No | `onTrack`, `nearLimit` or `over`. |
| 5 | `statusLabel` | `string` | No | Human label. |

#### DashboardStatsDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `spentIrr` | `number` | No | Month expenses. |
| 2 | `spentDeltaPercent` | `number` | Yes | Change vs previous month; `null` when previous spend is zero. |
| 3 | `savedIrr` | `number` | No | Goal contributions this month. |
| 4 | `savedDeltaIrr` | `number` | No | Change vs previous month. |

#### DashboardSyncDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `lastSyncedAt` | `date-time` | Yes | Last sync stamp. |
| 2 | `offlineFirst` | `boolean` | No | Always `true` (the app is offline-first). |

#### DashboardDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `owner` | `DashboardOwnerDto` | No | Greeting identity. |
| 2 | `month` | `DashboardMonthDto` | No | Month window. |
| 3 | `safeToSpend` | `SafeToSpendDto` | No | Safe-to-spend hero. |
| 4 | `stats` | `DashboardStatsDto` | No | Spent/saved stats. |
| 5 | `budgets` | `BudgetItemDto[]` | No | Budget items. |
| 6 | `recentTransactions` | `TransactionDto[]` | No | Five latest transactions. |
| 7 | `week` | `WeeklyInsightDto` | No | Weekly chart data. |
| 8 | `unreadNotifications` | `integer` | No | Unread notification count. |
| 9 | `sync` | `DashboardSyncDto` | No | Sync state. |

### Settings DTOs

#### SettingsDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `displayName` | `string` | No | Full display name. |
| 2 | `email` | `string` | No | Account email. |
| 3 | `avatarInitials` | `string` | No | Avatar initials. |
| 4 | `homeCurrency` | `string` | No | Display currency. |
| 5 | `secondaryDisplay` | `boolean` | No | Secondary currency toggle. |
| 6 | `language` | `string` | No | UI language. |
| 7 | `appearance` | `string` | No | Theme. |
| 8 | `quietHours` | `string` | No | Quiet-hours window. |
| 9 | `version` | `string` | No | App version (`1.0.0`). |
| 10 | `privacy` | `string` | No | Privacy path (`/privacy`). |
| 11 | `ratesUpdatedAt` | `date-time` | No | When the rates were loaded. |
| 12 | `currencies` | `CurrencyDto[]` | No | Supported currencies. |
| 13 | `locales` | `LocaleDto[]` | No | Supported locales. |

#### ConversionDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `from` | `string` | No | Source currency code. |
| 2 | `to` | `string` | No | Target currency code. |
| 3 | `amount` | `number` | No | Input amount. |
| 4 | `result` | `number` | No | Converted amount, rounded to the target decimals. |
| 5 | `rate` | `number` | No | Effective `from -> to` rate (six decimals). |
| 6 | `updatedAt` | `date-time` | No | Rates timestamp. |

### Sync DTOs

#### SyncPushResultDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `applied` | `uuid[]` | No | Ids that were inserted or updated. |
| 2 | `skipped` | `uuid[]` | No | Ids ignored (stale, invalid or already newer on the server). |
| 3 | `serverTime` | `date-time` | No | Server time when the batch was processed. |
| 4 | `lastSyncedAt` | `date-time` | Yes | New sync stamp on the profile. |

#### SyncPullDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `serverTime` | `date-time` | No | Server time of the pull. |
| 2 | `lastSyncedAt` | `date-time` | Yes | New sync stamp on the profile. |
| 3 | `transactions` | `TransactionDto[]` | No | Up to 500 changed transactions. |
| 4 | `budgets` | `BudgetDto[]` | No | Changed budgets. |
| 5 | `goals` | `GoalDto[]` | No | Changed goals. |
| 6 | `settings` | `SettingsDto` | No | Current settings snapshot. |

### Health DTOs

#### HealthCheckResponse

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `status` | `string` | No | `Healthy`, `Degraded` or `Unhealthy`. |
| 2 | `totalDuration` | `string` | No | TimeSpan serialized as `hh:mm:ss.fffffff`. |
| 3 | `entries` | `HealthCheckEntryResponse[]` | No | One entry per registered check. |

#### HealthCheckEntryResponse

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `component` | `string` | No | Check name. |
| 2 | `status` | `string` | No | Health status of the check. |
| 3 | `description` | `string` | Yes | Optional description. |
| 4 | `duration` | `string` | No | TimeSpan serialized as `hh:mm:ss.fffffff`. |

## Error responses

All error responses use the same envelope (`isSuccess:false`, `data:null`, structured `error`, `meta` present). `error.code` is stable/machine-readable; `message`/`errors[]` are legacy mirrors.

| Status | `error.code` examples | When |
| --- | --- | --- |
| `400` | `validation.failed`, `request.invalid_month`, `transaction.kind_invalid`, `category.unknown`/`category.kind_mismatch`, `category.kind_invalid`, `notification.scope_invalid`/`id_invalid`, `auth.reset_token_invalid`, `auth.delete_confirmation_invalid`, `auth.password_incorrect` | Invalid input/validation, invalid month/kind/scope, wrong confirmation/password, invalid reset token. |
| `401` | `auth.invalid_credentials`, `auth.token_invalid` | Wrong login credentials, or missing/expired/invalid bearer token. |
| `404` | `profile.not_found`, `transaction.not_found`, `budget.not_found`/`budget.category_not_found`, `goal.not_found`, `notification.not_found`, `auth.user_not_found`, `request.route_not_found` | Missing resource/route for the signed-in user. |
| `409` | `budget.duplicate_category`, `auth.profile_missing` | Duplicate budget for a category; identity without a profile. |
| `415` | `request.unsupported_media_type` | JSON body expected but content type missing/mismatched. |
| `500` | `server.internal` | Unexpected server error (retryable). |

## Layout and implementation notes

```
cashman-api/
  CashmanApi.sln
  builder.sh            restore/build/test/publish/docker commands used by CI and locally
  docker-compose.yml    Cashman API + Seq + Vector
  .github/
    workflows/ci-cd.yml build -> test -> staging pipeline
    workflows/dependabot-toggle.yml enable/disable Dependabot from the Actions UI
    dependabot.yml.disabled          NuGet, Actions and Docker update policy (disabled)
  monitoring/
    vector.toml         file -> CLEF -> Seq pipeline (Docker)
    vector.local.toml   same pipeline for a native Vector run
  src/
    BaseApi/            vendored base back-end (identity, IdentityServer, EF, Mongo/Redis, health, metrics)
    Cashman.Api/           the microservice
      Contracts/        response DTOs shared by every slice
      Domain/           entities and system category ids
      Features/         FastEndpoints slices grouped by screen
      Infrastructure/   context, JWT, currency catalog, services, seeding, logging
      Dockerfile        production image for the compose stack
  tests/
    Cashman.Api.Tests/     WebApplicationFactory integration tests over the InMemory database
```

* **One database, one model.** `CashmanDbContext` derives from BaseApi's `ApplicationDbContext`,
  adds the Cashman tables and replaces the registration so the base repositories/unit of work keep
  working. In InMemory mode the database is called `CashmanDb`.
* **Auth.** The base API's Duende pipeline has no default scheme, so Cashman registers its own
  `CashmanBearer` JWT scheme as the app default. Tokens carry `sub`, `email` and `name` claims.
* **Endpoints.** FastEndpoints discovers both assemblies. The base monitoring page that also
  claimed `GET /api/dashboard` is filtered out so the product dashboard owns that route.
* **Swagger.** Every operation is described by `CashmanSwaggerOperationFilter`, which documents
  query/route parameters, request bodies and the `Result<T>` envelope, and applies the bearer
  scheme.
* **Tests.** `dotnet test` boots the real pipeline with `WebApplicationFactory`, the InMemory
  database and a test signing key, then exercises registration, the ledger/dashboard flow,
  budget uniqueness and the sync last-write-wins rule.
* `Jwt:Key` falls back to a development-only signing key; set a real secret before deploying.
* Currency rates are static reference values mirrored from the design tokens.
* The base API's Duende IdentityServer license warnings are expected in development.
