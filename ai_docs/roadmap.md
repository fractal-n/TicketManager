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

### TM-002 — Solution scaffold and compose

Four projects with the dependency direction enforced by project references, `Directory.Packages.props`
for central package management, `docker-compose.yml` with `db` / `api` / `dashboard`, the `scripts/`
set, `.editorconfig`, CSharpier and Prettier wired to the format hook.

Ends when: `scripts/up.ps1` brings up three healthy containers and `/health` answers.

**Out:** any entity, any endpoint beyond health. This unit is proving the machine turns over.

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

- **`.claude/agents/code-reviewer.md` did not resolve as a `subagent_type` in the session that
  created it.** Confirm it resolves at the start of TM-002; the `code-review` skill depends on it.
- **The `/health` JSON shape and the five startup log lines in the docs are specifications, not
  observations.** TM-003 implements them, and should correct the docs if reality differs.
- **Every script contract in `development-guide.md` is unproven** until TM-002 writes the scripts.
  Exit codes matter — the hooks branch on them.
