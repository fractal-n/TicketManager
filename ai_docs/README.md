# ai_docs — RPIV working papers

**Everything in this folder except this file is gitignored.** This README is committed so that a
fresh clone still has the folder and its rules; the working papers themselves are not durable
context and are not shared.

## Layout

One directory per unit of work, named `TM-###-slug`:

```
ai_docs/
  README.md            this file — the only committed thing here
  roadmap.md           ordered units with scope boundaries; read before starting one
  TM-001-foundation/
    design.md          Research + Plan, merged — this unit had no prior code to research
    validation.md      written once the work is verified
  TM-002-<slug>/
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

`TM-001-foundation` — the docs-and-config scaffold. Docs-only, so it has no runtime to smoke; its
`validation.md` records the review passes instead of `scripts/verify.ps1` output. The carve-out is
stated in [rpiv-workflow.md](../docs/rpiv-workflow.md).
