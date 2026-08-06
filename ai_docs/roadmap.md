# Roadmap

**Committed, unlike the rest of `ai_docs/`.** `CLAUDE.md` sends every session here before it starts a
unit of work, so this file has to survive a clone — an ignored file cited from `CLAUDE.md` is a
dangling reference. It still lives in `ai_docs/` rather than `docs/` because it is finite: delete it
when the project is done. Per-unit papers around it stay ignored.

## What this is, and what it deliberately is not

This is an **ordered list of units of work with scope boundaries** — enough to see the shape of the
build and to know what is in or out of the unit in front of you.

It is **not** an implementation plan. RPIV puts `research.md` and `plan.md` inside each unit, written
when that unit starts, because a task-level plan authored before any code exists is wrong by the
third unit and nobody notices it went stale. The roadmap answers *what next and why in that order*.
The unit's own `plan.md` answers *how*.

So: no file lists here, no task checkboxes, no acceptance criteria. If detail is creeping in, it
belongs in a `plan.md`.

## Ordering principle

Each unit ends with something **runnable and verifiable against real Postgres**, because
`scripts/verify.ps1` is the only thing that proves the queries work. A unit that cannot be validated
is not a unit — it is half of one.

Consequence: infrastructure is not built up front and hoped for. The first vertical slice comes early
and drags the plumbing it actually needs behind it.

## The units

### TM-001 — Foundation ✅ done

Docs, `CLAUDE.md`, `.claude/` config, HTML mockups. No runtime. Committed `0e100a3`.

### TM-002 — Solution scaffold and compose ✅ done

Four projects with the dependency direction enforced by project references, `Directory.Packages.props`
for central package management, `docker-compose.yml` with `db` / `api` / `dashboard`, six of the seven
scripts, `.editorconfig`, CSharpier and Prettier wired to the format hook.

Ended as specified: a cold `scripts/up.ps1` brings up three healthy containers and `/health` answers
`{"status":"Healthy","checks":{}}`. Nine tests across all four tiers.

Its real yield was elsewhere. **Every hook and script contract TM-001 wrote had never been executed**,
and four were broken: all three hooks invoked `pwsh`, which a stock Windows box does not have, so they
had been silently dead; `dotnet new sln` now defaults to `.slnx`, which the build gate would have
skipped while reporting success; the gate wrote its diagnosis to stdout, which a blocking hook
discards; and non-ASCII in a `.ps1` breaks PowerShell 5.1's parser at a line that looks innocent. The
lessons are in [coding-standards.md](../docs/coding-standards.md),
[development-guide.md](../docs/development-guide.md) and [ops-runbook.md](../docs/ops-runbook.md).

### TM-003 — Persistence, seeding, and observability ✅ done

`AppDbContext`, four explicit EF configurations, the `InitialSchema` migration, the idempotent seeder
(3 users, project `TM`, 12 issues), Serilog across three sinks, OTLP traces to the dashboard, the five
staged startup lines, and `/health`'s three checks.

Ended as specified: a cold `scripts/up.ps1` from an empty volume migrates, seeds, and prints exactly
five log lines with no Error among them. Thirty tests.

**It absorbed TM-005's domain layer, deliberately.** The seeder needs a legitimate way to build twelve
issues across five statuses, and a persistence-shaped `Issue` with a seed-only back door would have
been rewritten by TM-005 inside the file with the highest cost-of-being-wrong in the project. So the
entities, `IssueWorkflow`, `IssueHierarchy` and `Project.NextIssueKey` ship here with their tests, and
the seeder reaches each status by walking *legal* transitions — which turns a wrong edge into a failed
boot rather than quietly impossible data.

Its real yield was again the gap between documented and executed. **Four contracts `docs/` described
could not have worked:** compose passed the API no connection string at all; the OTLP endpoint was
never wired, and the dashboard listens on 18889 rather than the published 18888; `Logging__EfSql` was
undeclared in compose, so the documented toggle would have changed nothing; and `migrate.ps1` resolved
Production, so `dotnet ef` never read a connection string. A fifth was subtler — EF logs its expected
`__EFMigrationsHistory` miss at Error, which put two Error lines in every clean boot until the command
logger was silenced rather than merely lowered. Lessons are in
[coding-standards.md](../docs/coding-standards.md) and
[development-guide.md](../docs/development-guide.md).

