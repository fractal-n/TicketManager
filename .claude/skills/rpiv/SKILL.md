---
name: rpiv
description: Drives a unit of work through Research → Plan → Implement → Validate. Use when starting any new piece of work in this repository, or when resuming one mid-flight.
---

# RPIV

Full reference: `docs/rpiv-workflow.md`. This skill is the procedure.

## 0. Establish the unit of work

**Read `ai_docs/roadmap.md` first.** It names the units in order and states what each one covers and what is deliberately outside it. Take the scope from there rather than inventing it — the ordering is load-bearing (auth precedes issues because `ReporterId` comes from `ClaimsPrincipal`), so picking up the wrong unit costs rework, not just time. If the roadmap is missing or the user asks for something not on it, confirm the scope with them before researching.

```powershell
Get-ChildItem ai_docs -Directory | Sort-Object Name    # highest existing key
```

Next sequential key, `TM-###-slug`. Create `ai_docs/TM-###-slug/`. There is no index to update — the directory listing is the index, deliberately, so there is nothing to fall out of sync.

`ai_docs/` contents are **gitignored** except `README.md` and `roadmap.md`, which are durable enough that a fresh clone needs them. Everything else in there is a working paper.

## 1. Research → `research.md`

Read before writing. At minimum: `CLAUDE.md`, then the `docs/` pages that own the topic you are touching.

Investigate the actual code — do not plan against what the docs *say* the code does without checking. Record file paths, existing patterns to follow, constraints, and open questions.

**Stop and ask** if a question would change the plan materially. An assumption recorded here that turns out wrong invalidates everything downstream.

## 2. Plan → `plan.md`

Template in `docs/rpiv-workflow.md`. The sections that matter most:

- **Alternatives considered** — what else was viable and why it lost. Prevents a future session re-proposing what was already ruled out.
- **Acceptance criteria** — observable and checkable. Not "works correctly".
- **Validation strategy** — the exact endpoints, commands, and expected output. This is the script Validate follows, so vagueness here means an unverifiable unit of work.

**Then stop. Plan approval is a human gate.** Do not write code, do not scaffold, do not "start on the easy part" while waiting.

## 3. Implement

Layer order, always: **Domain → Application → Infrastructure → WebApi → tests**. Each layer is tested before the layer above it exists, so a failure is always in the code you just wrote rather than beneath it.

Per slice: `docs/development-guide.md` § Adding a feature. Pattern to copy: `docs/snippets/`.

If the plan turns out wrong, add a `## Pivots` entry to `plan.md` with the reason. Do not diverge silently.

**Delegation** — read `docs/rpiv-workflow.md` § Agents before spawning anything. The short version: Opus owns the main loop; delegate to `sonnet` only for parallel work, cheaply-verified work, or the review pass; never for domain invariants or ambiguous specs. Pass `model` explicitly on every call.

**Effort** — you cannot change your own. If this unit needs a different level than the session is running at, say so explicitly, name the level and the reason, and continue at the current setting.

## 4. Review — two passes

Invoke the `code-review` skill. Both passes are mandatory: read every changed file end to end yourself, **then** spawn `code-reviewer`. Neither replaces the other.

## 5. Validate → `validation.md`

```powershell
scripts/test.ps1        # counts, not "all passed"
scripts/up.ps1          # stack healthy
scripts/verify.ps1      # per-probe output — paste verbatim
```

`scripts/verify.ps1` is the **only** proof the Postgres queries work, since no test touches the database. Make sure it exercises the queries this unit touched, not only its writes.

Paste evidence, do not summarise it. "All endpoints returned 200" is a claim; probe output is evidence.

Docs-only units skip the runtime steps; their validation is a documentation review — links resolve, nothing contradicts, `CLAUDE.md` under its cap.

## 6. Close the unit

Before committing, ask explicitly: **what did I learn here that belongs in a committed doc?**

`ai_docs/` is invisible to a fresh clone, so a lesson left there is a lesson lost. Graduate it to the `docs/` page that owns the topic, or to `CLAUDE.md` if it is a rule applied while writing.

Then reconcile the docs — **this is the one commit that does it**, and it covers more than lessons: anything the unit falsified, any `state` section, and `roadmap.md` § Notes carried forward. → `CLAUDE.md` rule 7. Then commit direct to `master`.

## Resuming mid-flight

Read the unit's existing artifacts first and work out which phase completed. A `plan.md` with no `## Pivots` and partial code usually means Implement was interrupted — re-read the plan before continuing, rather than inferring intent from the half-finished code.
