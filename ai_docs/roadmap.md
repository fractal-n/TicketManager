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

**The numbers below are positions, not reservations.** A unit's actual key comes from the directory
listing in `ai_docs/` when the work starts — `.claude/skills/rpiv/SKILL.md` takes the highest existing
key and adds one. **TM-009, the UI, is the one that might be skipped**: if it is, the next unit
created takes its key and everything below shifts up by one. Follow the directory, not this list, and
renumber here when it happens.

That is not hypothetical — **it has now happened twice, to the same unit.** The React UI was TM-007
until the Scalar documentation gap was measured and took the slot ahead of it, then TM-008 until
end-to-end verification did the same. Being passed over twice is itself the signal: each time, the
unit that overtook it could be finished with evidence, and this one cannot.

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
`GET /api/v1/users` was already in the endpoint map, puts a real query behind auth, and feeds TM-009's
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

### TM-007 — Publish the API documentation Scalar renders ✅ done

`GenerateDocumentationFile` on `WebApi` and `Application`, all twelve handlers widened from
`private static` to `internal static`, the editorial pass across every `///` the document reaches, two
schema transformers, and `OpenApiDocumentTests`.

Ended as specified: `/openapi/v1.json` went from **0 of 12 operations carrying a `summary` and 0
carrying a `description` to 12 and 12**, and from 0 of 10 query parameters described to 10. The
document grew 21,913 → 34,517 bytes. **182 tests, up from 174.** No migration.

*(Recorded as 180 until TM-008 counted them. Nothing in `src/` or `tests/` changed in between, so the
figure was wrong when written — a `[Theory]` reports one line per case, and the summary line is the
count, not the number of methods.)*

**The three named causes all held**, and the second `.csproj` switch is the one worth remembering: the
generator reads *this* project's syntax trees, which needs documentation mode on, but for a
*referenced* project it reads the compiled `.xml` fed in as an `AdditionalFile` by the OpenApi
package's own target. Two mechanisms, one switch each — proven by breaking each separately and
watching a different half of the document go blank.

**Its real yield was two defects the roadmap had not measured**, both found by reading the served
document rather than the code:

- **The `PATCH` body published as four `required` properties with empty `{}` schemas** — the exact
  opposite of the absent-means-untouched contract [architecture.md](../docs/architecture.md)
  § Contracts promises. Once a custom converter owns a type, `System.Text.Json`'s schema exporter has
  nothing to introspect, so `Patched<T>` had no shape at all, and its non-nullable struct properties
  all landed in `required`. Fixed by `PatchedSchemaTransformer`, in `WebApi` for the same reason the
  converter is — a published schema is a wire format.
- **The roadmap's own prescribed fix for the parameter casing was not available.**
  `[FromQuery(Name = "q")]` needs a `Microsoft.AspNetCore` assembly in `Application`, which
  `ApplicationLayerTests` fails the build on. An operation transformer does it instead.

**`<para>` turned out to be the whole cause of two separate symptoms**, not one: it leaked source
indentation into the description *and* stripped `<c>`/`<b>` to bare text. The same prose outside a
`<para>`, with blank `///` lines between paragraphs, publishes `<c>` as Markdown backticks. That is now
a rule rather than a workaround.

**The editorial half behaved as predicted and cost the most.** Three false claims were caught in this
repository's own new prose — an endpoint called the only anonymous one when `/health` and `/alive` are
too, a `Backlog`-to-`Done` path called two requests when the table makes it four, and a page-count
formula wrong by one on any remainder. Each compiled and would have published as authoritative. **A
`///` is production text now**, which is a new section in
[coding-standards.md](../docs/coding-standards.md) along with the audience rule, the `<summary>` and
`<remarks>` split, and why `CS1573` is suppressed in `WebApi` but deliberately left on in
`Application`.

Two lessons about the tooling, both of which made a green reading meaningless before they were found:
**`verify.ps1 -Paths` silently drops `BodyContains` and `BodyExcludes`**, degrading every probe to a
status-code check, and **`/openapi/v1.json` is the one endpoint here that serves indented JSON**, so
the compact `'"key":"TM-11"'` needle form every other probe uses matches nothing against it. Both are
in [development-guide.md](../docs/development-guide.md) and the run-and-verify skill.

**Out, as planned:** `Domain` and `Infrastructure`. The roadmap's stated reason was wrong — `IssueType`,
`IssueStatus` and `IssuePriority` are Domain enums and *do* appear in `components.schemas` — but the
conclusion stands on a better fact: those enums carry no `///` at all, so enabling Domain would emit an
XML file with nothing in it.

