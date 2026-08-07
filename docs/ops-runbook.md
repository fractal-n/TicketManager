# Ops Runbook

Running the stack, reading the logs, diagnosing failures, and gathering evidence. For the rules you follow *while writing* logging code, see [coding-standards.md](coding-standards.md).

## Two readers, three sinks

| Sink | Reader | Why it exists |
|---|---|---|
| **Console, structured JSON** | an agent | Greppable and filterable via `docker compose logs`. The only channel an automated fix loop can read. |
| **OTLP → Aspire dashboard** | a human | Traces, spans, metrics, a timeline. Rich, but a browser UI with no query API — effectively invisible to an agent. |
| **Rolling file, `logs/api-.log`** | both | `docker compose logs` history dies with the container. A file survives recreation, gives a stable artifact to grep across restarts, and is where `validation.md` evidence is pulled from. Gitignored. |

**The console sink is not redundant with OTLP.** Remove it and an agent goes blind; remove OTLP and a human loses the timeline. If either looks like duplication to tidy away, this table is why it isn't.

It is also why `ElapsedMs` sits on log lines rather than being left to spans: it puts timing in the one channel an agent can read.

## The diagnostic loop

The order matters. Each step narrows the next.

```powershell
# 1. Is it even up? What exit code?
docker compose ps

# 2. Errors only, recent window
docker compose logs api --since 5m | Select-String '"Level":"Error"'

# 3. Failing request? The response body names the log line.
curl -s -H "Authorization: Bearer $token" http://localhost:8080/api/v1/issues/TM-1
#    → ProblemDetails carries traceId

# 4. Everything that happened during that one request
docker compose logs api --since 10m | Select-String '<traceId>'

# 5. Query problem? Turn on SQL, re-run just that request.
#    (compose env override — no rebuild)
$env:Logging__EfSql = "true"; docker compose up -d api
```

Step 3→4 is what makes this self-service: the correlation id in the error response names the log line, so you go from a failed request to its cause in one filter rather than by guessing. That only works because **every `ProblemDetails` response carries the `TraceId`**.

It also only works because the two values are the *same* value. `ProblemDetails` is stamped from `Activity.Current?.TraceId`, the bare 32-hex id — **not** `Activity.Current?.Id`, which is the full `traceparent` (`00-<trace>-<span>-01`). Serilog's console template emits `@tr`, which is the 32-hex form. Use `.Id` and every error response carries a plausible correlation value that matches nothing in the log, forever, with nothing failing to announce it.

In Git Bash, substitute `grep` for `Select-String`. If `jq` is available, `docker compose logs api --no-log-prefix | jq -c 'select(.Level=="Error")'` is cleaner — but do not depend on it being installed.

## Symptom → action

| Symptom | Look at | Usual cause |
|---|---|---|
| Container exited immediately | Last startup line — it names the stage that failed | Postgres not ready, bad connection string, port bound |
| `Migrations applied` missing from the log | The migration named in the exception | A migration that will not apply against the existing schema |
| API healthy, endpoint returns 500 | `TraceId` from the response, then that trace in the log | Unhandled exception; the inner exception is the real cause |
| 500 only on a *search* or *paged* endpoint | Enable `Logging__EfSql`, re-run the one request | A LINQ expression EF cannot translate — see below |
| Paged results repeat or skip rows | The query's `OrderBy` | Non-deterministic sort with no unique tiebreaker |
| `409` you did not expect | The transition table in `Domain/Issues/IssueWorkflow.cs` | A transition genuinely not allowed |
| `401` on every request | `docker compose logs api` startup token line | Expired or wrong token — run `scripts/token.ps1` |
| `401` on **one** path, others fine | The path itself, before the token | An unknown URL returns `404`, not `401` — so a `401` here means the route exists and refused you. If you expected `404`, check both fallbacks in `Program.cs` are still `AllowAnonymous` |
| A `.js` or `.css` URL returns `200` but the page is blank | `Program.cs` — is `UseStaticFiles` still **above** `UseRouting`? | Static files skips any request that already matched an endpoint, so below routing the SPA catch-all claims every asset and each one answers `200` carrying `index.html`. The status code looks perfect. `scripts/verify.ps1`'s `Test-SpaAssets` is what catches it |
| `/api/<typo>` returns `200` and HTML | The `MapFallback("/api/{*path}")` row | Deleted or narrowed to `/api/v1/`, so the SPA fallback is answering API paths |
| A deep link 404s on refresh but works when clicked | The `MapFallbackToFile` pattern | `{path}` instead of `{*path}` matches one segment only, so `/issues/TM-7` matches nothing — and then answers `401`, not `404` |
| `401` on `/assets/*.js` | Pipeline order again | The bundle is anonymous by *position*, not by `.AllowAnonymous()`. Anything that moves static files below `UseAuthorization` hands it to the fallback policy |
| `401` from `/scalar`, `/health` or `/alive` | Their `.AllowAnonymous()` in `Program.cs` | The authorization fallback policy applies to everything that does not opt out — including the API browser and the endpoint the compose healthcheck curls |
| Dashboard empty | `docker compose ps dashboard`, then the API's OTLP config | Dashboard not up, or OTLP endpoint misconfigured |
| Same stack trace three times | The code that logged it | Log-and-rethrow, which is banned — fix the code, not the log |
| A hook appears to do nothing at all | `.claude/settings.json` — is that interpreter actually on `PATH`? | `pwsh` is absent from a stock Windows box. Hooks here call `powershell`; a missing interpreter fails silently, so the hook looks configured and does nothing |
| A `.ps1` fails to parse, and the reported line looks fine | Earlier in the same file, for a non-ASCII character | PowerShell 5.1 reads BOM-less UTF-8 as CP1252, where an em-dash's third byte becomes a smart quote and closes a string early. The error surfaces wherever the parser finally gives up → [coding-standards.md](coding-standards.md) |

