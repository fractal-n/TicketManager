# ai_docs — RPIV working papers

**Everything in this folder is gitignored except this file and `roadmap.md`.** Those two are
committed so a fresh clone has the folder, its rules, and what to build next. The per-unit working
papers are not durable context and are not shared.

The test for which side a file falls on: **does a cold session need it?** `roadmap.md` is cited from
`CLAUDE.md`, so ignoring it would leave a dangling reference. A `plan.md` is addressed to the one
session doing that unit and is dead weight the moment the unit closes.

## Layout

One directory per unit of work, named `TM-###-slug`:

```
ai_docs/
  README.md            this file — committed
  roadmap.md           ordered units with scope boundaries — committed; read before starting one
  TM-001-foundation/
    design.md          Research + Plan, merged — this unit had no prior code to research
    validation.md      written once the work is verified
  TM-###-<slug>/
    research.md
    plan.md
    validation.md
```

`roadmap.md` is the one artifact that legitimately spans units. **Read it before starting a unit of
work** — it says what the next one covers and what is deliberately outside it, and the ordering is
load-bearing rather than cosmetic. It is scope boundaries only, no task detail: a task-level plan
written before any code exists is stale within a few units and nobody notices, which is why `plan.md`
lives inside the unit and is written when that unit starts.

For work already *done*, the directory listing **is** the index. There is no ledger file to keep in
sync — a hand-kept list would rot the first time someone forgot to update it, and `git log` plus a
directory listing already answer "what has been done".

Templates for all three artifacts: [rpiv-workflow.md](../docs/rpiv-workflow.md).

## The rule that matters

**No lesson may be left in `ai_docs/`.** Before a unit of work closes, anything learned graduates to
`docs/` or `CLAUDE.md`. This folder is deleted-tomorrow scratch; if a finding only lives here, it is
lost.

That is the whole reason for the `docs/` ↔ `ai_docs/` split:

| | `docs/` | `ai_docs/` |
|---|---|---|
| Lifetime | permanent | until the unit closes |
| Committed | yes | no (except this file) |
| Audience | any future session | the session doing the work |
| Contains | how the system works | how this change was reasoned about |

A durable decision recorded only in `design.md` is invisible to the next session. A per-unit
scratch note promoted into `docs/` is noise the next session pays for on every read. Both directions
are mistakes.

## Current state

`TM-001-foundation` — the docs-and-config scaffold. Docs-only, so it had no runtime to smoke; its
`validation.md` records the review passes instead of `scripts/verify.ps1` output. The carve-out is
stated in [rpiv-workflow.md](../docs/rpiv-workflow.md).

`TM-002-solution-scaffold` — the solution, compose stack, and `scripts/` set. The first unit with a
runtime, so the first whose validation rests on probe output rather than a documentation review. It is
also the unit that established that **every script and hook contract TM-001 wrote had never once been
executed**, four of them broken. Those lessons now live in `docs/`; what is still unproven is listed in
[roadmap.md](roadmap.md) § Notes carried forward.

`TM-003-persistence-observability` — `AppDbContext`, the `InitialSchema` migration, the idempotent
seeder, Serilog across three sinks, and the five staged startup lines. It absorbed TM-005's domain layer
deliberately, because the seeder needed a legitimate way to build twelve issues across five statuses.
Its yield was **four contracts `docs/` described that could not have worked**, compose passing the API
no connection string among them.

`TM-004-auth` — JWT, login, the dev token, and authenticated-by-default. The first unit where the
**second review pass caught something the first missed**: an incomplete login body answered `500`
instead of `401`, because `System.Text.Json` binds a missing property as `null` regardless of the
non-nullable declaration — and every test sent a complete body, so the whole suite was blind to it.
Two more defects came from checking an acceptance criterion rather than assuming it: unknown URLs
answering `401`, and two boot-log regressions. It also landed **KISS and YAGNI as a written
standard** before writing any of its own code.

`TM-005-issues` — the first vertical slice: `IssueService`, the repositories, six endpoints, and the
exception half of `ProblemDetails`. 128 tests. Transactional issue-key generation ships as a row lock
held across the read-increment-insert window, proven by five simultaneous creates returning five
distinct keys — the one probe that had to be concurrent, because a sequential one passes against no lock
at all. Its defect was again invisible to the suite: **registering `UseExceptionHandler` turned every
malformed request body into a `500`**, since a binding failure already carries a `400` that ASP.NET
honours only until a handler declines it. Found by `scripts/verify.ps1` on the first run. Like TM-004,
it landed a **written standard first** — the security rules in `CLAUDE.md` rule 10 and
`coding-standards.md` § Security, in their own commit ahead of the code held to them.

`TM-006-search-board` — `GET /issues` with its filter set and `GET /boards/{projectKey}`. 174 tests, no
migration. The first unit whose interesting work was **the validation rather than the code**: all three
of its failure modes are silent, so a green suite says nothing about any of them. `OrderBy` on an
enum stored via `HasConversion<string>()` sorts alphabetically — and alphabetical *also* puts `Critical`
first, so the obvious probe passes against the broken version. That was settled by shipping the naive
`OrderBy` to the container on purpose and watching the probe go red while all 174 tests stayed green,
which is now a written rule: where a probe guards something no test can reach, break the implementation
once before trusting it.

`TM-003-persistence-observability` — the database, the seeder, and the log every later unit will debug
through. The first unit where most of the work is **unreachable by any test at all**: the `DbContext`,
the configurations, the migration, the seeder and the three health checks each need a database, which
[testing-guide.md](../docs/testing-guide.md) forbids in the suite. Its risk sits almost entirely in the
Validate step, which is the design working rather than a gap — and it repeated TM-002's lesson in a new
place, finding four documented-but-never-executed contracts in compose and the scripts.
