---
name: run-and-verify
description: Brings the stack up, exercises it, and gathers evidence for validation.md. Use during the Validate phase, or any time you need to confirm a change actually works against real Postgres.
---

# Run and verify

This is the **only** step that proves the Postgres queries work — no test touches the database. Treat it as load-bearing, not a formality.

## 1. Up

```powershell
scripts/up.ps1 -Rebuild      # -Rebuild after any code change
docker compose ps            # confirm healthy, not merely running
```

If the API exits, read the **last startup line** first — it names the stage that failed (config, database, migrations, seed, listening). Do not read the whole log before checking that one line.

`restart: "no"` means a crash stays crashed. That is intentional: a restarting container interleaves every failed attempt and becomes unreadable.

## 2. Exercise

```powershell
scripts/verify.ps1
```

**It must exercise the queries this unit of work touched, not only its writes.** A create returning `201` proves nothing about a search filter that also changed. If the unit touched search, filtering, or the board query, probe those explicitly:

```powershell
scripts/verify.ps1 -Paths @(
  'GET /api/v1/issues?status=InProgress&assigneeId=<id>&page=2',
  'GET /api/v1/boards/TM'
)
```

**`-Paths` checks the status code and nothing else.** It builds a fresh probe from each string, so a probe in the table that carries `BodyContains` or `BodyExcludes` loses both when named this way — a `200` on an endpoint returning entirely the wrong body still prints `ok`. Use it to probe a path the table does not cover; **run the bare `scripts/verify.ps1` to exercise a body assertion**, and never conclude an assertion holds from a `-Paths` run.

Ad-hoc probing:

```powershell
$t = scripts/token.ps1
curl -s -H "Authorization: Bearer $t" http://localhost:8080/api/v1/issues?status=Todo
```

## 3. When something fails

Follow the loop in `docs/ops-runbook.md`. The short form:

```powershell
docker compose logs api --since 5m | Select-String '"Level":"Error"'
# ProblemDetails on the failed response carries traceId — filter on it
docker compose logs api --since 10m | Select-String '<traceId>'
```

**A 500 on a search or paged endpoint is almost always EF translation.** That is the failure class the test suite deliberately does not catch:

```powershell
$env:Logging__EfSql = "true"; docker compose up -d api    # env override, no rebuild
# re-run the single failing request
docker compose logs api --since 1m | Select-String "Executed DbCommand"
$env:Logging__EfSql = "false"; docker compose up -d api   # far too noisy to leave on
```

**Paged results repeating or skipping rows** means a sort with no unique tiebreaker. Add `.ThenBy(x => x.Id)`. No mock will ever surface this.

Read the console logs, not the Aspire dashboard — the dashboard is a browser UI with no query API. It is for a human; the console is the channel an agent can read.

## 4. Capture evidence

```powershell
docker compose ps
scripts/test.ps1
scripts/verify.ps1
docker compose logs api --since 10m > evidence.log
```

Into `validation.md`: **paste, do not summarise.** "All endpoints returned 200" is a claim; probe output is evidence. Record test counts, not "all passed".

**Strip the dev bearer token** from any log excerpt before it goes into an artifact — the startup line contains it.

Then state honestly what was *not* verified and why. A `## Known gaps` section with real entries is worth more than a clean report that quietly skipped something.
