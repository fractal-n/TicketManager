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

### TM-005 — Issues, the first vertical slice ✅ done

`IssueService`, three repository interfaces with their EF implementations, `IUnitOfWork`, create / get
/ patch / transition / assign, `Activity` written in the same transaction as every mutation, the
exception half of `ProblemDetails`, and the full test pyramid. The domain layer arrived in TM-003, so
this was everything above it.

Ended as specified: the transition table is enforced end to end — the legal move succeeds, the illegal
one returns `409` naming both states, and both are visible in `Activity` with the actor read from the
token. **128 tests, up from 69.** No migration: the schema stays at four tables, which is what keeps
Labels the first genuine second migration.

**Transactional key generation was the thing worth the care.** It ships as an explicit transaction
holding `SELECT … FOR UPDATE` on the project row across the read-increment-insert window, chosen over
`xmin` plus a retry loop (which needs an EF-free exception type and a retry that re-runs domain logic)
and over `UPDATE … RETURNING` (which puts key format in SQL). Proven by five simultaneous creates
returning five distinct keys — a sequential probe passes against an implementation with no lock at all.

**It also added two things the roadmap did not name.** `GET /issues/{key}/activity`, because the exit
criterion needs something that can see `Activity` — the same reason TM-004 added `/auth/me`. And a
**written security standard, landed in its own commit before any code**, on the precedent TM-004 set
with KISS and YAGNI: `CLAUDE.md` hard rule 10, a `## Security` section in
[coding-standards.md](../docs/coding-standards.md), the authorisation model stated positively in
[architecture.md](../docs/architecture.md), and a standalone Security block in the `code-reviewer`
agent. Stating the model plainly exposed two pre-existing contradictions — `403` and `422` are both
listed in the status-code contract and neither has a producer.

Its real yield was again a defect no reading would have found. **Registering `UseExceptionHandler`
silently turned every malformed request body into a `500`** — a bad enum name, a string where a number
belongs, truncated JSON. Model binding throws `BadHttpRequestException`, which already carries a `400`
and which ASP.NET honours *until a handler intercepts it and declines*. Every integration test sends a
well-formed body, so the suite was blind to it; `scripts/verify.ps1` caught it on the first run. That
is the same blind spot that let `POST /auth/login` answer `500` in TM-004, which is why the lesson is
now in [coding-standards.md](../docs/coding-standards.md) § Errors and validation rather than here.

Two exemplars were also corrected: `docs/snippets/service.cs` showed a create with no transaction
under a comment insisting one was required, so copying it reproduced the exact bug this unit existed to
prevent, and `endpoint-group.cs` declared the request DTOs in a WebApi namespace the service cannot
reference.

### TM-006 — Search, filter, paging, and the board ✅ done

`GET /issues` with the filter set, `IssueQuery` and the validated `IssueFilter` behind it,
`IssueSummary`, the `Boards` feature folder through all four layers, and three new repository methods.
No migration: the schema stays at four tables.

Ended as specified: three pages of a filtered, four-valued sort return nine distinct keys with a
`totalCount` that does not move. **174 tests, up from 128.**

**The care it wanted was in the validation, not the code.** The endpoints are unremarkable; what this
unit is actually about is that its three failure modes are all silent, so a green suite says nothing:

- **`OrderBy` on a `HasConversion<string>()` enum sorts alphabetically** — `Critical, High, Low,
  Medium` where the enum means `Critical, High, Medium, Low`. Found by reading `IssueConfiguration`
  during Research rather than by a failure. It needs an explicit rank translated to a `CASE`, and the
  rank cannot `throw` on an unhandled member the way the surrounding `switch` does, because EF
  translates no `throw` inside an expression tree.
- **Alphabetical also puts `Critical` first**, so the obvious probe passes against the broken version.
  Only the **Medium-before-Low** pair discriminates.
- Both were **measured, not argued**: the naive `OrderBy` was shipped to the container on purpose, and
  the probe went red while all 174 tests stayed green.

That last step is the transferable part and is now a rule in
[testing-guide.md](../docs/testing-guide.md) — where a probe guards something no test can reach, break
the implementation once and watch it go red. `verify.ps1` also grew `BodyExcludes`, because a filter's
failure mode is *including* a row and presence-only assertions cannot see it.

**Two things behaved differently from what the plan assumed**, both measured against the real pipeline
with a throwaway `[Theory]`: query-string enum binding is **case-sensitive** (`?type=bug` is a `400`),
and no typed parameter binds an **empty** value, so a client omits a filter rather than sending
`?status=`. `?status=99` does bind to an undefined member, which is what makes the `Enum.IsDefined`
check load-bearing rather than belt-and-braces — the `JsonStringEnumConverter` trap from TM-005, in a
second place. The typed-enum decision stood: a shape error on `page` or `epicId` cannot do better than
the framework's anonymous `400` either way, so making only the enums strings would have broken that
consistency rather than improved it.