### TM-004 — Auth ✅ done

JWT issuance, `POST /auth/login`, the Development-only `GET /auth/dev-token` with `?email=`,
authenticated-by-default via an authorization fallback policy, `scripts/token.ps1`, Scalar
pre-populated, and the status-code half of `ProblemDetails`.

Ended as specified: a token from `scripts/token.ps1` opens an authenticated endpoint and an absent
token gets `401` as `ProblemDetails` carrying a `TraceId` that finds the request in the log. Sixty-nine
tests.

**It added two endpoints the roadmap did not name**, because without them the exit criterion was
unmeetable — after auth ships, login, dev-token, `/health` and `/alive` are all still anonymous, so
there was nothing for a token to open. `GET /api/v1/auth/me` proves `sub` survives the round trip;
`GET /api/v1/users` was already in the endpoint map, puts a real query behind auth, and feeds TM-007's
switcher.

Its real yield was three defects that **no amount of reading would have found**, two of them caught
only because a criterion was checked rather than assumed:

- **An incomplete login body answered `500`.** `System.Text.Json` does not enforce non-nullable
  reference types, so a body omitting a field bound `null`, which reached `Trim()` and `Pbkdf2()`.
  Every test and probe sent a complete body, so all of them were blind to it. Found by the
  `code-reviewer` pass, not by pass 1.
- **Every unknown URL answered `401`.** The authorization fallback policy applies to requests that
  match *no endpoint*, which put every typo'd path into the runbook's "wrong token" row.
- **Two boot-log regressions**: a sixth Information line from the dev-token mint, and two
  DataProtection Warnings that `AddAuthentication` brings in for a subsystem this API does not use.

Lessons are in [coding-standards.md](../docs/coding-standards.md),
[architecture.md](../docs/architecture.md), [ops-runbook.md](../docs/ops-runbook.md) and
[testing-guide.md](../docs/testing-guide.md). **KISS and YAGNI also became a written standard here** —
`CLAUDE.md` hard rule 9 and a new opening section in `coding-standards.md`, landed before the code so
this unit was the first held to them.

### TM-005 — Issues, the first vertical slice

`IssueService`, the repository interface and its EF implementation, create / get / patch / transition
/ assign, `Activity` written in the same transaction as every mutation, `ProblemDetails` middleware,
and the full test pyramid. **The domain layer this unit was going to build arrived in TM-003**; what
remains is everything above it.

**`ProblemDetails` is now half done.** TM-004 shipped the status-code half — a bare `401`/`403`/`404`
from the pipeline becomes `application/problem+json` with a `traceId`. What TM-005 still owes is the
**exception** half: an `IExceptionHandler` mapping `DomainException` to `409` and `NotFoundException`
to `404`. Until it lands, an unhandled exception is a bare `500` with no `traceId`.

Ends when: the transition table is provably enforced end to end — the legal move succeeds, the
illegal one returns `409` naming both states, and both are visible in `Activity`.

**Still the unit that matters most.** Transactional issue-key generation lives here, and it is the one
place a naive implementation hands two concurrent creates the same key — `Project.NextIssueKey()`
exists and mutates, but nothing yet persists it in the same transaction as an insert. No delegation,
and worth flagging `xhigh` effort at the time.

### TM-006 — Search, filter, paging, and the board

`GET /issues` with the full filter set, the enveloped paged response, and `GET /boards/{projectKey}`
returning columns ordered by `CreatedAt, Id`.

Ends when: `scripts/verify.ps1` probes page 2 of a filtered multi-page result and the rows neither
repeat nor go missing.

**The one to be careful in.** Every failure the test suite deliberately cannot catch lives here —
EF translation failures and non-deterministic paging. The tiebreaker rule is not optional, and the
validation must probe paging specifically rather than just proving `200`.