### TM-008 — End-to-end verification ✅ done

The first unit whose subject is the **system rather than a feature**. Every unit so far proved its own
queries against real Postgres, which is what `scripts/verify.ps1` is for. Three things no single unit
could cover, because each one only becomes checkable once the others exist:

- **A cold clone.** `CLAUDE.md`'s opening claim is that this repository supplies every piece of context
  a fresh Claude Code install needs, with no MCP servers and no external services. **That claim has
  never once been executed.** Clone into an empty directory on a machine with only Docker and the .NET
  SDK, run `scripts/up.ps1`, and find out. Note what is being proven: not that a machine needs nothing
  installed, but that nothing *outside the repository* — no key to generate, no service to register, no
  file to hand-copy — stands between a clone and a running stack.
- **One narrative journey**, carrying state from step to step: log in, take the token, search, read the
  board, create an issue, transition it, assign it, then read its activity and find the transition with
  the right actor. `verify.ps1` fires sixty-odd *independent* probes; not one of them feeds the next, so
  a value that survives a single request but not a sequence is invisible to all of them. It belongs in
  `_probe.ps1` beside `Test-KeyContinuity`, for the reason those functions exist — a row in the probe
  table cannot express a chain.
- **A docs sweep against the built system, across all three surfaces documentation lives on.** This is
  the highest-yield item and it is not speculation: TM-002 found four broken contracts `docs/`
  described, TM-003 another four, TM-004 three more. **Three of seven units found documentation that
  could not have worked**, and TM-007 found a fourth kind. Nothing has ever checked all of it at once.
  - **`docs/`** — every command run, every endpoint in the map probed, every claim checked.
  - **The Scalar page** — every endpoint still carrying a `summary` and a `description`, every
    parameter still described, prose still in `<remarks>` rather than swelling a `<summary>`. TM-007
    established this and left `OpenApiDocumentTests` behind; the sweep is what catches it having
    rotted since, which a test asserting mere presence cannot. **Read the prose for truth, not
    presence** — TM-007's own review caught three false claims in freshly written `///` text, and a
    published claim is read as authoritative by every consumer of the API.
  - **Inline `//` comments** — read for accuracy, not for style. A comment stating a constraint the
    code no longer has is worse than no comment, because it is trusted, and nothing in the toolchain
    can see it. `coding-standards.md` § Comments says a comment earns its place by stating something
    invisible at that line; this is where that claim gets audited against six units of accumulated
    prose.

Ended as specified: a clone with no prior state booted and answered `/health`; the journey completes
with each step consuming the previous one's output; and every command, endpoint, published
description and inline claim was checked against the code rather than read. **182 tests** — the
suite already held 182 and this file said 180. No migration.

**The cold clone proved the claim, and found two things reading could not.** The commit-identity
trap in [development-guide.md](../docs/development-guide.md) fired live — the clone's
`git config user.email` was the machine's work address, in a public repository. And the machine's
NuGet mirror **hid a real advisory**: `NU1903` on `Microsoft.OpenApi` 2.0.0 appeared in the Docker
build and not in a host `dotnet restore`, because the mirror carries no advisory database. Nothing
leaked — there is no NuGet lock file to record a feed the way `package-lock.json` once recorded an
npm host — so the risk was a *silenced warning*, not a disclosure. Pinned to 2.7.5.

**The journey is the sixth function in `_probe.ps1` and the first that is a sequence.** Breaking one
link on purpose is what makes it worth having: with a hard-coded actor in `TransitionAsync`, step 9
went red while **all sixty independent probes stayed green** — including the activity probe, which
asserts the field and the new value and never the actor.

**The sweep found eight things and two non-things.** The sharpest was a published contradiction:
`Patched<T>`'s schema promised `null` clears a field while `title` and `priority` answered `400`,
because **only the `<summary>` reaches the component schema** and the qualifying `<remarks>` never
did. `GET /api/v1/projects` was documented, absent, and recorded nowhere — the "neither true nor
listed" case this unit exists to catch. Two reported findings were **rejected on checking**, which
is the half of delegation that matters.

**Its largest change was not planned.** A comment-accuracy sweep that *added* comment volume is a
sweep that missed the point, and the diagnosis was that `CLAUDE.md` rule 5 constrained the **kind**
of comment and never the **amount** — so every over-long block passed it. `src/` went from **628
`//` lines (15.2%) to 324 (8.5%)** with no block over four lines and not one code token changed. The
ceiling is now in rule 5, in [coding-standards.md](../docs/coding-standards.md), and in the
`code-reviewer` agent, which must count and report the number.