**It also added a probe the plan did not name**, from reviewing its own code: `EscapeLikePattern` had
no coverage, and `?q=%25` returning nothing rather than everything is the sharpest assertion available
for it. Lessons are in [coding-standards.md](../docs/coding-standards.md) — including a PowerShell one
that cost twenty minutes, that a `.ps1` local cannot differ from a parameter by case alone —
[architecture.md](../docs/architecture.md) and [testing-guide.md](../docs/testing-guide.md).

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
- **The dashboard should no longer be sparse, but only a human can confirm it.** TM-006 took
  `scripts/verify.ps1` to 59 table probes plus five multi-request checks, well past TM-005's 35, so the
  condition that kept it empty is long gone. Whether spans now render is a browser observation, and the
  permanent asymmetry above applies: an agent proves the export is wired and never that a span
  appeared. One look at <http://localhost:18888> after a `verify.ps1` run closes this.
- **All seven script contracts are now proven.** Exit codes were measured directly rather than
  through a pipe — `$?` after `powershell … | tail` reports `tail`'s status, which makes every
  reading look like 0. `migrate.ps1` is exercised on all three verbs; `format.ps1 -Check` was caught
  failing exactly this way during TM-003, so the rule earns its place twice. `token.ps1` arrived in
  TM-004 and was measured on all three outcomes — default, `-Email`, and an unknown user. Note
  retired.
- **The diagnostic loop is proven on both paths.** TM-004 proved the status-code half with a `401`.
  TM-005 proved the exception half: a `409` body's `traceId` pasted into a log filter returned both the
  `Warning` line naming the `DomainException` and the request-outcome line. Note retired. The
  remaining rule is about *how* the body is written — go through `IProblemDetailsService`, never
  `TypedResults.Problem`, or `CustomizeProblemDetails` never runs and the `traceId` silently vanishes.
  That is a coding standard now, not a status note.
- **The dev bearer token reaches the `Listening` line.** Confirmed in TM-004. **Scalar
  pre-populating it is not confirmed** — `/scalar` answers `200` and the OpenAPI document carries the
  `Bearer` scheme, but whether the field is actually filled is a browser observation, and the same
  asymmetry as the dashboard applies: an agent can prove the wiring and never the rendering. Needs a
  human eye.
- **The `label` filter is listed on `GET /issues` and has no producer**, in the same spirit as `403` and
  `422` above — but it differs in one way worth knowing: an unknown query parameter is **discarded**
  rather than refused, so `?label=bug` returns *unfiltered* results instead of a `400`. It arrives with
  Labels. `verify.ps1` probes the current behaviour so the gap is observed rather than assumed.
- **`CustomWebApplicationFactory` is complete for every repository that exists.** TM-005 added mocks for
  `IIssueRepository`, `IProjectRepository`, `IActivityRepository` and `IUnitOfWork`, a
  `WrittenActivities` list so a test can read what a mutation recorded, and `Json` on
  `IntegrationTestBase` mirroring the app's enum converter. Note retired. Two setups are configured in
  the factory rather than per test — the transaction pass-through and the activity capture — because
  neither is an expectation about behaviour under test; that is the one deliberate exception to
  `testing-guide.md`'s "expose the mocks, configure nothing".
- **The schema deliberately stops at four tables.** `users`, `projects`, `issues`, `activities` — no
  `comments`, `labels` or `issue_labels`. Creating them in `InitialSchema` would have spent the live
  demo, whose whole point is that Labels forces a genuine second migration.
- **PowerShell 7 is untested.** The scripts avoid 7-only syntax on purpose, but no machine here has
  `pwsh`, so that is a claim from reading rather than an observation. Worth one real run if a 7.x box
  ever appears.
- **`403` and `422` are listed in the status-code contract and neither has a producer.** Both are
  deliberate, both are recorded in [architecture.md](../docs/architecture.md) § Contracts, and neither
  is a gap to fill: `403` cannot occur because authentication is the entire boundary, and `422` cannot
  because every boundary rejection answers `400`. Seeing either from this API means something was added
  without that list being updated.
- **`scripts/verify.ps1` accumulates issues, on purpose.** Each run creates about eight — one probe,
  five in the concurrency burst, two in the key-continuity check — so `TM-13` onward grows across runs
  and the keys in one `validation.md` will not match the next. Every other mutating probe restores the
  state it touched, so the status codes are stable. A run whose created keys are *not* new is the
  finding.
- **A unit's own commit hash cannot be recorded in that commit.** TM-001's entry cites one because a
  later commit added it. `git log --grep TM-002` is the reliable way to find a unit's work.
