# RPIV Workflow

Every unit of work follows **Research → Plan → Implement → Validate**.

## The loop

| Phase | Produces | Gate |
|---|---|---|
| **Research** | `research.md` | — |
| **Plan** | `plan.md` | **Human approval required before any code is written** |
| **Implement** | code, tests, docs | Two-pass review (below) |
| **Validate** | `validation.md` | Evidence from the running stack, before the commit lands |

Research and Plan run in **plan mode**. Implement begins only after the plan is approved. If the plan turns out to be wrong mid-implementation, record the change under a `## Pivots` heading in `plan.md` rather than silently diverging.

## Units of work

There is no ticket system. **The RPIV artifacts *are* the unit of work.** Keys are assigned sequentially:

```
ai_docs/
  README.md                     the folder's rules            — committed
  roadmap.md                    ordered units, scope boundaries — committed; read before starting one
  TM-001-foundation/
    design.md                   (this unit combined research + plan)
    validation.md
  TM-002-solution-scaffold/
    research.md  plan.md  validation.md
```

`ai_docs/` contents are **gitignored except `README.md` and `roadmap.md`**, so a fresh clone gets the folder, its rules, and what to build next — but none of the per-unit working papers. Those are scratch, not durable context.

The line between them is **whether a cold session needs it**. `roadmap.md` is cited from `CLAUDE.md`, so ignoring it would leave a dangling reference and a session with no way to know its scope. `research.md`, `plan.md`, and `validation.md` are addressed to the session doing that one unit and are dead weight afterwards.

> **The hard consequence:** no lesson may be left in `ai_docs/`. Anything learned that will still matter next month graduates to `docs/` or `CLAUDE.md` **before the unit closes**. A gitignored folder is invisible to a fresh clone, so a finding left there is a finding lost. Closing a unit of work includes asking: *what did I learn here that belongs in a committed doc?*

This is also why there is no `docs/decisions.md` and no lessons-learned log. `docs/` holds permanent content only, and a decision's reasoning lives in the document that owns its topic — so you meet it at the moment you would otherwise reverse it, rather than in a registry nobody opens.

## Artifact templates

Inline here on purpose: `ai_docs/` is gitignored, so a worked example placed there would not survive a clone.

### `research.md`

```markdown
# Research: TM-### — <title>

## Goal
What this unit of work needs to achieve, in two or three sentences.

## Systems investigated
### <component>
- What it does today, with file references
- Constraints it imposes

## Existing patterns
Patterns already in the repo that this work should follow, with paths.

## Constraints and risks
What could go wrong, what is fragile, what is unclear.

## Open questions
Anything needing a human answer before planning.
```

### `plan.md`

```markdown
# Plan: TM-### — <title>

## Goal
## Approach
### Alternatives considered
What else was viable, and why it was rejected. Keeps a future session from
re-proposing what was already ruled out.

## Affected components
| Layer | Files | Change |

## Tasks
### Phase 1: <name>
- [ ] Task, with the file it touches

## Acceptance criteria
Observable, checkable statements. Not "works correctly".

## Validation strategy
Exactly which endpoints, which commands, what output proves success.
Be specific — this is the script for the Validate phase.

## Pivots
(Added during implementation when the plan changes, with the reason.)
```

### `validation.md`

```markdown
# Validation: TM-### — <title>

## Environment
Commit, date, `docker compose ps` output.

## Build and tests
Output of scripts/test.ps1. Counts, not "all passed".

## Runtime evidence
Output of scripts/verify.ps1, pasted verbatim — method, path, status, elapsed
per probe. This is the only proof the Postgres queries work.

## Manual checks
Anything exercised by hand, with the observed result.

## Log evidence
Relevant lines from `docker compose logs api`, including the TraceId used to
correlate a failure if one occurred.

## Known gaps
What was not verified, and why.
```

## Implement — the two-pass review

**Both passes are mandatory. Neither substitutes for the other.**

**Pass 1 — read every changed file end to end, yourself.** Not greps. Not "the tests are green". Actually read them, looking for:

- over-mocking, and tests that assert wiring rather than behaviour
- brittle assertions, copy-paste errors between similar blocks
- missing edge cases the plan called for
- dead code, and comments that no longer describe the code
- unverified claims carried over from a sub-agent's report
- security issues: a secret in a log line, an identifier trusted from a request body