### TM-007 — React UI

Vite, the four screens from `mockups/`, the design tokens lifted from `styles.css`, the auth flow
including sign out and the dev-only user switcher, and cross-column drag as a plain status transition.

**Out:** within-column reordering. There is no rank field, deliberately.

**Reassess before starting.** The backend is the stated focus, and a UI adds a toolchain and a second
test tier. If the API is demonstrable through Scalar and the mockups, this may be worth deferring
indefinitely — that is a real option, not a failure.

### Live demo slice — Comments, then Labels

**Not scheduled. Do not implement without being asked.** Held back so the workflow can be shown
end to end on a real feature: Comments is one clean pass through four layers; Labels forces a genuine
EF migration. Specified in [architecture.md](../docs/architecture.md).

## Notes carried forward

This is the **single** place recording which documented behaviour is still specification rather than
observation. `CLAUDE.md` sends every session here before it starts a unit, so status lives here and
nowhere else — `docs/` carries no status markers, deliberately. Seven files repeating what one file
already says is how the two drift apart.

- **`code-reviewer` resolves as a `subagent_type`.** Confirmed in TM-002. Note retired.
- **OTLP reaches the dashboard and renders.** Confirmed by eye at the close of TM-003, which is the
  only way it can be: the dashboard is a browser UI with no query API, so an agent can prove the
  export is wired and never that a span appeared. Note retired — but the asymmetry is permanent, so
  any future claim about the dashboard needs a human to make it.
- **The dashboard stays sparse until there are endpoints.** `AddNpgsql()` is wired, but the only
  queries so far are the health checks, and those are filtered out of the request instrumentation —
  so their spans have no parent. It fills in at TM-005 and TM-006, when real requests run real
  queries. Not a fault to chase.
- **All seven script contracts are now proven.** Exit codes were measured directly rather than
  through a pipe — `$?` after `powershell … | tail` reports `tail`'s status, which makes every
  reading look like 0. `migrate.ps1` is exercised on all three verbs; `format.ps1 -Check` was caught
  failing exactly this way during TM-003, so the rule earns its place twice. `token.ps1` arrived in
  TM-004 and was measured on all three outcomes — default, `-Email`, and an unknown user. Note
  retired.
- **The diagnostic loop is proven for status-code responses.** A `401` body's `traceId` was pasted
  into a log filter and returned that request's line, in TM-004's `validation.md`. What is still
  specification is the **exception** path: nothing maps a thrown `DomainException` to a
  `ProblemDetails` `409` until TM-005, so an unhandled exception remains a bare `500` with no
  `traceId`.
- **The dev bearer token reaches the `Listening` line.** Confirmed in TM-004. **Scalar
  pre-populating it is not confirmed** — `/scalar` answers `200` and the OpenAPI document carries the
  `Bearer` scheme, but whether the field is actually filled is a browser observation, and the same
  asymmetry as the dashboard applies: an agent can prove the wiring and never the rendering. Needs a
  human eye.
- **`CustomWebApplicationFactory` and `IntegrationTestBase` are real for the auth half.** TM-004 added
  `UserRepositoryMock`, the `Replace<T>` helper, and `AuthorizedClient` / `UnauthorizedClient` minting
  through the application's own issuer. The issue-side mocks arrive with the repositories in TM-005.
- **The schema deliberately stops at four tables.** `users`, `projects`, `issues`, `activities` — no
  `comments`, `labels` or `issue_labels`. Creating them in `InitialSchema` would have spent the live
  demo, whose whole point is that Labels forces a genuine second migration.
- **PowerShell 7 is untested.** The scripts avoid 7-only syntax on purpose, but no machine here has
  `pwsh`, so that is a claim from reading rather than an observation. Worth one real run if a 7.x box
  ever appears.
- **A unit's own commit hash cannot be recorded in that commit.** TM-001's entry cites one because a
  later commit added it. `git log --grep TM-002` is the reliable way to find a unit's work.