**Out:** load testing, failure injection, anything under production hardening — those are
[architecture.md](../docs/architecture.md) non-goals, and findings there would be things you then decide
not to fix.

**On the docs sweep and unbuilt features:** `docs/` is allowed to describe a feature ahead of its
implementation, and which parts are still specification is recorded here and nowhere else —
[rpiv-workflow.md](../docs/rpiv-workflow.md) § Docs are reconciled once. So the sweep checks that every
*implemented* claim is true and that every unimplemented one is listed in this file. A claim that is
neither is the finding.

**It does not need the UI**, which is what its independence was for. The journey covers the API alone
and loses nothing but the UI half — see TM-009 below, which inherits that half.

### TM-009 — React UI ✅ done

Vite + React + TypeScript in `ui/`, the four screens from `mockups/`, `styles.css` copied rather than
reinterpreted, the auth flow including sign out and the dev-only switcher, cross-column drag as a
plain status transition, and a favicon. The API now serves the built bundle from `wwwroot` on the same
port, so **one origin and no CORS policy anywhere**.

Ended as specified: `scripts/up.ps1` alone serves the app at <http://localhost:8080/>; a card dragged
Backlog→Todo→InProgress persists with the activity row crediting the signed-in user. **185 tests, up
from 182**, plus 5 new `verify.ps1` rows, a 16th `_probe.ps1` function, and 3 Playwright specs. No
migration.

**Out, as scoped:** within-column reordering — no rank field, deliberately.

**Its deferral reason was dissolved rather than accepted.** The unit was passed over twice because "a
UI's exit criteria live in a browser… this one would have ended in a checklist for a human to work
through". Playwright is what changes that: the browser evidence is now pasted text like every other
unit's, and the by-eye residue is two lines rather than a page.

**The claim that `Test-NarrativeJourney` would be *extended* was wrong, and it mattered.** That
function is PowerShell over `HttpClient` with no seam a browser can enter, so nothing in the UI
journey reuses it as code. What is reused is the narrative — the same ten step names, the same value
carried from each step to the next, the same terminal assertion on the activity actor — so the two
outputs read as one journey in two runtimes. Recorded here because a reader who trusts the old
sentence will go looking for an extension that does not exist.

**Its real yield was three failures a status code cannot see**, all measured by breaking the code and
watching a probe go red:

- **`UseStaticFiles` below `UseRouting` serves nothing, silently.** `WebApplication` inserts routing at
  the head of the pipeline unless it is called explicitly, and static-file middleware skips any request
  that already matched an endpoint — so the SPA catch-all claimed every asset and each one answered
  **`200` carrying `index.html`**. The page renders blank. All sixty-odd status-code rows in
  `verify.ps1` stayed green; only `Test-SpaAssets`' body check saw it. A missing favicon fails the same
  way.
- **A one-segment fallback pattern answers `401`, not `404`.** With `MapFallbackToFile("{path}", …)`,
  `/issues/TM-7` matches no endpoint at all and the authorization fallback policy takes it — the TM-004
  defect surfacing in a third place. `/board` stayed green throughout, which is why the two-segment
  probe is not redundant.
- **The DOM and the network both lie about a drag.** With `actorId` hard-coded to Bob in
  `TransitionAsync`, journey steps 1–8 all passed — the card visibly moved and the `POST` returned
  `200` — and only the out-of-band read of the activity row caught the audit trail crediting the wrong
  person. Measured against the suite too: that break reds **1 of 185 tests and 0 of the 76 Application
  tests**, because that tier mocks the repository.

**A fourth, found by eye after the unit closed, and inherited from the mockups.** `.app` declared only
`grid-template-columns`, so its two rows were implicit and auto-sized — and `min-height: 100vh` then
made `align-content: stretch` split the leftover viewport space *equally* between the topbar's row and
the body's. On a 1440px-tall window that put **347px of dead space** under a 48px topbar. Invisible at
720px, where the content already overflows and there is no leftover to split, which is exactly why it
survived every run. `grid-template-rows: auto 1fr` fixes it, in `mockups/styles.css` as well as the
copy — the bug was in the reference, not the port. Guarded now by a `hosting.spec.ts` case at a
deliberately tall viewport, watched failing at `Expected 0, Received 564` first.

**And one real UI bug that only a real drag could have found.** `mockups/styles.css` sets
`align-items: start` on `.board` and bounds no height — fine for a hand-written page holding three
cards. With the issues `verify.ps1` accumulates on purpose, Backlog grew without limit, the page became
several screens tall, and the four shorter columns sat off the bottom of the viewport with nowhere on
screen to drop onto. The columns now scroll instead of the page. No DOM assertion would ever have
prompted that.