**Pass 2 — spawn `code-reviewer` on the diff.** A separate context with no authorship bias. This is not ceremony: **in practice this pass catches a substantial amount that pass 1 misses**, because the author cannot see what they assumed. It is the single highest-yield step in the loop and it is not optional.

Pass 2 applies **more** strictly to sub-agent output, not less — a report saying "implemented and tested" is a claim, not evidence.

Note the interaction with a documented Opus 5 behaviour: **do not add "verify your work" instructions to prompts.** The model already self-verifies, and asking for it produces over-verification. The two-pass review is a deliberate structural gate, which is a different thing from telling a model to double-check itself.

## Validate

No pre-production environment exists, so "verified" means all of:

1. `scripts/test.ps1` — clean, with counts recorded.
2. `docker build` / `docker compose up` — the stack comes up healthy.
3. `scripts/verify.ps1` — output captured verbatim into `validation.md`. **This is the only thing that proves the Postgres queries work**, because no test touches the database. See [testing-guide.md](testing-guide.md).
4. Any UI or endpoint the unit touched, exercised by hand.

`validation.md` is written **before the commit lands**, not after. If review forces changes, update it and re-verify.

Docs-only units have no runtime, so they skip step 2 and 3; their validation is a documentation review — every internal link resolves, no document contradicts another, `CLAUDE.md` is under its line cap.

## Commit

One local developer, so no branches and no pull requests. Commit direct to `master`.

**Every commit still carries PR-level rigor** — the two-pass review above. Branches and PRs return when the repository moves to a host.

### Docs are reconciled once, at the close

A unit may take several commits. The doc sweep is **not** one of the things that repeats: it happens once, in the commit that closes the unit, after Validate.

The reason is that reconciling is comparing a doc against *what the code actually does*, and that is not knowable until the stack has been observed doing it. A doc edited at slice two describes an intention; if the plan then pivots, that edit described a state which never shipped, and the next session inherits it as fact. Editing per slice also lets two docs disagree mid-unit, and a contradiction between two documents is the most severe finding a review here can produce.

So: intermediate commits carry code. The closing commit carries code **and** every doc the unit falsified. What that sweep covers:

- Anything a reader would now *run* and find missing or changed — commands, ports, script contracts.
- Any `state` section, such as `ai_docs/README.md` § Current state.
- `ai_docs/roadmap.md` § Notes carried forward: retire what the unit resolved, record what it discovered.

**What it does not cover:** marking unbuilt behaviour. `docs/` may describe a feature ahead of its implementation — `ops-runbook.md`'s startup sequence is deliberately the specification TM-003 is written against. Which parts are still specification is recorded in **one** place, `roadmap.md`, because `CLAUDE.md` sends every session there before it starts work. Do not add status markers to `docs/`; seven files repeating what one file already says is how the two drift apart.

Commit messages: a one-line summary, then what changed and why. Reference the unit key.

```
TM-002: scaffold solution, four projects with enforced dependency direction

Domain has no package references, so the direction is structural rather than
conventional. Central package management via Directory.Packages.props.
```

## Agents and effort

The rule is in [CLAUDE.md](../CLAUDE.md). The reasoning lives here because it is what stops the rule being reversed by someone applying an outdated playbook.

### Why delegation is the exception

Four facts, **as of 2026-08-05**. The date matters: this whole argument turns on a price ratio, and a price change invalidates it rather than merely dating it. Re-check before relying on it.

| Fact | Consequence |
|---|---|
| Opus 5 is **$5 / $25** per Mtok; Sonnet 5 is **$3 / $15** (intro $2 / $10 through 2026-08-31) | Opus is **1.67× Sonnet at list, 2.5× during intro** — not the 5× gap the delegate-everything playbook assumes. Delegation overhead eats most of the arbitrage. |
| Anthropic's own multi-agent research system uses **~15× the tokens** of a single-agent chat | Orchestration spends *more* tokens, just cheaper ones. "Delegating saves tokens" is false; it trades tier for volume. |
| Cache reads cost **0.1× input**; a cold subagent pays a cache **write** (1.25× at 5-min TTL, 2× at 1-hour) plus full price for context the main loop already held cheaply | Each subagent re-reading a file the orchestrator had cached pays roughly **12× more** for the same bytes. The tax scales with fan-out. |
| **Opus 5 reaches for subagents more readily than Opus 4.8** — a documented direction change | The prompt needs a **ceiling**, not encouragement. Any "delegate more" guidance written for an earlier model must not be carried in. |

