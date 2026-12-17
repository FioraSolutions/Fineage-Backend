# SEC-13: Unverified security surfaces audit (#1318)

Status: audit on `origin/dev` @ **`0b6ff987934311ce6582c192ab315a1a1b249946`** (2026-12-17).  
Parent architecture: [#1304](https://github.com/FioraSolutions/Fineage-Backend/issues/1304).  
Scope: evidence-based review of password/email change flows, login identifier normalization, HTTP CSRF/CORS/proxy/error surfaces, and secret leakage via logs, `SecurityEventLog`, exceptions, and metrics. No production code changes in this PR except behavioral regression tests.

## Method

- Static review of Login TCP/HTTP, account store normalization, Kestrel landing security (`LoginHttpHost`, `LoginHttpSecuritySettings`), and the SEC-11 logging pipeline (`SecurityEventLog`, `FineageLogging`, `SecurityEventRedaction`).
- Cross-check against existing behavioral tests (`LoginHttpSecurityTests`, `SecurityEventLogTests`, `FineageLoggingTests`).
- Open PR overlap avoided: no edits to SEC-6 (`AuthAttemptLimiter`, login throttling) or SEC-4 (session lease) implementation files.

## Surface summaries

### 1. Password reset and email/password change

There is **no** player-facing password reset, forgot-password, change-password, or change-email API or CLI command. Account credentials are set only at registration (`LoginService.Register`, `LoginService.RegisterLanding`) and verified at login (`LoginService.Login`). Password hashes are updated only through the registration upsert path in `NormalizedStoreWriter` (no dedicated rotation API).

Separate from game accounts, **agent integration credentials** (`agent_credentials` migration, `AgentIdentityService`) support issue/authenticate/revoke of hashed agent secrets; that lifecycle is not wired to player passwords.

**Follow-up:** When password reset or email change is added, it must use the same canonical identifier rules as login, rate limits as SEC-6, uniform error responses as SEC-10, and must never log secrets (SEC-11).

### 2. Login / account identifier normalization

| Channel | Rules (code) | Storage |
|--------|----------------|---------|
| HTTP landing | `LandingAuth`: trim + `ToLowerInvariant`; username `^[a-z][a-z0-9_]{2,23}$`; email optional, lowercase | `TryAddAccount` stores canonical username; email `lower()` unique index |
| TCP / CLI | `NameRules.IsAccountName`: trim outer whitespace; ASCII alnum 3–16; passwords 4–64, reject control chars | `account.Trim()` on insert; lookup case-insensitive |
| Wire (TCP Auth) | `NetCodec.DecodeAuth`: UTF-8 strings up to 65535 bytes, no server-side trim before `LoginService` | — |
| Punishment / handoff | `AccountLoginNames.TryNormalizeWire`: trim only; equality `OrdinalIgnoreCase` | — |

There is **no** `NormalizationForm.NFKC` (or any Unicode compatibility normalization) anywhere in auth paths. HTTP **usernames** are restricted to ASCII `[a-z0-9_]`; **email** validation allows non-ASCII in the local part before a case fold only. Email has a DB `UNIQUE (lower(email))` index; `accounts.name` primary key is **case-sensitive** text while all documented lookups use `lower(name)` or `OrdinalIgnoreCase`.

### 3. HTTP API (CSRF, CORS, cookies, proxies, errors)

Mutating landing routes (`POST /api/auth/register`, `POST /api/auth/login`, and their `OPTIONS` preflights) are tagged with `LandingMutatingAuthEndpoint` and gated by an **Origin allowlist** (`LoginHttpSecuritySettings`, `MutatingAuthOriginMiddleware`). This is a cookieless JSON API: there are no session cookies and no antiforgery tokens; cross-site POST protection is Origin-based.

Boot is **fail-closed**: Kestrel requires either TLS certificate paths or trusted reverse-proxy CIDRs (`LoginHttpSecuritySettings` constructor). `ForwardedHeaders` (`X-Forwarded-For`, `X-Forwarded-Proto`) apply only when trusted networks are configured.

Read-only routes (`/api/status`, `/health/live`, `/health/ready`) are not Origin-gated. Registration conflicts map `username_taken` / `email_taken` to a single `registration_rejected` response.

### 4. Secrets in logs, security events, exceptions, metrics

Security observability goes through `SecurityEventLog.Write` → `FineageLogging` with secret field names dropped (`SecurityEventRedaction`) and `password=` / `token=` substrings scrubbed in string values (`FineageLogging.Scrub`). Client IPs in security events are HMAC-hashed (`SecurityClientIpHasher`); missing `FINEAGE_SECURITY_LOG_IP_KEY` fails closed at first use.

General login/zone handler exceptions are logged as `handler_error … {ex}` with scrub applied only to assignment-shaped substrings, not to arbitrary exception messages. Dev/acceptance tooling prints handoff tokens to stdout (`LoginAcceptance.WriteHandoff`).

Protocol telemetry (`NetTelemetry`) does not label metrics with passwords or tokens (grep clean on `src/Fineage.Protocol/Telemetry`).

## Findings table

| ID | Severity | Surface | Location (`dev` @ `0b6ff987`) | Finding | Recommended fix / follow-up |
|----|----------|---------|----------------------------------|---------|-----------------------------|
| SEC13-AUTH-01 | P2 | Password / email change | *(no implementation)* | No reset or credential update flow for game accounts; only register + login. | **Card:** “Account credential change API” — design with SEC-6 limits, SEC-8 password policy, SEC-10 uniform errors, SEC-11 logging rules before shipping. |
| SEC13-NORM-01 | P1 | HTTP email | `src/Fineage.Login/LandingAuth.cs:40-49` | Email is trim + `ToLowerInvariant` only; **no NFKC**. Pattern allows non-ASCII in the local part, so confusable addresses (e.g. Cyrillic homoglyphs) can differ from ASCII forms at `lower(email)` index time. | **Card:** “Canonical login identifier (NFKC + allowed charset)” — NFKC before `lower()` for email; single normalizer for HTTP, TCP, rate limits (SEC-6), and DB. |
| SEC13-NORM-01b | P2 | HTTP username | `LandingAuth.cs:17-18`, `23-32` | Usernames are ASCII-only via regex; Cyrillic lookalikes are rejected (`invalid_username`). NFKC still absent if policy widens beyond ASCII. | Fold into same canonicalizer card; keep ASCII policy explicit in docs. |
| SEC13-NORM-02 | P1 | Cross-channel identity | `LandingAuth.cs:17-18` vs `src/Fineage.Accounts/HumanClasses.cs:40-42` | Landing allows 3–24 `[a-z0-9_]`; TCP allows 3–16 ASCII alnum. Same human may register different names per channel. | **Card:** “Unify account naming policy” — one validator used by TCP and HTTP; align with Mobius / Interlude client limits. |
| SEC13-NORM-03 | P2 | Security event account field | `src/Fineage.Login/LoginHttpHost.cs:372-373`, `378-396` | HTTP auth failures log `username ?? email` from the request body, not always the canonical id from `LandingAuth` (login path validates inside `LoginLanding`, but logging uses raw field). | Use canonical identifier in `LogLandingAuth` after validation; extend test in `Sec13SurfaceAuditTests`. |
| SEC13-NORM-04 | P2 | TCP Auth wire | `src/Fineage.Net.Contract/Codec/NetCodec.Session.cs:72-83`, `LoginService.cs:141-154` | Wire account/password decoded with no trim before `Login`; store lookup trims. Leading/trailing spaces on TCP can succeed while polluting rate-limit keys until trim (SEC-6 will own unified keys). | Single `NormalizeLoginIdentifier` at Auth ingress (TCP + HTTP); covered by SEC-6 card. |
| SEC13-NORM-05 | P2 | Postgres vs C# | `src/Fineage.Accounts/Persistence/Migrations/001_store_snapshot.sql:17-27`, `NormalizedStoreReader.cs:24-29` | `accounts.name` PK is case-sensitive; reads use `lower(name)`. App store prevents duplicates today; raw SQL bypass could insert `Alice` and `alice`. | **SEC-12 / store:** case-insensitive unique index on `lower(name)` or store only canonical form. |
| SEC13-NORM-06 | P2 | Wire string size | `src/Fineage.Net.Contract/Codec/NetCodec.cs:270-277` | Auth password/account strings may be up to 65535 UTF-8 bytes on the wire before `NameRules` / `IsPassword` reject. | Pre-auth byte budget (SEC-5) + reject oversize strings at decode (SEC-9). |
| SEC13-NORM-OK-01 | — | Email | `001_store_snapshot.sql:25-27`, `MemoryAccountStore.Queries.cs:321-328` | Email uniqueness and lookup are case-insensitive; canonical lowercase on write. | Verified safe. |
| SEC13-NORM-OK-02 | — | Character names | `001_store_snapshot.sql:41` | `UNIQUE (lower(name))` on characters. | Verified safe. |
| SEC13-HTTP-01 | P2 | Browser headers | `src/Fineage.Login/LoginHttpHost.cs:133-141` | Only `Cache-Control: no-store` on all responses; no HSTS, CSP, `X-Frame-Options`, or `X-Content-Type-Options` on landing HTTP. | **SEC-10:** add HSTS when TLS terminates on Login; minimal CSP for static landing if served from same host. |
| SEC13-HTTP-02 | P2 | CSRF model | `LoginHttpHost.cs:271-307` | Protection is Origin allowlist only; no `SameSite` cookies (none used). Adequate for current cookieless JSON API; breaks if cookie sessions are added later. | Document invariant in SEC-10; require antiforgery or SameSite if cookies introduced. |
| SEC13-HTTP-OK-01 | — | CSRF / CORS | `LoginHttpHost.cs:271-315`, `LoginMutatingAuthEndpoint` metadata | Mutating auth requires allowed `Origin`; CORS reflects allowed origin; disallowed → 403 `origin_not_allowed`. | Verified safe (see `LoginHttpSecurityTests`). |
| SEC13-HTTP-OK-02 | — | Boot fail-closed | `LoginHttpSecuritySettings.cs:41-46` | No TLS and no trusted proxies → constructor throws; Login HTTP does not listen. | Verified safe. |
| SEC13-HTTP-OK-03 | — | Enumeration | `LoginHttpHost.cs:455-460`, `LoginService.cs:153-154` | Registration conflicts → `registration_rejected`; login failures → `invalid_credentials` (HTTP 401). | Verified safe (`LoginHttpSecurityTests`). |
| SEC13-HTTP-OK-04 | — | Body limits | `LoginHttpHost.cs:83`, `412-435`, `511-547` | Kestrel max body + streamed cap 8 KiB (`LoginHttpRegistrationLimits`); chunked >8 KiB → 413. | Verified safe (`LoginHttpSecurityTests`). |
| SEC13-HTTP-OK-05 | — | Proxies | `LoginHttpHost.cs:95-104`, `127-128` | `ForwardedHeaders` only when trusted CIDRs configured; `ForwardLimit` enforced. | Verified safe (`LoginHttpSecurityTests`). |
| SEC13-LOG-01 | P1 | Dev / CI stdout | `src/Fineage.Login/LoginAcceptance.cs:55-57` | Handoff **tokens** written verbatim to stdout (`HANDOFF … token=…`, `ZONE_AUTH … password=…`). | Restrict to explicit debug flag or redact in non-interactive runs; never in production logs. |
| SEC13-LOG-02 | P2 | Handler exceptions | `src/Fineage.Login/Net/NetLoginServer.Handle.cs:79-85`; `src/Fineage.Zone/Net/NetZoneServer.Handle.cs` (same pattern) | Full `{ex}` in log message; scrub only matches `password=`/`token=` assignments, not secrets in arbitrary exception text. | Log exception **type** + scrubbed message; avoid serializing full exception.ToString() in production categories. |
| SEC13-LOG-03 | P2 | TCP user enumeration | `NetLoginServer.Handle.cs:140-148` | Failed auth `AuthResultMsg` sets `Account` to submitted `auth.Account`, leaking whether a username shape exists vs generic failure. | Return empty account on failure or canonical account only on success (behavioral test). |
| SEC13-LOG-04 | P2 | Dev connection string | `AccountStoreFactory.cs:10-11`, `43-60` | Default Postgres URL embeds a well-known dev password in source; errors strip `Password=` from `Describe()` only. | **SEC-1:** remove default password from source; fail if `FINEAGE_DATABASE_URL` unset outside tests. |
| SEC13-LOG-OK-01 | — | SecurityEventLog | `SecurityEventLog.cs:16-24`, `SecurityEvent.cs:98-118` | No password/token/body fields on event model; secret keys dropped. | Verified safe (`SecurityEventLogTests`). |
| SEC13-LOG-OK-02 | — | FineageLogging | `FineageLogging.cs:18-21`, `64-66`, `136-137`, `217-219` | Secret field names omitted; string values scrubbed for assignment patterns. | Verified safe (`FineageLoggingTests`, `SecurityEventLogTests`). |
| SEC13-LOG-OK-03 | — | IP privacy | `SecurityClientIpHasher.cs:9-61`, `SecurityEventLogTests` | Raw client IP not on security log lines. | Verified safe. |
| SEC13-LOG-OK-04 | — | DB errors | `AccountStoreFactory.cs:35-38` | Startup failures use `Describe(url)` without password segment. | Verified safe. |
| SEC13-LOG-OK-05 | — | Metrics | `src/Fineage.Protocol/Telemetry/*` | No secret-bearing metric labels found. | Verified safe (static review). |

## Mapping to architecture cards

| Finding cluster | Primary card |
|-----------------|--------------|
| NFKC, unified naming, wire trim | SEC-13 implementation follow-up + SEC-6 (rate-limit keys) |
| HTTP headers, CSRF if cookies added | SEC-10 |
| Handler logging, AuthResult enumeration, acceptance stdout | SEC-11 + SEC-13 fix-up PR |
| Wire oversized auth strings | SEC-5 / SEC-9 |
| Credential change feature | New feature card (depends SEC-6, SEC-8, SEC-10, SEC-11) |
| Default Postgres URL password | SEC-1 |

## Regression tests added (this PR)

`tests/Fineage.Login.Tests/Sec13SurfaceAuditTests.cs` locks:

- Landing ASCII username gate and Unicode email local-part behavior (SEC13-NORM-01 / 01b).
- TCP login accepts outer-trimmed account names consistent with store lookup (SEC13-NORM-04).
- HTTP login path canonicalizes before credential check.
- `handler_error`-style log lines scrub `password=` assignments (SEC13-LOG-02 partial contract).

Existing tests retained as evidence: `LoginHttpSecurityTests`, `SecurityEventLogTests`, `FineageLoggingTests`.