Lessons are in [architecture.md](../docs/architecture.md) (a new § The UI, plus the anonymity-by-
position correction), [development-guide.md](../docs/development-guide.md),
[testing-guide.md](../docs/testing-guide.md), [ops-runbook.md](../docs/ops-runbook.md) and
[coding-standards.md](../docs/coding-standards.md).

## The live demo slice — TM-010 Comments, then TM-011 Labels

**Not scheduled. Do not implement either without being asked.** They are held back so the workflow can
be shown end to end on a real feature rather than narrated. They carry numbers and scope here so a demo
session reads its boundary instead of inventing one under time pressure — that is what this file is
for — and numbering them does not schedule them.

Both are specified in [architecture.md](../docs/architecture.md), which stays the authority on the
entities and endpoints. What follows is scope, not design.

### TM-010 — Comments

`Comment`, `ICommentRepository`, `CommentService`, and the four endpoints already in the map:
`GET`/`POST /issues/{key}/comments`, `PATCH`/`DELETE /comments/{id}`. One clean pass through four
layers with no cross-cutting change — which is exactly why it is the one to demonstrate on.

Ends when: a comment survives a round trip, and **a second user cannot edit the first user's comment.**

**It gives `403` its first producer, and that falsifies a written claim.**
[architecture.md](../docs/architecture.md) § Contracts states that `403` cannot occur because
authentication is the entire boundary, while § What authorisation actually enforces names author-only
comment editing as the one specified exception. Both cannot stay true. The unit has to settle what a
non-author's edit actually answers — `403`, or `404` to avoid confirming the comment exists — and
reconcile § Contracts, the Notes below, and the `code-reviewer` agent's Security block in the same
commit. **Do not discover this mid-implementation**; it is the one decision in Comments that is not
mechanical.

**Out:** threading, mentions, reactions, edit history. A comment has one author and one body.

### TM-011 — Labels

`Label`, the `IssueLabel` join table, `GET /labels`, and the `label` filter on `GET /issues` — which
TM-006 shipped as a documented parameter with no producer, so this is where it acquires one.

Ends when: `scripts/migrate.ps1 add` generates a migration, **it applies to a database that already
holds rows**, and `?label=` filters instead of being silently ignored.

**This is the only unit on the roadmap that forces a second EF migration, and that is worth more than
the feature.** `InitialSchema` is still the only migration this repository has ever had, so applying
one to a populated database has never happened here. Everything in
[.claude/skills/db-migration/SKILL.md](../.claude/skills/db-migration/SKILL.md) — the add, review, apply
and recover loop — is written and unexecuted, which is the precise shape of finding that TM-002, TM-003
and TM-004 each turned up elsewhere. `CLAUDE.md` also puts migrations at the top of the effort ladder
as a place where a mistake is silent; that claim is untested here.

**So if only one of the two is ever built, build this one.** Comments proves the workflow on
comfortable ground; Labels proves the part of it that has never run.

**Out:** label colours as anything but a stored string, per-project label sets, renaming cascades.

## Notes carried forward

This is the **single** place recording which documented behaviour is still specification rather than
observation. `CLAUDE.md` sends every session here before it starts a unit, so status lives here and
nowhere else — `docs/` carries no status markers, deliberately. Seven files repeating what one file
already says is how the two drift apart.

- **The React UI and end-to-end verification were swapped**, so verification took the TM-008 key and
  the UI moved to TM-009. Recorded here as well as in both sections, because a reader who arrives via
  a directory listing sees `TM-008-end-to-end-verification/` and needs to know that is deliberate
  rather than a misfiled unit. Both are now done and the reassessment is closed. Note retired.
- **Browser evidence is agent-readable from TM-009 on, for the app but not the dashboard.**
  `scripts/e2e.ps1` drives Chromium headless and prints one line per step, so a UI claim is now pasted
  text like any other. **The Aspire dashboard remains human-only** — it has no query API, so that
  asymmetry is permanent and any claim about it still needs a person. Two by-eye items are open below.
- **`code-reviewer` resolves as a `subagent_type`.** Confirmed in TM-002. Note retired.
- **OTLP reaches the dashboard and renders.** Confirmed by eye at the close of TM-003, which is the
  only way it can be: the dashboard is a browser UI with no query API, so an agent can prove the
  export is wired and never that a span appeared. Note retired — but the asymmetry is permanent, so
  any future claim about the dashboard needs a human to make it.