**The price ratio is the rework budget.** At 1.67×, a delegated task can absorb at most a ~40% redo rate before delegation is net-negative on cost alone — before counting added latency or review time. Above that you paid for the Sonnet attempt *and* the Opus redo.

Caching is not an argument against this: caches are model-scoped, subagent transcripts never enter the orchestrator's context (only the final report does, appended at the end), so the main loop's prefix stays byte-stable and its cache reads keep accruing. **Delegation costs context re-establishment, not a main-loop cache miss.**

### `effort` — the primary cost lever

On Opus 5, `low` and `medium` deliver strong quality at a fraction of the tokens and latency, and effort defaults carried from earlier models rarely transfer. Lowering effort cuts cost with **zero** context re-establishment, **zero** weaker-model rework risk, and **zero** orchestration latency — strictly dominating delegation as a cost control.

| Level | Use for |
|---|---|
| `medium` | Routine slices — an additive endpoint, a DTO, a straightforward query |
| `high` | **Default, and it covers cross-layer wiring.** Also the right level for work whose failure modes can be enumerated in the plan, however many layers it spans |
| `xhigh` | **Domain invariants and migrations**, plus anything genuinely hard. Set `max_tokens` generously |

**Cross-layer wiring is `high`, not `xhigh`**, and that is a deliberate correction rather than an
oversight. In a four-layer project almost every unit is cross-layer, so treating that property alone
as expensive promotes everything and the ladder stops discriminating — an escalation rule that fires
every time is the same as no rule. What actually distinguishes the top of the ladder is **whether
Validate would catch the mistake.** A misordered `UseAuthentication` fails loudly on the first
request; a wrong edge in the transition table or an EF rename silently generated as drop-and-create
does not, and by then the cost is data rather than a red probe.

So the escalation test is not "how many layers does this touch" but **"if I get this wrong, does
anything downstream tell me?"** Where the answer is no, spend the effort.

**An agent cannot change its own effort.** It is a request-level parameter set by the harness, and on Opus 5 it is explicitly not per-turn. So the obligation is:

> When a task warrants a different effort than the session is running at, **say so explicitly and up front** — name the level, name the task, give the reason in one clause — then continue at the current setting unless told otherwise. Never silently absorb a mismatch, and never treat lowered effort as licence for a worse answer.

The one exception: inside a Workflow, `agent()` accepts a per-stage `effort`, so workflow stages are tunable programmatically. A plain `Agent` call has no effort parameter — only `model`.

### Routing

Route by **shape and cost-of-being-wrong**, never by RPIV phase. Phase-based rules like "Opus plans, Sonnet implements" misroute, because cost-of-being-wrong is not phase-shaped — the workflow transition table and transactional issue-key generation are *implementation*, and they are precisely where a wrong answer is expensive to catch.

**Delegate to `sonnet` when at least one holds:**

- **Genuinely parallel** — three or more independent items (per-file test suites, independent endpoint slices). Fan-out here is faster *and* cheaper; sequential delegation is neither.
- **Cheap to verify** — tests against an existing spec, mechanical refactors, documentation sweeps. A wrong answer surfaces immediately.
- **Needs fresh context** — the pre-commit review, where authorship bias is the thing being eliminated.

**Never delegate:**

- Domain invariants — the workflow transition table, hierarchy rules, issue-key generation.
- Anything whose specification is ambiguous. A vague brief makes a subagent flail, and re-briefing costs more than doing it inline.
- Work finishable in a handful of tool calls. Re-establishing context exceeds the work.
- Anything where explaining the task takes longer than performing it.

**Model floor:** only `opus` or `sonnet`, passed **explicitly** as `model` on every `Agent` call — never inherited from agent frontmatter, which is the usual source of a stray weaker model. Never Haiku; its rework loop costs more than it saves.
