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

### TM-003 — Persistence, seeding, and observability

`AppDbContext`, EF configurations, the first migration, the idempotent seeder (3 users, a project, a
spread of issues), Serilog with the console JSON sink plus OTLP to the dashboard, and the staged
startup logging that names each migration.

Ends when: a cold `scripts/up.ps1` migrates and seeds from an empty volume, and the boot log reads as
the five stages `ops-runbook.md` documents.

**Why here:** the startup log is the diagnostic channel every later unit debugs through. Building it
after the code that needs it means debugging blind exactly once, which is once too many.

### TM-004 — Auth

JWT issuance, `POST /auth/login`, the Development-only `GET /auth/dev-token` with `?email=`,
authenticated-by-default with the anonymous carve-outs, `scripts/token.ps1`, Scalar pre-populated.

Ends when: a token from `scripts/token.ps1` opens an authenticated endpoint and an absent token gets
`401` as `ProblemDetails` carrying a `TraceId`.

**Why before issues:** `ReporterId` and `ActorId` come from `ClaimsPrincipal`. Building issues first
means either stubbing identity and reworking it, or accepting an actor id from the body — which is the
one thing [architecture.md](../docs/architecture.md) says never to do.

### TM-005 — Issues, the first vertical slice

The `Issue` entity with the hierarchy rule and the workflow transition table, `IssueService`,
repository interface and EF implementation, create / get / patch / transition / assign, `Activity`
written in the same transaction as every mutation, `ProblemDetails` middleware, and the full test
pyramid.

Ends when: the transition table is provably enforced end to end — the legal move succeeds, the
illegal one returns `409` naming both states, and both are visible in `Activity`.

**The unit that matters most.** Highest cost-of-being-wrong in the project: domain invariants, so no
delegation, and worth flagging `xhigh` effort at the time.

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
- **Script contracts are proven for the six scripts that exist.** Exit codes were measured directly
  rather than through a pipe — `$?` after `powershell … | tail` reports `tail`'s status, which makes
  every reading look like 0 — and both failure paths were exercised: a served-but-wrong status, and
  nothing listening at all. Two contracts are still open:
  - `scripts/token.ps1` **does not exist**. TM-004 writes it, together with the dev-token line in
    `up.ps1`'s output. Its contract is already tabled in `development-guide.md`, and
    `.claude/skills/run-and-verify/SKILL.md` calls it in an example.
  - `scripts/migrate.ps1` exists but **cannot succeed** until TM-003 adds a `DbContext` and
    `Microsoft.EntityFrameworkCore.Design`. Verified only that it fails with EF's own diagnostic and a
    non-zero exit, which is its documented behaviour for an EF error.
- **Still specification, not observation:**
  - `/health`'s three checks. The response *shape* shipped in TM-002 and is pinned by a unit test, but
    `checks` is empty; TM-003 adds `database`, `migrations`, `seed` into it.
  - The five staged startup lines in `ops-runbook.md`. The boot log is currently the ASP.NET default.
  - `Logging__EfSql`, the rolling file sink, and OTLP reaching the dashboard — all TM-003. The `logs/`
    bind mount is already proven writable by the non-root container user, so that much is settled.
  - `CustomWebApplicationFactory`'s mock repository properties and `IntegrationTestBase`'s
    `AuthorizedClient` / `UnauthorizedClient` as drawn in `testing-guide.md`. The factory currently
    sets only the environment: mocks arrive with repositories (TM-003), tokens with auth (TM-004).
- **PowerShell 7 is untested.** The scripts avoid 7-only syntax on purpose, but no machine here has
  `pwsh`, so that is a claim from reading rather than an observation. Worth one real run if a 7.x box
  ever appears.
- **A unit's own commit hash cannot be recorded in that commit.** TM-001's entry cites one because a
  later commit added it. `git log --grep TM-002` is the reliable way to find a unit's work.
