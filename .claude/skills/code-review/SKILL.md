---
name: code-review
description: Runs the mandatory two-pass review before a commit — read every changed file end to end yourself, then spawn the code-reviewer agent on the diff. Use before every commit, and after any sub-agent reports work complete.
---

# Code Review — two passes, both mandatory

**Neither pass substitutes for the other.** This is the highest-yield step in the loop and it is not optional. Pass 2 reliably catches things pass 1 misses, because an author cannot see what they assumed.

## Pass 1 — read every changed file, end to end, yourself

```powershell
git status --short
git diff HEAD          # HEAD, not a bare `git diff` — staged files are invisible to that one
```

Then **open and read each changed file in full** — not the diff hunks, the whole file. A diff hides the context that makes a change wrong: the method it now duplicates, the invariant three lines up, the parameter nobody passes any more.

Look for:

- [ ] Over-mocking — tests that assert wiring and would pass if the behaviour broke
- [ ] Brittle assertions — log text, whole error sentences, exact collection ordering with no deterministic sort
- [ ] Copy-paste errors between near-identical blocks, especially a duplicated test with an un-updated expectation
- [ ] Missing edge cases the plan called for — the illegal transition, the unauthenticated request, the empty result
- [ ] Dead code, unused parameters, unreachable branches
- [ ] Comments that no longer describe the code, or that never earned their place
- [ ] Claims carried over from a sub-agent's report that you have not verified yourself
- [ ] Secrets or PII in a log line; an identifier trusted from a request body
- [ ] **A request DTO accepting a field the server owns** — `ReporterId`, `Key`, `Id`, `CreatedAt`, or `Status` on an update contract. Read the contract, not just the handler: unknown JSON properties are discarded silently, so an over-posted field leaves no trace to notice
- [ ] **`FromSqlRaw`** — and, if present, where its argument came from → `CLAUDE.md` rule 10
- [ ] A paged query with no unique tiebreaker
- [ ] An exception that can be logged twice on one path

Note anything you fix during this pass. Do not skip to pass 2 because the tests are green — green tests are evidence about the tests, not the code.

## Pass 2 — spawn the reviewer

Fresh context, no authorship bias:

```
Agent(
  subagent_type: "code-reviewer",
  model: "sonnet",              // explicit, always — never inherited
  prompt: "Review the working diff in this repository against its documented
           standards. Run `git diff HEAD` to see the change — staged files do
           not appear in a bare `git diff`, so that would show an empty diff at
           exactly the moment this review matters. Read CLAUDE.md,
           docs/coding-standards.md and docs/architecture.md first — several rules
           here deliberately contradict mainstream .NET defaults. Report findings
           ordered by severity, and state plainly whether anything should block
           the commit."
)
```

`sonnet` is correct here: review is read-heavy and cheap to verify, which is exactly the delegation profile in `docs/rpiv-workflow.md`. Pass `model` explicitly on every spawn — inheriting from frontmatter is the usual source of a stray weaker model.

## Acting on the findings

The reviewer grades each finding **Blocker**, **Should fix**, or **Nit**, and prints a `Checked:` line naming what it actually read to confirm the claim. Use both:

- **Blockers** are non-negotiable if they survive verification. Do not commit over one.
- **A thin or hand-wavy `Checked:` line is the tell.** That is the finding to verify hardest — it is where an unsubstantiated claim would show up.
- **`unverified` or `judgement` labels are invitations to think, not instructions.** Weigh them; the reviewer is telling you it could not close the loop.

Do not implement suggestions reflexively. For each finding:

- **Verify it against the code.** A reviewer without conversation context can misread intent, and a confident wrong finding is still wrong.
- **If it is right, fix it** and note what changed.
- **If it is wrong, say why** — in your summary to the user, not silently. Quietly dropping a finding that was actually correct is the expensive failure mode here.
- **If it is unclear, ask.** Do not guess at what a finding meant and change code on the guess.

Performative agreement is worse than disagreement. So is blind implementation.

## Then

- Docs reconciled, if this commit closes the unit of work — once, here, not per slice. → `CLAUDE.md` rule 7
- `scripts/test.ps1` clean, with counts recorded.
- `validation.md` written from real evidence — see `docs/rpiv-workflow.md`.

Only then commit.

## When this applies

Every commit. And **especially** after a sub-agent reports work complete: *"implemented and tested"* is a claim, not evidence. Sub-agent output gets this treatment more strictly, not less.