- **The dashboard renders traces.** Confirmed by eye at the close of TM-007, after a `verify.ps1` run
  — the only way it can be, per the permanent asymmetry above. Note retired.
- **All eight script contracts are now proven.** `e2e.ps1` arrived in TM-009. Measured directly: every
  spec green exits `0`; a dead base URL exits `1` and *names the cause* rather than timing out inside
  the browser; a `-Grep` matching nothing exits `1`, which is what shows the exit code propagates
  through `npx`. A failing spec was seen red twice while proving the journey can fail. Exit codes were
  measured directly rather than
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
- **The dev bearer token reaches the `Listening` line, and Scalar pre-populates it.** The first was
  confirmed in TM-004, the second by eye at the close of TM-007 — the API browser is authenticated on
  open. Note retired.
- **Scalar renders TM-007's prose as intended.** Confirmed by eye at its close: a one-line label above
  a body rather than one enormous heading, the `PATCH` body as four optional typed fields rather than
  four required blobs, and the search parameters as `q`/`type`/`status`. `OpenApiDocumentTests` and
  `verify.ps1` hold the document's *content*; this was the rendering half, which no agent can see.
  Note retired.

  **All three of this file's standing browser debts closed in one sitting**, which is the lesson worth
  keeping: they accumulate because each one is individually too small to justify asking, and they clear
  in two minutes together. A unit that leaves one behind should say so here rather than assume the next
  session will notice.
- **TM-009 leaves two by-eye items, and says so rather than assuming.** `scripts/e2e.ps1` proves the
  favicon is *served* with the right content type; it cannot prove the browser drew it in the tab. And
  it proves a drag moves a card and persists the transition; it cannot say the drag *feels* like one.
  Everything else about the UI is machine-checked. Visual fidelity beyond those two is deliberately not
  a criterion — the UI is functional rather than finished, on purpose.
- **`/openapi/v1.json` serves indented JSON**, alone among the endpoints here — every API response is
  compact. A `verify.ps1` needle written in the usual `'"key":"TM-11"'` form matches nothing against
  it and the probe passes anyway, because the status code is still `200`. Cost a false red in TM-007
  before it was spotted.
- **`GET /api/v1/projects` is listed in the endpoint map and has no producer.** Found by TM-008's
  sweep, and it was the one gap recorded nowhere — `/labels` and the comment routes at least had a
  unit naming them. It has no unit and no caller: the board response already carries `projectKey`.
  The map now marks every producerless route with `*`.
- **The `label` filter is listed on `GET /issues` and has no producer**, in the same spirit as `403` and
  `422` above — but it differs in one way worth knowing: an unknown query parameter is **discarded**
  rather than refused, so `?label=bug` returns *unfiltered* results instead of a `400`. It acquires a
  producer in TM-011. `verify.ps1` probes the current behaviour, so the gap is observed rather than
  assumed — and that probe is what will fail, correctly, on the day Labels ships.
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
- **`422` is listed in the status-code contract and has no producer, ever.** Every boundary rejection
  answers `400`. Seeing a `422` from this API means something was added without
  [architecture.md](../docs/architecture.md) § Contracts being updated.
- **`403`'s single producer is now settled, ahead of TM-010 rather than inside it.** This note used to
  say the Comments slice had to decide whether a non-author's edit answers `403` or `404`. Decided:
  **`403`**, covering **edit and delete** symmetrically, with **no admin override**. Settling it early
  was the right call twice over, because two of the three open points were contradictions in `docs/`
  rather than open questions — `User` has no role field at all, so the mockups' "admin may delete any"
  was unimplementable as written. § Contracts, § What authorisation actually enforces, the
  `code-reviewer` Security block and `mockups/issue-detail.html` were reconciled together. **TM-010
  implements this decision; it does not reopen it.**
- **`scripts/verify.ps1` accumulates issues, on purpose.** Each run creates about nine — one probe,
  five in the concurrency burst, two in the key-continuity check, one in the narrative journey — so
  `TM-13` onward grows across runs and the keys in one `validation.md` will not match the next. A run
  whose created keys are *not* new is the finding.

  Every mutating probe either **restores** the state it changed or **owns** the row it changed, which
  is what keeps the status codes stable. The journey is the only one in the second category: it
  transitions and assigns the issue it just created and leaves it `InProgress`, so each run adds one
  card to that column. Restoring a row it created would prove nothing the create did not.
- **A unit's own commit hash cannot be recorded in that commit.** TM-001's entry cites one because a
  later commit added it. `git log --grep TM-002` is the reliable way to find a unit's work.
