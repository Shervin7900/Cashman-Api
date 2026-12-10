# Cashman API — Android Developer Guide

This document is the integration guide for an Android app that consumes the Cashman
personal-finance API. It explains every part of the repository, the wire format, the
authentication flow, and all 43 HTTP endpoints with their request DTOs, response DTOs
and every DTO property (name, type and whether it is nullable).

The backend-facing documentation lives in [`README.md`](README.md). This file focuses
on what an Android client needs.

---

## Contents

1. [What the project contains](#1-what-the-project-contains)
2. [How the service is put together](#2-how-the-service-is-put-together)
3. [Connecting from Android](#3-connecting-from-android)
4. [Authentication](#4-authentication)
5. [Response envelope, validation and errors](#5-response-envelope-validation-and-errors)
6. [Domain values the UI must handle](#6-domain-values-the-ui-must-handle)
7. [Endpoint index](#7-endpoint-index)
8. [Endpoint reference](#8-endpoint-reference)
9. [Response DTO reference](#9-response-dto-reference)
10. [Android integration recipes](#10-android-integration-recipes)
11. [Offline-first sync](#11-offline-first-sync)
12. [Development database and server behavior](#12-development-database-and-server-behavior)
13. [Troubleshooting](#13-troubleshooting)
14. [Repository layout](#14-repository-layout)

---

## 1. What the project contains

The repository is a .NET 10 solution with one product API, a reusable base backend,
integration tests and the local observability/CI scaffolding.

| Path | What it is | Relevance to Android |
| --- | --- | --- |
| `src/Cashman.Api` | The product API. Contains all `/api/*` endpoints, DTOs, domain entities, services and the Cashman database. | This is the service you call. |
| `src/BaseApi` | Vendored base backend: ASP.NET Identity, IdentityServer, EF Core plumbing, health checks, Prometheus metrics, exception/performance/logging middleware and the `Result` envelope. | Supplies the user store, middleware and response envelope. Do not call its IdentityServer/OIDC routes; use `/api/auth/*`. |
| `tests/Cashman.Api.Tests` | Five end-to-end integration tests using `WebApplicationFactory` and the in-memory database. | Confirms the documented flows work; no client code needed. |
| `monitoring/` | Vector and Seq configuration. | Server-side logging only. |
| `docker-compose.yml` | Runs the API, Seq and Vector locally; API is published on port `6100`. | Useful for an emulator-friendly local backend. |
| `src/Cashman.Api/Dockerfile` | Multi-stage image build for the API. | Used by CI/CD and Docker Compose. |
| `builder.sh` | Local/CI commands: `restore`, `build`, `test`, `publish`, `docker`, `all`. | Not part of the Android app. |
| `.github/` | CI/CD workflow, Dependabot policy and the Dependabot on/off workflow. | Not part of the Android app. |
| `README.md` | Backend and operations documentation. | Reference for server behavior. |
| `aria-readme.md` | This Android integration guide. | Start here. |

### Services inside `Cashman.Api`

| Area | Responsibility |
| --- | --- |
| Auth and profile | Registration, login, password reset/change, account deletion, profile and accounts. |
| Categories | The fixed expense/income category catalog. |
| Transactions | Monthly ledger, totals, weekly insight, CRUD. |
| Budgets | Monthly limits per expense category, overview and status. |
| Goals | Savings goals and contributions. |
| Notifications | Generated notifications, read/unread state. |
| Dashboard | One composed payload for the home screen. |
| Settings | Preferences, currencies, locales and conversion. |
| Sync | Offline outbox push and incremental pull. |
| Health | Public health endpoint plus base liveness/readiness/metrics routes. |

---

## 2. How the service is put together

```text
Android app (Retrofit / OkHttp)
        |
        |  HTTPS + JSON (camelCase) + Authorization: Bearer <JWT>
        v
Cashman.Api  (ASP.NET Core / FastEndpoints)
  |
  |-- /api/auth/*        -> ASP.NET Identity (ApplicationUser) + Cashman JWT
  |-- /api/profile/*     -> profile, accounts, CSV export
  |-- /api/categories    -> seeded category catalog
  |-- /api/transactions  -> ledger + budget notification side effects
  |-- /api/budgets       -> BudgetService
  |-- /api/goals         -> goals + contributions
  |-- /api/notifications -> NotificationService
  |-- /api/dashboard     -> composed home screen
  |-- /api/settings      -> preferences, currencies, conversion
  |-- /api/sync/*        -> offline push/pull
  |
  |-- CashmanDbContext (EF Core)
  |     InMemory in development; SQL Server when configured
  |
  +-- BaseApi infrastructure
        Identity, IdentityServer wiring (unused by the app),
        Result envelope, health checks, metrics, middlewares
```

### Request lifecycle

1. `Serilog` request logging records method, path, status and duration.
2. `ExceptionMiddleware` converts unhandled exceptions to a `Result` envelope with HTTP `500`.
3. `PerformanceMiddleware` and `LoggingMiddleware` add timing and redacted request logs.
4. HTTPS redirection runs (in local HTTP profiles there is no HTTPS port, so requests stay on HTTP).
5. Authentication validates the bearer JWT; authorization requires a signed-in user for every
   route except the four public auth routes and `GET /api/health`.
6. FastEndpoints binds and validates the request (FluentValidation).
7. The feature slice talks to `CashmanDbContext` and the domain services.
8. The response is written as `Result<T>` (except CSV export and health).

### Main domain entities

| Entity | Meaning | Key relationships |
| --- | --- | --- |
| `ApplicationUser` | ASP.NET Identity user (email/password). | One Cashman profile. |
| `CashmanUserProfile` | Display name, initials, home currency, language, appearance, quiet hours, sync stamp. | Belongs to one user; owns all Cashman data. |
| `Account` | Cash/card/auto-pay money account. | Optional reference on transactions. New users get Cash (default), Card and Auto-pay. |
| `Category` | Seeded expense/income category. | Referenced by transactions and budgets. |
| `Transaction` | Expense or income entry. | Belongs to one user, one category, optionally one account. |
| `Budget` | Monthly limit for one expense category. | One budget per category per user. |
| `Goal` | Savings target. | Has contribution history. |
| `GoalContribution` | Money added to a goal. | Belongs to one goal. |
| `Notification` | In-app notification. | Belongs to one user. |

All user-owned rows are scoped by the `sub` claim of the JWT. The client never sends a
`userId`; the server derives it from the token.

### Important server-side side effects

* Creating or updating an **expense** re-evaluates that category's budget and can create a
  `budget_warning` (>= 80%) or `budget_over` (>= 100%) notification.
* A goal contribution (or a goal update) can create a one-time `goal_reached` notification.
* Deleting an account removes transactions, budgets, goals, contributions, notifications,
  accounts, profile and the identity user.
* `POST /api/sync/push` re-evaluates budgets for applied expense items.

### Operations parts (not used by the Android app)

| Part | What it does |
| --- | --- |
| Serilog + Seq | Structured request/application logs. Seq UI is available at `http://localhost:5341` in the local stack. |
| Vector | Tails the API log volume and forwards CLEF events to Seq in Docker Compose. Vector API is on `http://localhost:8686`. |
| OpenTelemetry metrics | Prometheus text exposition at `GET /metrics`. |
| Docker Compose | Runs `cashman-api`, `seq` and `vector`; the API is exposed on `6100`. |
| `Dockerfile` | Builds the API on the .NET 10 SDK image and runs it on the ASP.NET 10 runtime image on port `8080`. |
| `builder.sh` | Developer/CI helper for `restore`, `build`, `test`, `publish`, `docker` and `all`. |
| `ci-cd.yml` | GitHub Actions pipeline: build -> test -> stage. Staging publishes a GHCR image only for pushes to `main`. |
| Dependabot toggle | `.github/workflows/dependabot-toggle.yml` enables/disables dependency update PRs by renaming the config. Updates are currently disabled. |
| Integration tests | Five end-to-end tests against the in-memory database cover the main user flows. |

The Android app should call only `/api/*` and, optionally, `/api/health`. Do not call the
BaseApi IdentityServer/OIDC routes (`/connect/*`), `/health-ui`, `/health/live`,
`/health/ready` or `/metrics` from the app; they exist for infrastructure and diagnostics.

---

## 3. Connecting from Android

### Base URLs

| Environment | Base URL | Notes |
| --- | --- | --- |
| Local `dotnet run --project src/Cashman.Api` | `http://localhost:6100/` | Development profile. |
| Local Docker Compose | `http://localhost:6100/` | Container port `8080` is mapped to `6100`. |
| Android emulator | `http://10.0.2.2:6100/` | `10.0.2.2` is the host machine from the emulator. |
| Physical Android device | `http://<your-PC-LAN-IP>:6100/` | Device and PC must be on the same network; allow the port through the firewall. |
| Production | `https://<your-api-host>/` | Use HTTPS; the repository does not ship a production host. |

Base URLs used by Retrofit **must end with `/`**.

Useful local URLs:

* Swagger UI: `http://localhost:6100/swagger`
* OpenAPI JSON: `http://localhost:6100/swagger/v1/swagger.json`
* Seq UI: `http://localhost:5341`
* Vector API: `http://localhost:8686`

### Cleartext HTTP in debug builds

Android 9+ blocks cleartext HTTP by default. For a local backend, add a debug-only
network security config (never enable this in release):

`app/src/debug/res/xml/network_security_config.xml`

```xml
<?xml version="1.0" encoding="utf-8"?>
<network-security-config>
    <domain-config cleartextTrafficPermitted="true">
        <domain includeSubdomains="true">10.0.2.2</domain>
        <domain includeSubdomains="true">192.168.1.50</domain>
    </domain-config>
</network-security-config>
```

`app/src/debug/AndroidManifest.xml`

```xml
<application
    android:networkSecurityConfig="@xml/network_security_config"
    tools:replace="android:networkSecurityConfig" />
```

### Wire format

* JSON only; request bodies require `Content-Type: application/json`.
* Property names are **camelCase**.
* Timestamps are UTC ISO-8601, for example `2026-11-19T08:30:00Z`.
* Currency amounts are JSON numbers. The ledger stores **IRR**; foreign entries also keep
  the entered currency, entered amount and IRR-per-unit rate.
* IDs are UUID strings.
* Responses use the `Result<T>` envelope (except the CSV export and health endpoint).

### Retrofit + Gson setup

Gson is a practical choice because it maps JSON numbers directly to `BigDecimal`, which
avoids precision loss for IRR amounts.

```kotlin
// build.gradle.kts (app)
implementation("com.squareup.retrofit2:retrofit:2.11.0")
implementation("com.squareup.retrofit2:converter-gson:2.11.0")
implementation("com.squareup.okhttp3:logging-interceptor:4.12.0")
```

```kotlin
data class ApiResult<T>(
    val isSuccess: Boolean,
    val message: String = "",
    val errors: List<String> = emptyList(),
    val data: T? = null
)
```

```kotlin
data class LoginRequest(
    val email: String,
    val password: String
)

data class AuthResponseDto(
    val token: String,
    val expiresAtUtc: String,
    val profile: ProfileDto
)

interface CashmanApi {
    @POST("api/auth/register")
    suspend fun register(@Body body: RegisterRequest): Response<ApiResult<AuthResponseDto>>

    @POST("api/auth/login")
    suspend fun login(@Body body: LoginRequest): Response<ApiResult<AuthResponseDto>>

    @GET("api/transactions")
    suspend fun transactions(
        @Query("year") year: Int? = null,
        @Query("month") month: Int? = null,
        @Query("kind") kind: String? = null,
        @Query("page") page: Int = 1,
        @Query("pageSize") pageSize: Int = 50,
        @Query("search") search: String? = null
    ): Response<ApiResult<TransactionListDto>>

    @GET("api/dashboard")
    suspend fun dashboard(
        @Query("year") year: Int? = null,
        @Query("month") month: Int? = null
    ): Response<ApiResult<DashboardDto>>
}
```

```kotlin
val gson = GsonBuilder()
    .setFieldNamingPolicy(FieldNamingPolicy.IDENTITY) // the API already uses camelCase
    .create()

val client = OkHttpClient.Builder()
    .addInterceptor(AuthInterceptor(tokenStore))
    .apply {
        if (BuildConfig.DEBUG) {
            addInterceptor(HttpLoggingInterceptor().setLevel(HttpLoggingInterceptor.Level.BASIC))
        }
    }
    .build()

val api = Retrofit.Builder()
    .baseUrl(BuildConfig.API_BASE_URL) // ends with "/"
    .client(client)
    .addConverterFactory(GsonConverterFactory.create(gson))
    .build()
    .create(CashmanApi::class.java)
```

Auth interceptor:

```kotlin
class AuthInterceptor(private val tokenStore: TokenStore) : Interceptor {
    override fun intercept(chain: Interceptor.Chain): Response {
        val token = tokenStore.token
        val request = if (token.isNullOrBlank()) {
            chain.request()
        } else {
            chain.request().newBuilder()
                .header("Authorization", "Bearer $token")
                .build()
        }
        return chain.proceed(request)
    }
}
```

Notes:

* Never log the `Authorization` header. Keep the HTTP logger at `BASIC` or `NONE` in release.
* Store the JWT in `EncryptedSharedPreferences` or encrypted DataStore, not in plain preferences.
* Keep per-flavor base URLs in `BuildConfig`, for example `local`, `staging`, `production`.

### Kotlin type mapping

| API type | Kotlin type | Notes |
| --- | --- | --- |
| `uuid` | `String` | Parse only when needed; keep the string for requests. |
| `date-time` | `String` | Declare as `String` and parse with `Instant.parse(value)`; this avoids Gson date-format surprises. |
| `number` | `BigDecimal` | Preferred for money. `Double` is acceptable for percentages only. |
| `integer` | `Int` or `Long` | Counts and day numbers fit in `Int`. |
| `boolean` | `Boolean` | |
| `string` | `String` | Nullable properties use `String?`. |
| `T[]` | `List<T>` | |
| `object` map | `Map<String, String>` | Only `CurrencyDto.names`. |

---

## 4. Authentication

### Flow

```text
Register or Login
      |
      v
POST /api/auth/register (201)  or  POST /api/auth/login (200)
      |
      v
Result<AuthResponseDto> { data: { token, expiresAtUtc, profile } }
      |
      v
Store token + profile; send Authorization: Bearer <token> on every other call
```

Every endpoint except these is protected:

* `POST /api/auth/register`
* `POST /api/auth/login`
* `POST /api/auth/forgot-password`
* `POST /api/auth/reset-password`
* `GET /api/health`

### Token details

| Item | Value |
| --- | --- |
| Type | JWT bearer token |
| Transport | `Authorization: Bearer <token>` |
| Signature | HMAC-SHA256 (`HS256`) |
| Claims | `sub` (user id), `email`, `name` |
| Default lifetime | 1,440 minutes (24 hours) |
| Refresh token | None. When the token expires, log in again. |
| Issuer / audience | `cashman-api` / `cashman-app` (validated server-side; the client does not need them) |

A password change does **not** revoke an already issued JWT; tokens are stateless and
remain valid until `expiresAtUtc`.

### Password policy

* At least 8 characters.
* At least one lowercase letter.
* At least one digit.
* Uppercase letters and special characters are not required.
* Email addresses are unique.

### Authentication errors

| Status | Meaning |
| --- | --- |
| `400` | Registration profile could not be created, validation failed, or password reset token/password is invalid. |
| `401` | Login credentials are wrong, or the bearer token is missing/expired/invalid. |
| `409` | Login succeeded but the identity has no Cashman profile. |
| `415` | A JSON body was expected but `Content-Type` was missing or not JSON. |

On `401`, delete the stored token, clear user-scoped caches, and navigate to login.
There is no logout endpoint; local logout means discarding the token.

---

## 5. Response envelope, validation and errors

### Success envelope

Every JSON endpoint (except `GET /api/profile/export` CSV and `GET /api/health` bare health payload) returns the same `Result<T>` envelope. On success the payload is in `data` and `error` is `null`; `meta` is always present.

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

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `isSuccess` | `boolean` | No | `true` on success, `false` on failure. |
| 2 | `message` | `string` | No | Human-readable (legacy mirror of `error.message` on failure; may be empty on success). |
| 3 | `errors` | `string[]` | No | Legacy mirror (empty on success). Prefer `error`. |
| 4 | `data` | `T` | Yes | Payload; `null` on failure. |
| 5 | `error` | `object` | Yes | `null` on success; structured error on failure (`code`, `category`, `message`, `retryable`, `fieldErrors`, `details`, `retryAfterSeconds`, `docsUrl`). |
| 6 | `meta` | `object` | No | Always present (`requestId`, `traceId`, `spanId`, `serverTime`, `apiVersion`). `X-Request-Id` matches `meta.requestId`. |

HTTP status still matters (`201` created, `200` success, `4xx/5xx` failures). Check both HTTP status and the envelope.

### Domain failure example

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

### Validation failure shape

Validation failures use the same envelope (`error.code = "validation.failed"`) with per-field issues in `error.fieldErrors` (use this for field highlighting; do not parse `message`). `message`/`errors[]` are legacy mirrors.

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

### Status codes

| Status | Body | When |
| --- | --- | --- |
| `200` | Envelope | Success (`isSuccess:true`, `error:null`, payload in `data`). |
| `201` | Envelope | Resource created. |
| `400` | Envelope | Validation/domain bad request (`validation.failed`, `request.invalid_month`, etc.). |
| `401` | Envelope | Missing/expired/invalid token (`auth.token_invalid`) or bad login (`auth.invalid_credentials`). |
| `404` | Envelope | Not found (`*.not_found` / `request.route_not_found`). |
| `409` | Envelope | Conflict (`budget.duplicate_category`, `auth.profile_missing`). |
| `415` | Envelope | Unsupported media type (`request.unsupported_media_type`). |
| `500` | Envelope | Unexpected server error (`server.internal`, retryable); correlate via `meta.requestId/traceId`. |
| `503` | Health payload | The health endpoint when a dependency is unhealthy. |

### Recommended Kotlin client handling

```kotlin
sealed interface ApiOutcome<out T> {
    data class Success<T>(val data: T, val meta: MetaDto?) : ApiOutcome<T>
    data class Failure(val status: Int, val code: String?, val message: String, val fieldErrors: List<FieldErrorDto> = emptyList()) : ApiOutcome<Nothing>
}

suspend fun <T> call(block: suspend () -> Response<ApiResult<T>>): ApiOutcome<T> {
    val response = block()
    val body = response.body()
    if (response.isSuccessful && body?.isSuccess == true && body.data != null) {
        return ApiOutcome.Success(body.data, body.meta)
    }
    val err = body?.error
    return ApiOutcome.Failure(
        status = response.code(),
        code = err?.code,
        message = err?.message ?: body?.message?.takeIf { it.isNotBlank() } ?: "Request failed",
        fieldErrors = err?.fieldErrors.orEmpty()
    )
}
```

- Branch on `error.code` (stable), not on `message`.
- Use `error.fieldErrors` for field highlighting (`field`, `code`, `message`).
- `meta.requestId`/`traceId` can be logged/shown for support. On `401` + `auth.token_invalid`, clear the token and re-authenticate.


## 6. Domain values the UI must handle

### Transaction kind

| Value | Meaning |
| --- | --- |
| `expense` | Money out; affects budgets and spending totals. |
| `income` | Money in; only the `salary` category is valid. |

### Budget status

| Value | Rule | Suggested UI |
| --- | --- | --- |
| `onTrack` | Percent used < 80 | Normal |
| `nearLimit` | Percent used >= 80 and < 100 | Warning |
| `over` | Percent used >= 100 | Error |

`statusLabel` is the display string: `On track`, `Near limit`, `Over budget`.

### Notification types and tones

| Type | Meaning |
| --- | --- |
| `welcome` | Created at registration. |
| `budget_warning` | A category reached 80% of its budget. |
| `budget_over` | A category reached 100% of its budget. |
| `goal_reached` | A goal reached its target. |

Notification `iconTone` is `ok` or `warn`. Category `tone` can also be `danger` or `info`.

### Languages, appearance and direction

| Concept | Values |
| --- | --- |
| Language | `en`, `fa`, `fr` |
| Text direction | `ltr` for `en`/`fr`, `rtl` for `fa` |
| Appearance | `system`, `light`, `dark` |
| Account kind | `cash`, `card`, `auto` |

### Currencies

These are static reference rates shipped with the API; they are not live market rates.

| Code | Decimals | Symbol | IRR per 1 unit | English name |
| --- | --- | --- | --- | --- |
| `IRR` | 0 | `IRR ` | 1 | Iranian Rial |
| `USD` | 2 | `$` | 1,042,000 | US Dollar |
| `EUR` | 2 | `€` | 1,128,000 | Euro |
| `AED` | 2 | `AED ` | 283,700 | UAE Dirham |
| `TRY` | 2 | `₺` | 30,200 | Turkish Lira |

The API also returns localized names for `en`, `fa` and `fr` in `CurrencyDto.names`.
`GET /api/rates` and `GET /api/settings/currencies` return the same catalog.

### Categories

These rows are seeded at startup. Use `slug` on transactions and `id` on budgets.

| Slug | Name | Kind | Icon key | Tone |
| --- | --- | --- | --- | --- |
| `groceries` | Groceries | `expense` | `cart` | `ok` |
| `dining` | Dining out | `expense` | `wallet` | `warn` |
| `transport` | Transport | `expense` | `car` | `ok` |
| `subscriptions` | Subscriptions | `expense` | `music` | `danger` |
| `bills` | Bills | `expense` | `receipt` | `warn` |
| `shopping` | Shopping | `expense` | `bag` | `warn` |
| `fun` | Fun | `expense` | `smile` | `info` |
| `housing` | Housing | `expense` | `home` | `info` |
| `other` | Other | `expense` | `wallet` | `info` |
| `salary` | Salary | `income` | `in` | `ok` |

`iconKey` and `tone` are client presentation tokens. Map them to local drawables/colors;
the server does not return image URLs. Goal `iconKey` is free-form (max 30 characters) and
defaults to `goal`.

### Month parameters

Endpoints that accept `year`/`month` default to the **current UTC month**. `month` must be
1–12. If your UI works in local time, compute the UTC month explicitly; around midnight on
the first/last day the local month and UTC month can differ.

---

## 7. Endpoint index

Auth column: **Public** = no token, **Bearer** = JWT required.

| # | Method | Route | Auth | Request | Success | Response data |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | POST | `/api/auth/register` | Public | `RegisterRequest` body | 201 | `AuthResponseDto` |
| 2 | POST | `/api/auth/login` | Public | `LoginRequest` body | 200 | `AuthResponseDto` |
| 3 | POST | `/api/auth/forgot-password` | Public | `ForgotPasswordRequest` body | 200 | `ForgotPasswordResponseDto` |
| 4 | POST | `/api/auth/reset-password` | Public | `ResetPasswordRequest` body | 200 | `bool` |
| 5 | POST | `/api/auth/change-password` | Bearer | `ChangePasswordRequest` body | 200 | `bool` |
| 6 | GET | `/api/auth/me` | Bearer | none | 200 | `ProfileDto` |
| 7 | PUT | `/api/auth/profile` | Bearer | `UpdateProfileRequest` body | 200 | `ProfileDto` |
| 8 | DELETE | `/api/auth/account` | Bearer | `DeleteAccountRequest` body | 200 | `bool` |
| 9 | GET | `/api/profile/stats` | Bearer | none | 200 | `ProfileStatsDto` |
| 10 | GET | `/api/profile/accounts` | Bearer | none | 200 | `AccountDto[]` |
| 11 | GET | `/api/profile/export` | Bearer | none | 200 | CSV file |
| 12 | GET | `/api/categories` | Bearer | `ListCategoriesRequest` query | 200 | `CategoryRefDto[]` |
| 13 | GET | `/api/transactions` | Bearer | `ListTransactionsRequest` query | 200 | `TransactionListDto` |
| 14 | GET | `/api/transactions/summary` | Bearer | `MonthRequest` query | 200 | `TransactionSummaryDto` |
| 15 | GET | `/api/transactions/insights/weekly` | Bearer | none | 200 | `WeeklyInsightDto` |
| 16 | POST | `/api/transactions` | Bearer | `SaveTransactionRequest` body | 201 | `TransactionDto` |
| 17 | PUT | `/api/transactions/{id}` | Bearer | `UpdateTransactionRequest` body + route | 200 | `TransactionDto` |
| 18 | DELETE | `/api/transactions/{id}` | Bearer | route `id` | 200 | `bool` |
| 19 | GET | `/api/budgets/overview` | Bearer | `BudgetOverviewRequest` query | 200 | `BudgetOverviewDto` |
| 20 | GET | `/api/budgets` | Bearer | none | 200 | `BudgetDto[]` |
| 21 | GET | `/api/budgets/categories` | Bearer | none | 200 | `CategoryRefDto[]` |
| 22 | POST | `/api/budgets` | Bearer | `SaveBudgetRequest` body | 201 | `BudgetDto` |
| 23 | PUT | `/api/budgets/{id}` | Bearer | `UpdateBudgetRequest` body + route | 200 | `BudgetDto` |
| 24 | DELETE | `/api/budgets/{id}` | Bearer | route `id` | 200 | `bool` |
| 25 | GET | `/api/goals` | Bearer | `ListGoalsRequest` query | 200 | `GoalDto[]` |
| 26 | POST | `/api/goals` | Bearer | `CreateGoalRequest` body | 201 | `GoalDto` |
| 27 | PUT | `/api/goals/{id}` | Bearer | `UpdateGoalRequest` body + route | 200 | `GoalDto` |
| 28 | DELETE | `/api/goals/{id}` | Bearer | route `id` | 200 | `bool` |
| 29 | POST | `/api/goals/{id}/contributions` | Bearer | `ContributeGoalRequest` body + route | 200 | `GoalDto` |
| 30 | GET | `/api/notifications` | Bearer | `ListNotificationsRequest` query | 200 | `NotificationListDto` |
| 31 | POST | `/api/notifications/{id}/read` | Bearer | route `id` | 200 | `NotificationReadDto` |
| 32 | POST | `/api/notifications/{id}/unread` | Bearer | route `id` | 200 | `NotificationReadDto` |
| 33 | POST | `/api/notifications/read-all` | Bearer | none | 200 | `integer` |
| 34 | GET | `/api/dashboard` | Bearer | `DashboardRequest` query | 200 | `DashboardDto` |
| 35 | GET | `/api/settings` | Bearer | none | 200 | `SettingsDto` |
| 36 | PUT | `/api/settings` | Bearer | `UpdateSettingsRequest` body | 200 | `SettingsDto` |
| 37 | GET | `/api/settings/currencies` | Bearer | none | 200 | `CurrencyDto[]` |
| 38 | GET | `/api/rates` | Bearer | none | 200 | `CurrencyDto[]` |
| 39 | GET | `/api/settings/locales` | Bearer | none | 200 | `LocaleDto[]` |
| 40 | POST | `/api/settings/convert` | Bearer | `ConvertCurrencyRequest` body | 200 | `ConversionDto` |
| 41 | POST | `/api/sync/push` | Bearer | `SyncPushRequest` body | 200 | `SyncPushResultDto` |
| 42 | GET | `/api/sync/pull` | Bearer | `SyncPullRequest` query | 200 | `SyncPullDto` |
| 43 | GET | `/api/health` | Public | none | 200 / 503 | `HealthCheckResponse` (no envelope) |

---

## 8. Endpoint reference

Conventions used below:

* “Request DTO” tables describe JSON properties. “Nullable = Yes” means the property may be
  `null` or omitted on input (unless the notes say the server treats omission as “no change”).
* Every JSON response is `Result<T>`; the table lists `T`. Full response DTO property tables
  are in [section 9](#9-response-dto-reference).
* Path parameters are shown separately; they are not part of the JSON body unless the body
  also repeats the same id (transaction, budget, goal, contribution updates).

### 8.1 Auth and profile

#### 1. POST `/api/auth/register`

Creates the identity user, the Cashman profile, three starter accounts (Cash default, Card,
Auto-pay, all at “Melli”) and a welcome notification.

* Auth: Public · Success: `201` · Response DTO: `AuthResponseDto`
* Errors: `400` (validation or password policy)

Request body — `RegisterRequest`:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `email` | `string` | No | Unique, valid email address. |
| 2 | `password` | `string` | No | Min 8 chars; at least one lowercase letter and one digit. |
| 3 | `displayName` | `string` | No | Max 120 chars; initials derived from it. |
| 4 | `homeCurrency` | `string` | Yes | `IRR`, `USD`, `EUR`, `AED` or `TRY`; defaults to `IRR`. |

Example:

```json
{
  "email": "sara@example.com",
  "password": "cashman2026",
  "displayName": "Sara Ahmadi",
  "homeCurrency": "IRR"
}
```

#### 2. POST `/api/auth/login`

Exchanges email/password for a JWT and the full profile.

* Auth: Public · Success: `200` · Response DTO: `AuthResponseDto`
* Errors: `401` (wrong credentials), `409` (identity without an Cashman profile)

Request body — `LoginRequest`:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `email` | `string` | No | Email used at registration. |
| 2 | `password` | `string` | No | Account password. |

Example response data:

```json
{
  "token": "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9...",
  "expiresAtUtc": "2026-11-20T08:30:00Z",
  "profile": {
    "id": "6f0f9d8e-6a4b-4f0f-9a8e-2f3f1f9c1a22",
    "displayName": "Sara Ahmadi",
    "firstName": "Sara",
    "email": "sara@example.com",
    "avatarInitials": "SA",
    "homeCurrency": "IRR",
    "secondaryDisplay": false,
    "language": "en",
    "appearance": "system",
    "quietHours": "22:00-07:00",
    "lastSyncedAt": null,
    "stats": { "transactions": 0, "budgets": 0, "goals": 0 }
  }
}
```

#### 3. POST `/api/auth/forgot-password`

Requests a reset token. Always returns the same message so accounts cannot be enumerated.
In Development, the token is also returned in `developmentToken`; in other environments the
API generates it but ships no email sender, so delivery must be wired separately.

* Auth: Public · Success: `200` · Response DTO: `ForgotPasswordResponseDto`

Request body — `ForgotPasswordRequest`:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `email` | `string` | No | Address that may have an account; the response never reveals whether it exists. |

#### 4. POST `/api/auth/reset-password`

Completes a password reset.

* Auth: Public · Success: `200` · Response data: `boolean` (`true`)
* Errors: `400` (invalid/expired token or password policy)

Request body — `ResetPasswordRequest`:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `email` | `string` | No | Email that requested the reset. |
| 2 | `token` | `string` | No | Reset token. |
| 3 | `newPassword` | `string` | No | Min 8 chars. |

#### 5. POST `/api/auth/change-password`

Changes the signed-in user's password.

* Auth: Bearer · Success: `200` · Response data: `boolean` (`true`)
* Errors: `400` (wrong current password or policy), `404` (user missing)

Request body — `ChangePasswordRequest`:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `currentPassword` | `string` | No | Existing password. |
| 2 | `newPassword` | `string` | No | Min 8 chars. |

#### 6. GET `/api/auth/me`

Current profile plus ledger counts.

* Auth: Bearer · Success: `200` · Response DTO: `ProfileDto` · Errors: `404`

No request body or parameters.

#### 7. PUT `/api/auth/profile`

Partially updates the profile. Only sent fields change; sending `displayName` also refreshes
the stored initials.

* Auth: Bearer · Success: `200` · Response DTO: `ProfileDto` · Errors: `400`, `404`

Request body — `UpdateProfileRequest`:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `displayName` | `string` | Yes | Max 120 chars. |
| 2 | `homeCurrency` | `string` | Yes | `IRR`, `USD`, `EUR`, `AED` or `TRY`. |
| 3 | `secondaryDisplay` | `boolean` | Yes | Show a secondary currency beside IRR amounts. |
| 4 | `language` | `string` | Yes | `en`, `fa` or `fr`. |
| 5 | `appearance` | `string` | Yes | `system`, `light` or `dark`. |
| 6 | `quietHours` | `string` | Yes | Window such as `22:00-07:00`. |

#### 8. DELETE `/api/auth/account`

Permanently deletes the account and every Cashman record.

* Auth: Bearer · Success: `200` · Response data: `boolean` (`true`)
* Errors: `400` (wrong confirmation/password), `404`

Request body — `DeleteAccountRequest`:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `confirm` | `string` | No | Must be the literal `DELETE` (case-insensitive). |
| 2 | `password` | `string` | Yes | When supplied, it is verified before deletion. |

#### 9. GET `/api/profile/stats`

Ledger counts for the profile and goals screens.

* Auth: Bearer · Success: `200` · Response DTO: `ProfileStatsDto`

No request body or parameters.

#### 10. GET `/api/profile/accounts`

Accounts for the expense form, default account first.

* Auth: Bearer · Success: `200` · Response data: `AccountDto[]`

No request body or parameters.

#### 11. GET `/api/profile/export`

Downloads every transaction as CSV.

* Auth: Bearer · Success: `200`
* Content type: `text/csv; charset=utf-8`
* `Content-Disposition: attachment; filename="cashman-transactions-yyyyMMdd.csv"`
* No `Result` envelope.

CSV columns: `Date, Kind, Category, Account, Note, AmountIrr, EnteredCurrency,
EnteredAmount, FxRate`. Values containing commas, quotes or newlines are quoted.

### 8.2 Categories

#### 12. GET `/api/categories`

Expense and income categories used by the ledger.

* Auth: Bearer · Success: `200` · Response data: `CategoryRefDto[]` · Errors: `400`

Request — `ListCategoriesRequest` (query):

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `kind` | `string` | Yes | `expense`, `income` or `all` (default). |

Use `slug` when posting transactions and `id` when creating budgets.

### 8.3 Transactions

#### 13. GET `/api/transactions`

Month ledger grouped by day, newest day first.

* Auth: Bearer · Success: `200` · Response DTO: `TransactionListDto` · Errors: `400`

Request — `ListTransactionsRequest` (query):

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `year` | `integer` | Yes | Defaults to the current UTC year. |
| 2 | `month` | `integer` | Yes | 1–12; defaults to the current UTC month. |
| 3 | `kind` | `string` | Yes | `all` (default), `expense` or `income`. |
| 4 | `page` | `integer` | No | 1-based; default `1`. |
| 5 | `pageSize` | `integer` | No | Default `50`; clamped to 1–100. |
| 6 | `search` | `string` | Yes | Case-insensitive match on note or category name. |

Day groups use labels such as `Today · 12 Nov`. `totalSpentIrr`, `totalIncomeIrr` and
`spentDeltaPercent` describe the whole month, not the current page. `totalPages` is `0`
when there are no matches.

#### 14. GET `/api/transactions/summary`

Month totals, previous-month delta, days left and the implied daily allowance
(`max(0, income - spent) / daysLeft`, rounded).

* Auth: Bearer · Success: `200` · Response DTO: `TransactionSummaryDto` · Errors: `400`

Request — `MonthRequest` (query):

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `year` | `integer` | Yes | Defaults to the current UTC year. |
| 2 | `month` | `integer` | Yes | 1–12; defaults to the current UTC month. |

#### 15. GET `/api/transactions/insights/weekly`

Spend per day for the current Monday-start week, with the delta versus the previous week.

* Auth: Bearer · Success: `200` · Response DTO: `WeeklyInsightDto`

No request body or parameters.

#### 16. POST `/api/transactions`

Records an expense or income. Expense saves re-evaluate the category budget and may raise a
near-limit or over-budget notification.

* Auth: Bearer · Success: `201` · Response DTO: `TransactionDto`
* Errors: `400` (validation, unknown/mismatched category), `404` (profile missing)

Request body — `SaveTransactionRequest`:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `kind` | `string` | No | `expense` (default) or `income`. |
| 2 | `amount` | `number` | No | In `currency`; must be > 0. |
| 3 | `currency` | `string` | Yes | Display currency; defaults to the profile home currency (`IRR` if unset). |
| 4 | `categorySlug` | `string` | Yes | From `GET /api/categories`; defaults to `other` (expense) or `salary` (income); must match `kind`; max 40 chars. |
| 5 | `accountId` | `uuid` | Yes | From `GET /api/profile/accounts`. |
| 6 | `note` | `string` | Yes | Max 80 chars. |
| 7 | `occurredAt` | `date-time` | Yes | Defaults to now (UTC). |
| 8 | `clientUpdatedAt` | `date-time` | Yes | Sync stamp; defaults to now (UTC). |

Example request:

```json
{
  "kind": "expense",
  "amount": 250000,
  "currency": "IRR",
  "categorySlug": "groceries",
  "accountId": "0d6a8e2e-6b1a-4f6e-9f7e-6d5c4b3a2f10",
  "note": "Weekly shop",
  "occurredAt": "2026-11-19T10:15:00Z"
}
```

Example response `data`:

```json
{
  "id": "9c1e5b7a-3f2d-4a6b-8c9d-1e2f3a4b5c6d",
  "kind": "expense",
  "amountIrr": 250000,
  "category": {
    "id": "11111111-0000-0000-0000-000000000001",
    "slug": "groceries",
    "name": "Groceries",
    "iconKey": "cart",
    "tone": "ok",
    "kind": "expense"
  },
  "account": {
    "id": "0d6a8e2e-6b1a-4f6e-9f7e-6d5c4b3a2f10",
    "name": "Cash",
    "institution": "Melli",
    "kind": "cash"
  },
  "note": "Weekly shop",
  "occurredAt": "2026-11-19T10:15:00Z",
  "enteredCurrency": "IRR",
  "enteredAmount": 250000,
  "fxRate": null
}
```

#### 17. PUT `/api/transactions/{id}`

Replaces every editable field and re-evaluates the budget for expenses.

* Auth: Bearer · Success: `200` · Response DTO: `TransactionDto`
* Errors: `400`, `404` (transaction does not belong to you)

Path parameter:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Transaction id; keep it equal to the body `id`. |

Request body — `UpdateTransactionRequest`:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Transaction id. |
| 2 | `kind` | `string` | No | `expense` (default) or `income`. |
| 3 | `amount` | `number` | No | In `currency`; must be > 0. |
| 4 | `currency` | `string` | Yes | Defaults to the profile home currency. |
| 5 | `categorySlug` | `string` | Yes | Defaults to `other`/`salary`; must match `kind`. |
| 6 | `accountId` | `uuid` | Yes | Account reference; send `null` to clear it. |
| 7 | `note` | `string` | Yes | Max 80 chars. |
| 8 | `occurredAt` | `date-time` | Yes | Defaults to the stored value. |
| 9 | `clientUpdatedAt` | `date-time` | Yes | Defaults to the server time. |

#### 18. DELETE `/api/transactions/{id}`

Deletes a transaction. Budget notifications already raised are kept.

* Auth: Bearer · Success: `200` · Response data: `boolean` (`true`) · Errors: `404`

Path parameter:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Transaction id. |

### 8.4 Budgets

#### 19. GET `/api/budgets/overview`

Budget usage, status and per-day allowance for a month.

* Auth: Bearer · Success: `200` · Response DTO: `BudgetOverviewDto` · Errors: `400`

Request — `BudgetOverviewRequest` (query):

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `year` | `integer` | Yes | Defaults to the current UTC year. |
| 2 | `month` | `integer` | Yes | 1–12; defaults to the current UTC month. |

#### 20. GET `/api/budgets`

Every budget with its category, oldest first.

* Auth: Bearer · Success: `200` · Response data: `BudgetDto[]`

No request body or parameters.

#### 21. GET `/api/budgets/categories`

Expense categories that can receive a budget, in wizard order.

* Auth: Bearer · Success: `200` · Response data: `CategoryRefDto[]`

No request body or parameters.

#### 22. POST `/api/budgets`

Creates a monthly budget for one expense category. One budget per category.

* Auth: Bearer · Success: `201` · Response DTO: `BudgetDto`
* Errors: `400` (income category or validation), `404` (unknown category), `409` (already budgeted)

Request body — `SaveBudgetRequest`:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `categoryId` | `uuid` | Yes | Expense category id. Send this or `categorySlug`. |
| 2 | `categorySlug` | `string` | Yes | Used when `categoryId` is omitted. |
| 3 | `monthlyLimitIrr` | `number` | No | Limit in IRR; must be > 0. |
| 4 | `rollover` | `boolean` | No | Carry unspent budget into the next month; default `false`. |

#### 23. PUT `/api/budgets/{id}`

Changes a budget limit or rollover flag.

* Auth: Bearer · Success: `200` · Response DTO: `BudgetDto` · Errors: `400`, `404`

Path parameter:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Budget id; keep it equal to the body `id`. |

Request body — `UpdateBudgetRequest`:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Budget id. |
| 2 | `monthlyLimitIrr` | `number` | No | Limit in IRR; must be > 0. |
| 3 | `rollover` | `boolean` | No | Carry unspent budget into the next month. |

#### 24. DELETE `/api/budgets/{id}`

Deletes a budget. Transactions are untouched.

* Auth: Bearer · Success: `200` · Response data: `boolean` (`true`) · Errors: `404`

Path parameter:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Budget id. |

### 8.5 Goals

#### 25. GET `/api/goals`

Savings goals with progress, active first, then soonest target date.

* Auth: Bearer · Success: `200` · Response data: `GoalDto[]`

Request — `ListGoalsRequest` (query):

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `includeArchived` | `boolean` | No | Default `false`; `true` also returns archived goals. |

#### 26. POST `/api/goals`

Creates a savings goal.

* Auth: Bearer · Success: `201` · Response DTO: `GoalDto` · Errors: `400`

Request body — `CreateGoalRequest`:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `name` | `string` | No | Max 80 chars. |
| 2 | `targetIrr` | `number` | No | Target in IRR; must be > 0. |
| 3 | `savedIrr` | `number` | Yes | Opening balance; also recorded as the first contribution; must be >= 0. |
| 4 | `targetDate` | `date-time` | Yes | Optional target date (UTC). |
| 5 | `iconKey` | `string` | Yes | Max 30 chars; defaults to `goal`. |

#### 27. PUT `/api/goals/{id}`

Renames, retargets, re-dates or archives a goal. Only the fields you send change.

* Auth: Bearer · Success: `200` · Response DTO: `GoalDto` · Errors: `400`, `404`

Path parameter:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Goal id; keep it equal to the body `id`. |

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

#### 28. DELETE `/api/goals/{id}`

Deletes a goal and its contribution history.

* Auth: Bearer · Success: `200` · Response data: `boolean` (`true`) · Errors: `404`

Path parameter:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Goal id. |

#### 29. POST `/api/goals/{id}/contributions`

Adds money to a goal. The amount is converted to IRR and added to `savedIrr`; the goal is
re-checked for the reached notification.

* Auth: Bearer · Success: `200` · Response DTO: `GoalDto` · Errors: `400`, `404`

Path parameter:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Goal id; keep it equal to the body `id`. |

Request body — `ContributeGoalRequest`:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Goal id. |
| 2 | `amount` | `number` | No | Amount in `currency`; must be > 0. |
| 3 | `currency` | `string` | Yes | Defaults to the profile home currency. |
| 4 | `occurredAt` | `date-time` | Yes | Defaults to now (UTC). |

### 8.6 Notifications

#### 30. GET `/api/notifications`

Notification center grouped into Today, Yesterday and Earlier, newest first. `unreadCount`
always counts every unread notification regardless of scope.

* Auth: Bearer · Success: `200` · Response DTO: `NotificationListDto` · Errors: `400`

Request — `ListNotificationsRequest` (query):

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `scope` | `string` | Yes | `all` (default) or `unread`. |

#### 31. POST `/api/notifications/{id}/read`

Marks one notification as read.

* Auth: Bearer · Success: `200` · Response DTO: `NotificationReadDto`
* Errors: `400` (invalid id), `404`

Path parameter:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Notification id. |

No request body.

#### 32. POST `/api/notifications/{id}/unread`

Marks one notification as unread again (the Undo action).

* Auth: Bearer · Success: `200` · Response DTO: `NotificationReadDto` · Errors: `400`, `404`

Path parameter:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `id` | `uuid` | No | Notification id. |

No request body.

#### 33. POST `/api/notifications/read-all`

Marks every notification as read.

* Auth: Bearer · Success: `200` · Response data: `integer` (how many changed)

No request body or parameters.

### 8.7 Dashboard

#### 34. GET `/api/dashboard`

Composes the whole home screen for a month.

* Auth: Bearer · Success: `200` · Response DTO: `DashboardDto` · Errors: `400`, `404`

Request — `DashboardRequest` (query):

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `year` | `integer` | Yes | Defaults to the current UTC year. |
| 2 | `month` | `integer` | Yes | 1–12; defaults to the current UTC month. |

`safeToSpend` is the smaller of the remaining budget and (income - spent), split per
remaining day. The payload includes `owner`, `month`, `safeToSpend`, `stats`, `budgets`,
the five latest `recentTransactions`, the `week` chart, `unreadNotifications` and `sync`.

### 8.8 Settings and currency

#### 35. GET `/api/settings`

Everything the settings screen needs: preferences, version, privacy path, rates timestamp,
currencies and locales.

* Auth: Bearer · Success: `200` · Response DTO: `SettingsDto` · Errors: `404`

No request body or parameters.

#### 36. PUT `/api/settings`

Partially updates settings. Only sent fields change; sending `displayName` refreshes initials.

* Auth: Bearer · Success: `200` · Response DTO: `SettingsDto` · Errors: `400`, `404`

Request body — `UpdateSettingsRequest`:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `displayName` | `string` | Yes | Max 120 chars. |
| 2 | `homeCurrency` | `string` | Yes | `IRR`, `USD`, `EUR`, `AED` or `TRY`. |
| 3 | `secondaryDisplay` | `boolean` | Yes | Show a secondary currency beside IRR amounts. |
| 4 | `language` | `string` | Yes | `en`, `fa` or `fr`. |
| 5 | `appearance` | `string` | Yes | `system`, `light` or `dark`. |
| 6 | `quietHours` | `string` | Yes | Max 20 chars, e.g. `22:00-07:00`. |

#### 37. GET `/api/settings/currencies`

Supported display currencies.

* Auth: Bearer · Success: `200` · Response data: `CurrencyDto[]`

No request body or parameters.

#### 38. GET `/api/rates`

Latest IRR reference rates (same catalog as `/api/settings/currencies`).

* Auth: Bearer · Success: `200` · Response data: `CurrencyDto[]`

No request body or parameters.

#### 39. GET `/api/settings/locales`

Languages and text direction (`fa` is `rtl`).

* Auth: Bearer · Success: `200` · Response data: `LocaleDto[]`

No request body or parameters.

#### 40. POST `/api/settings/convert`

Converts an amount between two supported currencies through the IRR reference rates.

* Auth: Bearer · Success: `200` · Response DTO: `ConversionDto` · Errors: `400`

Request body — `ConvertCurrencyRequest`:

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `from` | `string` | No | Source code; defaults to `IRR`. |
| 2 | `to` | `string` | No | Target code; defaults to `USD`. |
| 3 | `amount` | `number` | No | Amount in `from`; must be >= 0. |

### 8.9 Sync

#### 41. POST `/api/sync/push`

Flushes the offline outbox. Applies queued transactions with last-write-wins by
`clientUpdatedAt`; invalid items go to `skipped`.

* Auth: Bearer · Success: `200` · Response DTO: `SyncPushResultDto` · Errors: `404`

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

Rules:

* An existing row is skipped when its stored `clientUpdatedAt` is newer than the incoming one.
* Invalid kind, unknown/mismatched category or non-positive amount items are skipped.
* Applied expense items re-evaluate budgets.

Example request:

```json
{
  "items": [
    {
      "id": "4b1f2a3c-5d6e-4f70-8a91-b2c3d4e5f607",
      "kind": "expense",
      "amountIrr": 120000,
      "categorySlug": "transport",
      "occurredAt": "2026-11-19T07:10:00Z",
      "clientUpdatedAt": "2026-11-19T07:10:05Z"
    }
  ]
}
```

Example response `data`:

```json
{
  "applied": ["4b1f2a3c-5d6e-4f70-8a91-b2c3d4e5f607"],
  "skipped": [],
  "serverTime": "2026-11-19T07:11:00Z",
  "lastSyncedAt": "2026-11-19T07:11:00Z"
}
```

#### 42. GET `/api/sync/pull`

Fetches server changes since the last sync.

* Auth: Bearer · Success: `200` · Response DTO: `SyncPullDto` · Errors: `404`

Request — `SyncPullRequest` (query):

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `since` | `date-time` | Yes | ISO UTC timestamp. Transactions use `clientUpdatedAt >= since`; budgets/goals use last modification. Omit for a full pull. |

At most 500 transactions are returned. The call stamps `lastSyncedAt` on the profile.
For very large histories, reconcile older data through the paginated transaction list.

### 8.10 Health and infrastructure

#### 43. GET `/api/health`

Health checks for configured dependencies. Public, no envelope.

* Auth: Public · Success: `200` when healthy, `503` otherwise
* Response DTO: `HealthCheckResponse` (bare JSON, not wrapped)

No request body or parameters. With the in-memory configuration no dependency checks are
registered, so the response is:

```json
{ "status": "Healthy", "totalDuration": "00:00:00.0000308", "entries": [] }
```

Additional infrastructure routes (not needed by the app, useful for diagnostics):

| Route | Purpose |
| --- | --- |
| `GET /health/live` | Liveness probe. |
| `GET /health/ready` | Readiness probe over configured dependencies. |
| `GET /health-ui` | Health Checks UI dashboard. |
| `GET /metrics` | OpenTelemetry metrics in Prometheus text format. |

---

## 9. Response DTO reference

Properties use JSON camelCase names. `T[]` means a JSON array. “Nullable = Yes” means the
property can be `null` in the response.

### 9.1 Shared DTOs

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
| 1 | `code` | `string` | No | `IRR`, `USD`, `EUR`, `AED` or `TRY`. |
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
| 2 | `developmentToken` | `string` | Yes | Reset token; only populated in Development. |

### 9.2 Transaction DTOs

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
| 4 | `pageSize` | `integer` | No | Page size (1–100). |
| 5 | `totalCount` | `integer` | No | Matching transactions across all pages. |
| 6 | `totalPages` | `integer` | No | Ceiling of `totalCount / pageSize`; `0` when empty. |
| 7 | `totalSpentIrr` | `number` | No | Month expenses. |
| 8 | `totalIncomeIrr` | `number` | No | Month income. |
| 9 | `spentDeltaPercent` | `number` | Yes | Change vs previous month; `null` when previous spend is zero. |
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
| 9 | `daysLeft` | `integer` | No | Current month: remaining days including today (minimum 1). Past month: `0`. Future month: all days in the month. |
| 10 | `dailyAllowanceIrr` | `number` | No | `max(0, income - spent) / daysLeft`, rounded; `0` when `daysLeft` is `0`. |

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

### 9.3 Budget DTOs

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

### 9.4 Goal DTO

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

### 9.5 Notification DTOs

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

### 9.6 Dashboard DTOs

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
| 2 | `offlineFirst` | `boolean` | No | Always `true`. |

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

### 9.7 Settings DTOs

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
| 4 | `result` | `number` | No | Converted amount, rounded to target decimals. |
| 5 | `rate` | `number` | No | Effective `from -> to` rate (six decimals). |
| 6 | `updatedAt` | `date-time` | No | Rates timestamp. |

### 9.8 Sync DTOs

#### SyncPushResultDto

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `applied` | `uuid[]` | No | Ids inserted or updated. |
| 2 | `skipped` | `uuid[]` | No | Ids ignored (stale, invalid or newer on the server). |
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

### 9.9 Health DTOs

#### HealthCheckResponse

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `status` | `string` | No | `Healthy`, `Degraded` or `Unhealthy`. |
| 2 | `totalDuration` | `string` | No | TimeSpan as `hh:mm:ss.fffffff`. |
| 3 | `entries` | `HealthCheckEntryResponse[]` | No | One entry per registered check. |

#### HealthCheckEntryResponse

| No. | Property | Type | Nullable | Notes |
| --- | --- | --- | --- | --- |
| 1 | `component` | `string` | No | Check name. |
| 2 | `status` | `string` | No | Health status of the check. |
| 3 | `description` | `string` | Yes | Optional description. |
| 4 | `duration` | `string` | No | TimeSpan as `hh:mm:ss.fffffff`. |

---

## 10. Android integration recipes

### 10.1 Suggested screen-to-endpoint mapping

| Screen | Calls |
| --- | --- |
| Splash | Read stored token; if present call `GET /api/auth/me`; otherwise show login. |
| Login / Register | `POST /api/auth/login` or `POST /api/auth/register`; store token/profile. |
| Home | `GET /api/dashboard`. |
| Ledger | `GET /api/transactions`, `GET /api/transactions/summary`, `GET /api/transactions/insights/weekly`. |
| Add/Edit transaction | `GET /api/categories`, `GET /api/profile/accounts`, `POST /api/transactions` or `PUT /api/transactions/{id}`. |
| Budgets | `GET /api/budgets/overview`, `GET /api/budgets`, `GET /api/budgets/categories`. |
| Goals | `GET /api/goals`, `POST /api/goals`, `POST /api/goals/{id}/contributions`. |
| Notifications | `GET /api/notifications`, read/unread/read-all actions. |
| Settings | `GET /api/settings`, `PUT /api/settings`, `GET /api/settings/currencies`, `GET /api/settings/locales`, `POST /api/settings/convert`. |
| Profile | `GET /api/auth/me`, `GET /api/profile/stats`, `GET /api/profile/accounts`, `GET /api/profile/export`. |

### 10.2 Token storage and expiry

```kotlin
interface TokenStore {
    var token: String?
    var expiresAtUtc: String?
    fun clear()
}
```

* Save `token`, `expiresAtUtc` and the `profile` after login/register.
* Before a call, if `Instant.now().isAfter(Instant.parse(expiresAtUtc))`, clear the token and
  show login rather than sending a known-expired request.
* On `401`, clear the token and user-scoped caches. Do not retry in a loop.
* Tokens are stateless; there is no refresh or logout endpoint.

### 10.3 Money handling

* All `*Irr` values are the source of truth. IRR is rounded to whole rial by the server.
* Use `BigDecimal` when parsing JSON; use `Long` only when you are certain the value has no
  fractional part and fits in 64 bits. Never use `Float`.
* For display, use `CurrencyDto.decimals` and `CurrencyDto.symbol` from
  `GET /api/settings/currencies`, or the user's home currency.
* `enteredAmount` and `fxRate` preserve the foreign-currency entry; `fxRate` is `null` for
  IRR entries.
* `GET /api/settings/convert` is convenient for UI previews; the server still stores the
  final IRR amount on transactions.

### 10.4 Dates and months

* Declare timestamps as `String` in Kotlin and parse with `Instant.parse(value)`.
* Send `occurredAt`/`clientUpdatedAt` as ISO UTC with `Z`.
* Month endpoints interpret `year`/`month` in UTC. For a month picker, derive the UTC
  `YearMonth`; avoid sending local wall-clock months around boundaries.
* `TransactionDayGroupDto.date` and `WeekDayDto.date` are `yyyy-MM-dd` strings; parse with
  `LocalDate.parse`.
* `relativeTime` and day/notification group labels are already localized in English by the
  server. If the app supports `fa`/`fr`, prefer formatting from `occurredAt` locally and use
  the server strings only as fallbacks.

### 10.5 Icons and tones

Map `iconKey` values to local vector drawables:

| Icon key | Suggested local asset |
| --- | --- |
| `cart` | groceries |
| `wallet` | dining / other |
| `car` | transport |
| `music` | subscriptions |
| `receipt` | bills |
| `bag` | shopping |
| `smile` | fun |
| `home` | housing |
| `in` | salary/income |
| `goal` | goals (default) |

Map `tone`/`iconTone` to theme colors: `ok` (green), `warn` (amber), `danger` (red),
`info` (blue).

### 10.6 Pagination

`GET /api/transactions` pages individual transactions, not day groups. A page can contain
several day groups. Use `totalCount`/`totalPages` for endless scrolling, and show the
month-level totals from the same response rather than summing the current page.

### 10.7 RTL and Persian

* `LocaleDto.direction` is `rtl` for `fa`.
* In Compose, set `LayoutDirection.Rtl` when the selected language is `fa`, or rely on the
  locale configuration.
* Persian digits are a presentation choice; the API always returns Latin digits and
  decimal points.

### 10.8 ProGuard/R8

Keep Gson model classes and fields:

```proguard
-keep class com.example.cashman.api.** { *; }
-keepattributes Signature
-keepattributes *Annotation*
```

### 10.9 Security checklist

* HTTPS only in release builds.
* No cleartext network security config in release.
* Store tokens encrypted; never log headers or bodies containing tokens/passwords.
* Clear the token on logout, `401`, account deletion and password change.
* Do not cache another user's data after logout.

---

## 11. Offline-first sync

The API exposes an outbox-style sync pair designed for a local database such as Room.

### Push

1. When the user creates a transaction offline, generate a UUID locally and store it with
   the transaction, plus a `clientUpdatedAt` UTC timestamp.
2. Queue the item in an outbox table.
3. When online, send batches to `POST /api/sync/push`:

```json
{
  "items": [
    {
      "id": "4b1f2a3c-5d6e-4f70-8a91-b2c3d4e5f607",
      "kind": "expense",
      "amountIrr": 120000,
      "categorySlug": "transport",
      "accountId": null,
      "note": "Taxi",
      "occurredAt": "2026-11-19T07:10:00Z",
      "clientUpdatedAt": "2026-11-19T07:10:05Z",
      "enteredCurrency": "IRR",
      "enteredAmount": 120000,
      "fxRate": null
    }
  ]
}
```

4. Inspect the response:
   * `applied` — mark those local rows as synced.
   * `skipped` — the server rejected or has a newer version. Pull the server state and
     reconcile; do not retry blindly.
5. Refresh the dashboard, budgets and notifications because expense items can create
   budget notifications.

### Pull

1. Store `lastSyncedAt` from the last push/pull response.
2. Call `GET /api/sync/pull?since=<lastSyncedAt>` (omit `since` for a full pull).
3. Upsert returned `transactions`, `budgets`, `goals` and `settings`.
4. Save the new `lastSyncedAt`.
5. At most 500 transactions are returned per pull. For very large histories, reconcile
   older records through `GET /api/transactions` paging.

### Conflict rules

* The server uses last-write-wins on `clientUpdatedAt` for transactions.
* An incoming item with an older `clientUpdatedAt` than the stored row is `skipped`.
* Invalid kind/category combinations and non-positive amounts are `skipped`.
* Each local edit must advance `clientUpdatedAt`; otherwise the server may treat it as stale.

### Deletions

* `POST /api/sync/push` only upserts transactions; it does not carry deletes.
* Delete while online with `DELETE /api/transactions/{id}`.
* If you support offline deletes, keep a local tombstone and apply it when connectivity
  returns, then refresh with pull.

---

## 12. Development database and server behavior

* The default connection string is `InMemory` (`CashmanDb`). Restarting the API erases users,
  transactions, budgets, goals and notifications. Categories are re-seeded on startup.
* Registration seeds three accounts and one welcome notification per user.
* Local development uses the signing key from `appsettings.json`; it is development-only and
  must be replaced before deployment.
* Production configuration (`appsettings.Production.json`) switches to SQL Server, Redis and
  MongoDB through `ConnectionStrings`; Android clients see no difference.
* Rates are static reference rates compiled into the service; `ratesUpdatedAt` reflects
  process startup, not a live feed.
* The API logs request metadata with Serilog. At `Debug` level, JSON request bodies up to
  8 KB are also logged, with credential-like fields such as `password` and `token` redacted.

---

## 13. Troubleshooting

| Symptom | Cause / fix |
| --- | --- |
| `Connection refused` on emulator | Use `http://10.0.2.2:6100/`, not `localhost`. The emulator's `localhost` is the emulator itself. |
| `CLEARTEXT communication not permitted` | Add the debug-only network security config from section 3. |
| `415 Unsupported Media Type` | Send `Content-Type: application/json` with every body. |
| `401` immediately after login | Token not attached, malformed `Authorization` header, or clock skew. Use exactly `Bearer <token>`. |
| `401` after some time | The JWT expired (default 24 h). Log in again; there is no refresh token. |
| `isSuccess=false` with `data=null` | Read `errors`; HTTP status is also meaningful. |
| `400` with `errors` as an object | This is the FluentValidation shape (`field -> string[]`), not the envelope. |
| Empty ledger after API restart | The development database is in-memory and resets. Re-register or configure SQL Server. |
| Month looks shifted | Month filters are UTC-based; convert the selected local month to UTC. |
| Amount overflows an `Int` | IRR amounts can be large. Use `Long`/`BigDecimal`. |
| Persian text renders LTR | Apply `rtl` layout direction for `fa`; use `LocaleDto.direction`. |
| Swagger unavailable | Swagger is enabled only in Development. Use `dotnet run` or the Compose stack. |
| Health returns `503` | A configured dependency (SQL/Redis/Mongo) is unhealthy; inspect `entries`. With InMemory it should be healthy. |

---

## 14. Repository layout

```text
cashman-api/
  CashmanApi.sln
  builder.sh                     restore/build/test/publish/docker commands
  docker-compose.yml             API + Seq + Vector (API on port 6100)
  README.md                      backend and operations documentation
  aria-readme.md                 this Android integration guide
  .github/
    workflows/ci-cd.yml          build -> test -> staging pipeline
    workflows/dependabot-toggle.yml  enable/disable Dependabot from the Actions UI
    dependabot.yml.disabled      dependency update policy (currently disabled)
  monitoring/
    vector.toml                  file -> CLEF -> Seq pipeline (Docker)
    vector.local.toml            same pipeline for a native Vector run
  src/
    BaseApi/                     vendored base backend
      Domain/                    Result, entities, interfaces, exceptions
      Extensions/                DI, health, metrics, service registration
      Features/                  base health/dashboard endpoints
      Infrastructure/            EF/Mongo/Redis persistence, middlewares
    Cashman.Api/                    the product microservice
      Contracts/                 response DTO records and sync request items
      Domain/                    entities and system category ids
      Features/                  auth, profile, categories, transactions,
                                 budgets, goals, notifications, dashboard,
                                 settings, sync
      Infrastructure/            DbContext, seeder, mapping, JWT, services,
                                 Swagger, logging
  tests/
    Cashman.Api.Tests/              integration tests and test host factory
```

For backend details (Docker stack, Seq/Vector, CI/CD, staging secrets), see
[`README.md`](README.md).