### The EF translation failure

This is the failure mode the test suite deliberately does not catch, so it is the one to be fluent in. No test touches Postgres ([testing-guide.md](testing-guide.md) explains why), which means a LINQ expression that cannot be translated to SQL first appears at runtime.

It surfaces as an `InvalidOperationException` mentioning translation, on a request that passed every test.

```powershell
$env:Logging__EfSql = "true"
docker compose up -d api          # env override — no image rebuild
# re-run the single failing request, then read the generated SQL
docker compose logs api --since 1m | Select-String "Executed DbCommand"
$env:Logging__EfSql = "false"
docker compose up -d api          # turn it back off; it is far too noisy to leave on
```

Common triggers: calling a .NET method EF cannot map (`ToLower()` inside a predicate is a classic), a client-side-only expression in a `Where`, or a projection referencing a computed property that has no column.

## Startup sequence

Boot logs a discrete line per stage, so a failure identifies where it stopped:

```
Configuration loaded   environment, config sources read
Database reachable     host, database, attempt count, elapsed
Migrations applied     each migration by name, or "already current"
Seed complete          user count, project key, issue count
Listening              bound URLs, dev bearer token
```

Any stage that throws logs the exception **with its stage name** before exit, so the last line is always the answer to "how far did it get". A named migration is the point — *"migration failed"* is not diagnosable, *"`AddIssueLabels` failed"* is.

## Health

`GET /health` returns per-check detail, not a bare string, so one call answers the whole boot-state question:

```json
{
  "status": "Unhealthy",
  "checks": {
    "database": { "status": "Healthy", "elapsedMs": 4 },
    "migrations": { "status": "Unhealthy", "detail": "Pending: AddIssueLabels" },
    "seed": { "status": "Healthy", "detail": "3 users, 12 issues" }
  }
}
```

`GET /alive` is liveness only — is the process answering.

## Resetting

```powershell
scripts/down.ps1 -Volumes     # drop the database volume
scripts/up.ps1                # recreate, migrate, reseed
```

The seeder is idempotent, so `up.ps1` on an existing volume does not duplicate data. Reset only when the schema is genuinely wedged.

## Gathering evidence for `validation.md`

The Validate phase needs evidence from the running stack, not assertions that it works. Collect in this order:

```powershell
docker compose ps                              # environment state
scripts/test.ps1                               # counts, not "all passed"
scripts/verify.ps1                             # per-probe output, pasted verbatim
scripts/e2e.ps1                                # per-step browser output, pasted verbatim
docker compose logs api --since 10m > evidence.log
```

`e2e.ps1` runs **after** `verify.ps1`: its creates would otherwise perturb the paging walk. It is also
the first thing here that turns a browser observation into agent-readable text — the Aspire dashboard
stays a human-only surface, and any claim about *it* still needs a person to make it.

`scripts/verify.ps1` output is the load-bearing part: it is the **only** proof the Postgres queries work. Make sure it exercises the queries the unit of work touched, not only its writes — a create returning `201` says nothing about a search filter that also changed.

Then paste, do not summarise. "All endpoints returned 200" is a claim; the probe output is evidence.

## Security notes for a local-only stack

- **The committed Development signing key is local-only.** It signs tokens for a throwaway database of seeded fake users. **Never reuse it anywhere real**, and never copy `appsettings.Development.json` into another environment. Non-Development environments read their key from configuration `.gitignore` already excludes.
- **Nothing in this stack is hardened.** No rate limiting, no secret rotation, no TLS. It binds to localhost and is not intended to be reachable from anywhere else.
- **Do not paste log excerpts containing tokens** into an artifact. The startup line includes the dev bearer token; strip it when capturing evidence.
- **A mutation by an unexpected user is not a privilege bug.** Authentication is the whole boundary — any authenticated user may change any issue, by design ([architecture.md](architecture.md) § What authorisation actually enforces). So "why did Bob move my card" is answered by `activities.actor_id`, not by a permission check that does not exist. What *would* be a bug is an `actor_id` that does not match the token that made the request, since the actor is read from `ClaimsPrincipal` and never from the body.
