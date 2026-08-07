# Coding Standards

Rules you follow while writing code. For *reading* logs and diagnosing failures, see [ops-runbook.md](ops-runbook.md).

## Simplicity — KISS and YAGNI

**Build the simplest thing that satisfies the requirement in front of you, and build nothing the requirement did not ask for.**

Two acronyms every reader already knows, written down anyway, because AI-generated code fails them in one specific and predictable direction: **it generalises early.** An interface with a single implementation and no test double, a `Repository<T>`, an options record with one caller, a strategy pattern over a two-arm `switch`, a cache nobody measured — each looks like foresight and is a bet on a future this project's roadmap does not contain. The cost is not the code; it is that every later reader pays to understand an abstraction that never earned itself.

The test, applied at the moment you reach for something:

> **KISS** — is there a shorter version a reader understands on the first pass? Take it.
> **YAGNI** — name the caller that needs this **today**. If you cannot name one, do not build it.

| Reaching for | Write instead |
|---|---|
| An interface with one implementation and no test double | The concrete class. Extract the interface when a second caller or a mock appears |
| A generic base class or `Repository<T>` | The specific repository this feature needs |
| A configuration key nothing reads yet | A constant |
| A new abstraction to avoid duplicating three lines | The three lines. Duplication is cheaper than the wrong abstraction |
| A parameter, overload or flag "for later" | Nothing. `git` remembers the idea; the signature does not have to |
| A `try/catch` for a condition that cannot occur | Nothing — already banned under [Errors and validation](#errors-and-validation) |

### What this rule does *not* license

This is the half that matters, because YAGNI is the easiest principle to point at something deliberate and call it waste. **None of the following is speculation — each is a settled requirement with its reasoning recorded**, and a session that deletes one has misapplied this section:

- **The four layers.** They are deliberately *not* the simplest thing. [architecture.md](architecture.md) accepts "a change often touches four projects instead of one" knowingly, because demonstrating structure is part of this project's point. Simplify *within* the architecture, never by collapsing it.
- **Repository interfaces.** They have a caller today: [testing-guide.md](testing-guide.md) requires Moq'd repositories because no test may touch a database.
- **The unique tiebreaker on every paged query, the explicit transition table, explicit EF configuration.** Each exists because a specific failure is otherwise invisible — non-deterministic paging, an unlisted transition, a Postgres identifier folded to lower case.
- **Comments and Labels, specified and unimplemented.** Deliberately held back as the live-demo slice, not forgotten.

The distinction is simple: YAGNI applies to a future **you are imagining**. It does not apply to a requirement someone already wrote down and explained.

## Async

**Async only where real I/O happens** — EF Core and HTTP — always taking a `CancellationToken`. The `Domain` layer has zero `Task`-returning methods.

The reasoning matters, because "no async" and "async everywhere" are both tempting and both wrong. `await db.Issues.ToListAsync(ct)` is not more complex than `db.Issues.ToList()` — one keyword, no callbacks, no threading code — so a blanket ban buys no simplicity. It is also unreachable: test frameworks, `WebApplicationFactory` calls, and OTLP exporters are async-only, so "sync app, async tests" ends up *less* consistent than async throughout. What is actually objectionable is gratuitous async, and that is banned by name.

**Banned:**

| Pattern | Why |
|---|---|
| `async void` | Exceptions cannot be caught; crashes the process |
| `Task.Run` for fake parallelism | Moves work to another thread pool thread and waits — pure overhead in ASP.NET |
| `.Result`, `.Wait()`, `.GetAwaiter().GetResult()` | Blocks a request thread; hides exceptions inside `AggregateException` |
| `async` wrappers whose body is `return Task.FromResult(x)` | Allocates a state machine to do nothing |
| `ConfigureAwait(false)` in application code | No synchronisation context in ASP.NET Core; noise |
| Fire-and-forget without an explicit, commented owner | Unobserved exceptions; work silently lost on shutdown |

**`CancellationToken` discipline:** pass it as the last parameter, thread it from the endpoint to EF, and stop. Do not invent overloads that omit it, and do not add it to synchronous domain methods to look consistent.

## Logging

Designed for an **agent** to read, not a human on an on-call rota. That single fact sets the bar: a failure must be diagnosable *from the log alone*, without re-running under a debugger, because re-running is the expensive step of an automated fix loop. There is no debugger available to an agent — a missing log line is not an inconvenience, it is a full rebuild-and-rerun cycle.

The counter-pressure is that every line an agent reads costs context tokens. So the target is **enough state to reconstruct the failure, and nothing more.** Not minimal logging; sufficient logging.

### What to log, by layer

| Layer | Logs | Level |
|---|---|---|
| **Endpoints** | One outcome line per request: method, route, status, `ElapsedMs`. **From middleware, not handler code** — see below | Information |
| **Application services** | Business outcome with `ElapsedMs`; the branch taken at any decision a bug could hide in | Information / Warning |
| **Domain** | Nothing. No `ILogger` dependency at all | — |
| **Infrastructure** | Failures only, with the full exception and the inputs that produced it | Error / Warning |

**The per-request outcome line comes from `UseSerilogRequestLogging()` in `Program.cs`, not from handlers.** This is why `docs/snippets/endpoint-group.cs` injects no `ILogger` and contains no logging call — and it is deliberate rather than an omission in the exemplar. Method, route, status, and elapsed time are all available to the middleware, so writing them per handler would be identical boilerplate in every endpoint and would double the line on any request that also logs a business outcome. **Do not add an `ILogger` to an endpoint handler.** If a request needs more than the middleware line, the extra context belongs on the Application-layer line, where the business outcome already is.

### Rules

**Structured templates only.**

```csharp
// Queryable in the dashboard, aggregatable, filterable.
_logger.LogInformation(
    "Transitioned {IssueKey} {FromStatus}→{ToStatus}, ElapsedMs: {ElapsedMs}",
    issue.Key, from, to, elapsed);

// Never — an interpolated message cannot be queried, which defeats shipping OTLP at all.
_logger.LogInformation($"Transitioned {issue.Key} to {to}");
```

**Log an exception exactly once, at the layer that handles it.** Log-and-rethrow is banned outright. It triples volume, makes an agent read the same stack three times, and hides which layer actually owned the failure. Catch, log with context, translate to `ProblemDetails` — once.

**Pass the exception object, never `ex.Message` alone.**

```csharp
// ✅ full stack and inner exception preserved — the cause is usually in the inner
_logger.LogError(ex, "Failed to transition {IssueKey} to {ToStatus}", key, toStatus);

// ❌ discards the stack and the inner exception, which is where the real cause lives
_logger.LogError("Failed to transition: {Error}", ex.Message);
```

**Every error line carries what is needed to reproduce it** — the identifiers (`IssueKey`, `UserId`, `ProjectKey`), the attempted operation, and the real exception.

**Log successful status transitions and assignment changes at Information.** This is a deliberate exception to the general "no success logs" rule: those two mutations are simultaneously the audit trail and the debugging trail, and they are where the interesting bugs live.

**Never log:** passwords or password hashes · JWTs · full request or response bodies · comment text. Comment bodies are user content: bulk with no diagnostic value.

**The one token exception** is the `Listening` startup line, which prints a ready-to-paste dev bearer token. It is deliberate and it is the *only* place a token may be logged: it is inside an `IsDevelopment()` check, it signs against the committed local-only key, and it is what removes re-authentication from the loop entirely. Never log a token on a request path, never in any other environment, and **strip that line from any log excerpt copied into an artifact** — see [ops-runbook.md](ops-runbook.md).

### The console JSON shape is a contract, not a preference

The console sink writes a hand-written `ExpressionTemplate`, not Serilog's recommended
`CompactJsonFormatter`. That looks like a gratuitous deviation and is not: compact format emits the
level as `@l` and **omits it entirely for Information**, so `'"Level":"Error"'` and
`jq 'select(.Level=="Error")'` — the two commands [ops-runbook.md](ops-runbook.md) tells you to
run — would match nothing, silently, forever. `TraceId` and `SpanId` are top-level for the same
reason: the diagnostic loop reads a `traceId` off a `ProblemDetails` response and filters the log
with it.

So the field names are consumed by documented commands. Changing the formatter means changing
`ops-runbook.md` in the same commit, or the log stops answering the questions it exists to answer.

### Startup logging

The rules above are request-scoped, but the highest-frequency local failure has no request at all — Postgres not ready, a migration that will not apply, malformed config, a bound port. Log the boot sequence as discrete structured lines:

| Stage | Carries |
|---|---|
| Configuration loaded | environment name, config sources read |
| Database reachable | host, database, attempt count, elapsed |
| Migrations applied | **each migration by name**, or "already current" |
| Seed complete | user count, project key, issue count |
| Listening | bound URLs, dev bearer token |

Naming each migration is the point: *"migration failed"* is not diagnosable, *"`AddIssueLabels` failed"* is. Any stage that throws logs the exception **with its stage name** before the process exits, so the last line always identifies where boot stopped.

### EF Core SQL logging

An **environment variable override**, off by default: `Logging__EfSql=true` in compose, then `docker compose up -d api`. It must not live only in `appsettings.Development.json` — that file is baked into the image at build time, so toggling it there costs a rebuild. Compose has to *declare* the variable for a host-set value to reach the container at all.

**Off means silent, not Warning.** EF queries `__EFMigrationsHistory` before that table exists and logs the expected miss at Error, so a Warning floor puts two Error lines into every clean first boot — which is worse than noise. A log where Error lines are routinely fine is a log whose Error lines nobody reads. Command logging is far too noisy to read routinely but is precisely the diagnostic for a LINQ expression that will not translate, so it has to be flippable in seconds. Symptom-to-toggle mapping is in [ops-runbook.md](ops-runbook.md).

## Comments

**Keep them to a minimum. Write self-explanatory code. Only comment non-obvious logic.**

That rule alone is too vague to act on, and AI-generated code drifts toward narration by default, so here is the concrete test:

> Write a comment when the code's correctness depends on something **not visible at that line** — an ordering constraint, an external contract, a default that surprises, or a consequence of *not* doing something. If a reader could derive it from the code in front of them, the comment is noise.

Comments that earn their place:

```csharp
// Increment inside the same transaction as the insert; a read-then-write across
// two round trips produces duplicate keys under concurrent creates.

// Unique tiebreaker — Priority is not unique, so paging without this silently
// repeats and skips rows across pages.

// An unconfigured Moq repository returns null, which the service reads as
// "issue not found" — happy-path tests must set the return up explicitly.
```

Each states a constraint or consequence the surrounding code cannot show: a correctness requirement invisible at the call site, a failure mode of the obvious alternative, and a non-obvious default with what it obliges the caller to do.

**Banned:**

| Anti-pattern | Example |
|---|---|
| Tour-guide narration | `// Loop through the issues and update each one` |
| Restating the signature | `// Gets an issue by key` above `GetIssueByKey` |
| Tombstones | `// Removed the old validation here` |
| Provenance | `// Added for TM-004` — that is what git blame is for |
| Section banners | `// ===== VALIDATION =====` |
| Anything describing current line-by-line behaviour | wrong after the next edit |

**Why this is economic, not stylistic.** A comment is read by every agent on every read of that file, forever. A 40-line explanatory header on a 60-line file permanently doubles the cost of touching it — the same asymmetry that caps `CLAUDE.md` at 150 lines. Verbosity here is not untidiness, it is a recurring tax.

### A correct "why" can still be too long

The test above decides *whether* to write a comment. It says nothing about *how much*, and that is the gap this codebase actually fell through — every over-long block here passed the why-not-what rule and was still three times the length it needed. Four defaults:

- **One line beats a paragraph.** A `//` block over **four lines** needs a reason to be that long.
- **Say it once.** A rule that lives in `docs/` gets a pointer (`-> docs/coding-standards.md § Security`), never a restatement.
- **Do not narrate your own reasoning.** How a conclusion was reached, what was measured, which alternatives lost — that is `ai_docs/`. The file keeps the conclusion.
- **Do not annotate the fix.** A comment explaining what was just corrected is a tombstone; git holds it.

**The bar:** `//` lines under **10%** of a file, counted with `grep -cE '^\s*//[^/]'`. Above that, cut or justify.

Two things the number does not cover. It is meaningless **below about 50 lines** — a three-line comment in a twelve-line file is 25% and probably right — so on a small file the four-line block rule is the only one that applies. And it does not apply to `///` at all: that is published output, measured by whether the served document is complete.

### XML doc comments are published, and only under six conditions

**A `///` comment is the one place to be generous** — endpoint handlers and the request/response records in `Application` — because it becomes the prose Scalar renders. Never on private helpers, where it costs tokens and produces nothing.

That was written before any of it was true. Until TM-007 every `///` in this repository was dead text: `/openapi/v1.json` served 12 operations with **zero** summaries and **zero** descriptions. Six things have to hold — the first four measured by changing one and re-reading the served document, the last two found by TM-008 the same way:

1. **`GenerateDocumentationFile` is set in `WebApi` *and* `Application`**, for two different reasons. C# parses `///` into the syntax tree only while documentation mode is on, which is what the WebApi switch buys. The generator cannot see a referenced project's syntax trees at all, so `Application`'s compiled `.xml` is fed in as an `AdditionalFile` by the OpenApi package's own target — which takes it **only from a `ProjectReference`**, transitive ones included. **Enabling only `WebApi` publishes schema prose and no operation prose, which looks complete and is not.**
2. **A handler is `internal`, not `private`.** The generator walks the semantic model and cannot reach a private method. `internal` is enough.
3. **One line in `<summary>`, everything else in `<remarks>`.** `<summary>` becomes the operation's label and `<remarks>` its description, so a paragraph in `<summary>` renders as an enormous heading above an empty body.
4. **No `<para>`.** It leaks the source indentation into the description as leading whitespace *and* strips `<c>`/`<b>` to bare text — the same prose outside a `<para>` publishes `<c>` as Markdown backticks. Separate paragraphs with a blank `///` line instead. `<i>` and `<b>` publish as literal markup in a `<param>`; use word choice for emphasis.
5. **A multi-line block opens with plain text, not an element.** `<c>Newest</c> when omitted.` published as `before\n        \`Medium\`` — eight leaked spaces, the only such gap in the document. Rewording to `Defaults to <c>Newest</c>.` cleared it; moving the line wrap did **not**, so it is the first line that sets the indent the rest is trimmed against. Same symptom as `<para>`, different trigger, and found the same way — by reading the served document.
6. **Nothing interrupts the block.** A `//` comment placed between two `///` lines, or between the block and its declaration, **ends the XML comment**: everything above it orphans as `CS1587` and those members vanish from the document. Notes about a doc block go above it, never inside. The build catches this one — it is listed because the edit that causes it looks harmless.

**Sort every published `///` by audience.** This is the rule that is applied while writing and that nothing in the toolchain can check. Consumer-facing prose — what a field means, which status code a mistake produces, what a null does — stays in `///`. Maintainer rationale — why the type is shaped this way, which framework behaviour forced it — moves to a `//` comment beside it. Before TM-007 the two were freely mixed, because nobody could read either; turning the switch on would have published `IssueQuery`'s explanation of `Enum.TryParse` internals to every consumer of the API.

The corollary: **a `///` on something the document does not reach is a `//`.** Registration plumbing, repository interfaces, `IUnitOfWork` — none of it publishes.

**A published claim is load-bearing, so check it against the code rather than against your memory of the code.** Three false statements were caught in one review pass of this repository's own prose: an endpoint described as the only anonymous one when `/health` and `/alive` are too, a `Backlog`-to-`Done` path called two requests when the transition table makes it four, and a page-count formula that was wrong by one whenever the division had a remainder. Each compiled, published, and read as authoritative.

**`CS1591` is suppressed in both projects** — it wants a comment on every public member, and for `int? StoryPoints` that can only be the restatement banned above. **`CS1573` is suppressed in `WebApi` only, and that asymmetry is deliberate.** It fires when some parameters carry a `<param>` and others do not, which on a minimal-API handler is unavoidable: the parameter list mixes request-bound values with DI-injected ones — `IssueService`, `ClaimsPrincipal`, `CancellationToken` — that reach no consumer. In `Application` there is no such mix, every property of a contract record *is* the wire contract, and a missing `<param>` there is a real gap — so the warning stays on and is a useful checklist.

## Errors and validation

- Validation failures, workflow violations, and missing resources all return RFC 9457 `ProblemDetails`. Never a bare string, never a 500 for an expected condition.
- **`System.Text.Json` does not enforce non-nullable reference types.** A request record declared `record LoginRequest(string Email, string Password)` binds `null` into either property when the JSON body omits it — no binding failure, no 400. So a non-nullable property on a request DTO is a *statement of intent*, not a guarantee, and the first thing that dereferences it throws. Check the fields a handler actually depends on, at the boundary, and return the status that endpoint already returns for bad input. This shipped as a 500 on `POST /auth/login` — the one endpoint whose entire job is to answer 401 — and passed every test, because every test sent a complete body.
- **Every error response includes the `TraceId`**, so a failing request names the log line that explains it.
- Domain invariant violations throw a domain exception; middleware translates it to `409`. The domain does not know about HTTP status codes.
- Validate at the boundary. Do not re-validate the same invariant in three layers — pick the layer that owns the rule and trust it downstream.
- No defensive error handling for conditions that cannot occur. Trust internal code and framework guarantees; guard only at genuine boundaries (request input, database).
- **An `IExceptionHandler` must recognise `BadHttpRequestException`, or registering one silently turns every malformed body into a `500`.** Model binding failures — an enum name that is not a member, a string where a number belongs, truncated JSON — never reach application code, so no service-level guard can catch them. The exception already carries the right status and ASP.NET honours it *while nothing intercepts it*; the moment `UseExceptionHandler` is in the pipeline, a handler that declines the exception leaves it unhandled and the framework's own `400` becomes a `500`. Use the exception's `StatusCode` rather than a literal, so a payload-too-large stays `413`. **This is a regression you introduce by adding error handling**, it applies to every endpoint at once, and it is invisible to tests that all send well-formed bodies — the same blind spot that let `POST /auth/login` answer `500`. `scripts/verify.ps1` probes it directly.
- **Do not write a `ProblemDetails` body yourself.** `TypedResults.Problem` and `ValidationProblem` serialise it directly and never call `IProblemDetailsService`, so `CustomizeProblemDetails` does not run and the response carries no `TraceId` — a body that looks correct with the diagnostic loop quietly severed. Throw, and let the exception handler write through `IProblemDetailsService`.

## Security

Nothing in this stack is hardened and it is not trying to be — see [ops-runbook.md](ops-runbook.md) §
Security notes for what is deliberately absent, and [architecture.md](architecture.md) § Auth for the
authorisation model. What follows is the smaller set that still applies: **rules about untrusted input,
applied while writing the line.** Each one is here because the wrong version compiles, passes every
test, and fails only in a way that costs data or credibility.

### The request body is not a source of identity

`Issue.ReporterId` and `Activity.ActorId` come from `ClaimsPrincipal`, never from a body field. Owned
by [architecture.md](architecture.md) § Auth, with the reasoning, and not restated here so the two
cannot drift.

### A request DTO is an allow-list

A field absent from the record cannot be set, so **what a contract omits is part of its design.** The
issue PATCH contract carries `Title`, `Description`, `Priority` and `StoryPoints` and deliberately
carries **no `Status`** — status changes only through `POST /issues/{key}/transition`, because a
`Status` field on a PATCH would route around the transition table entirely: create in `Backlog`, PATCH
to `Done`, no `409`, no `Activity` row. Likewise no `Key`, `Id` or `CreatedAt` on create — the domain
generates those three — and no `ReporterId`, which comes from the token.

**This needs a test, not a reading.** `System.Text.Json` discards unknown JSON properties silently,
which is the safe direction — but it means the difference between "the server ignores this field" and
"the server honours this field" is invisible in the DTO and invisible in the response. So an
over-posting attempt is an integration test: send the field, assert the stored value came from the
token or was left alone. See [testing-guide.md](testing-guide.md) § "Critical paths only".

### Hand-written SQL is parameterised, always

EF's LINQ always parameterises. Hand-written SQL parameterises only if you pick the overload that does,
and the two overloads differ by three characters in the name:

```csharp
// ✅ FormattableString — EF emits a bound parameter
db.Projects.FromSql($"SELECT * FROM projects WHERE key = {key} FOR UPDATE")

// ❌ string — the value is concatenated into the statement text
db.Projects.FromSqlRaw($"SELECT * FROM projects WHERE key = {key} FOR UPDATE")
```

Both compile, both look identical at a glance, and only one is safe. **Reach for `FromSqlRaw` only for
a statement containing no user-supplied value at all**, and say so in a comment when you do. A table or
column name can never come from input; there is nothing in this application that needs a dynamic
identifier, so there is nothing to quote and no reason for the raw overload.

### A string converter does not validate the value

`JsonStringEnumConverter` accepts enum **names** — and, by default, still accepts **numbers**. So
`{"type": 99}` binds to `(IssueType)99` with no error. That is harmless until EF writes it: enum
columns here are `HasConversion<string>()`, so the literal string `"99"` persists as an issue type and
every later read produces a value no `switch` handles. **`Enum.IsDefined` at the boundary**, returning
`400`.

The same shape applies to any converted or bounded column: the type system stops checking at the edge
of the conversion.

**A query string is the same boundary as a body, and is checked the same way.** Minimal-API binding for
an enum goes through `Enum.TryParse`, which also accepts numbers, so `?status=99` arrives as
`(IssueStatus)99` exactly as `{"type":99}` does. Two differences are worth knowing before designing a
filter set, because both are measured behaviour rather than choices: query binding is
**case-sensitive** — `?status=todo` is a `400` where `?status=Todo` is not — and no typed parameter can
bind an **empty** value, so `?status=`, `?page=` and `?epicId=` are all refused. A caller therefore
omits a filter it is not applying. That is the contract on `GET /issues`; a shape error answers `400`
from the framework with a `TraceId` and no `detail`, while a well-shaped invalid value answers `400`
from the service naming the field.

### A string converter also changes how the column sorts

The other half of `HasConversion<string>()`, and the more expensive half, because it is silent and the
wrong version looks right.

EF applies the converter to **ordering**, not only to comparison. `Priority` is stored as the enum
name, so `OrderBy(issue => issue.Priority)` becomes `ORDER BY priority` over a `varchar` and sorts
**alphabetically**:

```
alphabetical   Critical, High, Low,    Medium
IssuePriority  Critical, High, Medium, Low        (Low=0 … Critical=3, reversed for urgency)
```

Three properties make this worse than an ordinary bug:

- **Nothing warns.** It compiles, translates, and returns `200`.
- **No test can see it.** `testing-guide.md` forbids a database, so ordering lives in a mocked
  repository that never runs an `ORDER BY`. Measured, not assumed: every test in the suite passed
  against the broken version.
- **The obvious check passes against it.** Alphabetical *also* puts `Critical` first, so a probe
  asserting "the top row is Critical" confirms nothing. Only the **Medium-before-Low** pair separates
  the two orderings.

The fix is an explicit rank in the `OrderBy`, which EF translates to a `CASE` —
`IssueRepository.Order` is the worked example. It cannot `throw` on an unhandled member the way a
`switch` arm can, because EF translates no `throw` inside an expression tree, so the fall-through arm
is named in a comment instead.

**The general rule: whenever you sort on a converted column, sort on something whose SQL ordering you
have actually looked at**, and write the probe against the pair of values that discriminates rather
than the first row.

### Bad input gets a 400, not a 500

Bound at the boundary what the column bounds in the database, or Postgres raises the error instead and
the caller gets a `500` for what was plainly a bad request:

| Bound to match | Because |
|---|---|
| A `HasMaxLength` string — `Issue.TitleMaxLength` | `22001 string_data_right_truncation` is a `500`; a length check is a `400` |
| A key echoed back in an error message — `Issue.KeyMaxLength` is 20, `Project.KeyMaxLength` is 10 | An over-long key matches no row, so it would `404` anyway — but the bound also caps what gets reflected into the response |
| A numeric field with a meaningless value — `StoryPoints` is never negative | It violates no column constraint, so nothing downstream rejects it and it persists happily |

**The width lives on the entity, not in two places.** `Issue.KeyMaxLength`, `Issue.TitleMaxLength` and
`Project.KeyMaxLength` are `const`s on the domain types; `IssueConfiguration` and
`ProjectConfiguration` set `HasMaxLength` from them, and validation checks against them. A literal
repeated in a config and a validator is a rule that silently stops matching the column it was supposed
to match — which makes this whole section unenforceable rather than merely untidy.

Note what is *not* bounded: `StoryPoints` has a floor and no ceiling, because the column is `int` and
no requirement names a maximum. A round number picked to look thorough is the thing the last paragraph
of this section warns about.

**Every boundary rejection in this application answers `400`**, including the range case above.
`422` is listed in the status-code contract and has no producer, deliberately — see
[architecture.md](architecture.md) § Contracts. Do not reach for it to express "well-formed but
wrong": that split would give the same class of bad request two shapes with nothing consuming the
difference.

**Leaving a field unbounded is allowed, but it has to be a decision.** `Issue.Description` maps to
`text` on purpose, and Kestrel's 30 MB request-body cap is the only ceiling it gets — the right answer
for a local POC. Inventing a per-field number to look careful is worse than the honest absence of one.

### Never log a secret

Owned by § Logging above and not restated here, so the two cannot drift.

## Naming and style

| Thing | Convention |
|---|---|
| Async methods | `…Async` suffix |
| Interfaces | `I` prefix; name by role (`IIssueRepository`), not by implementation |
| DTOs | `CreateIssueRequest`, `IssueResponse` — never `IssueDto` |
| Private fields | `_camelCase` |
| Booleans | `Is…`, `Has…`, `Can…` |
| Enums | Singular (`IssueStatus`), never suffixed `Enum` |
| Feature folders | Plural (`Issues/`, `Boards/`) |

Nullable reference types are **enabled** solution-wide. Do not suppress with `!` to silence a warning — if a value can be null, model it.

Prefer `record` for DTOs and value objects, `class` for entities with identity and mutable state.

## Formatting

Four files with distinct jobs, the two tools pinned so versions cannot drift between machines:

| File or tool | Governs | Lives in |
|---|---|---|
| `Directory.Build.props` | `Nullable`, `ImplicitUsings`, `EnforceCodeStyleInBuild`. These are MSBuild properties — `.editorconfig` cannot set them, and without `EnforceCodeStyleInBuild` every severity below is an IDE-only squiggle the build never sees | repo root |
| `.editorconfig` | Naming conventions and analyzer severities, plus `indent_size`, `indent_style`, `end_of_line` and `max_line_length` — CSharpier reads those four, which is why there is no `.csharpierrc` to drift against them | repo root |
| **CSharpier** | C# layout, **and MSBuild XML** — it formats `.csproj` and `.props` too | `.config/dotnet-tools.json` |
| **Prettier** | HTML, CSS, JSON, and TS/TSX layout — including all of `ui/` and `tests/e2e/`. **Not markdown**: `docs/` is hand-wrapped prose, and reflowing its tables would put formatting noise into every commit that changes a sentence. Enforced by `*.md` in `.prettierignore` | `package.json` |

**There is no ESLint, deliberately.** Prettier owns layout and `tsc --noEmit` owns correctness, and
between them nothing is left that a lint rule would catch here and a reviewer would not. The commit
gate runs the typecheck; adding a third tool would be a rule 9 violation with no caller.
| `.npmrc` | Pins the public npm registry for this directory. Without it `npm install` bakes whatever mirror the machine uses into every `resolved` URL in `package-lock.json`, which is the URL a clone actually fetches from — so a private mirror both names an internal host in a public repo and breaks `npm ci` for anyone outside it | repo root |

`dotnet format` ships with the SDK but is a style *fixer*, not a reformatter — it will not reflow argument lists, so layout stays negotiable. Opinionated formatters remove the argument entirely, and using the same philosophy on both sides of the stack means the format hook applies one thing consistently.

Run `scripts/format.ps1`, or let the format-on-write hook do it. Formatting should never appear in a diff as noise.

### ASCII only in `.ps1` files — including comments

Every script and hook here is PowerShell, and **Windows PowerShell 5.1 reads a BOM-less file using the ANSI codepage**, not UTF-8. So a UTF-8 em-dash — bytes `E2 80 94` — decodes under CP1252 as three characters: `â`, `€`, and `U+201D RIGHT DOUBLE QUOTATION MARK`.

PowerShell accepts smart quotes as string delimiters. An em-dash inside a double-quoted string therefore **closes that string early**, the rest of the line is parsed as code, and the trailing real `"` opens a string that never terminates. The parser then reports `missing the terminator` at whatever line it finally gives up on, which is not the line with the problem.

Comments survive it — `#` runs to end of line regardless — which is exactly what makes this a trap rather than a build break: the file works until someone puts a dash in a message. Keep `.ps1` ASCII throughout, so there is nothing to promote later. `-` for a dash, `...` for an ellipsis, and name a section rather than using `§`.

A BOM would also fix the decoding, and is rejected: it holds only until some tool rewrites the file without one, and then the failure returns silently. Symptom-to-cause mapping is in [ops-runbook.md](ops-runbook.md).

### A `.ps1` local cannot differ from a parameter by case alone

**PowerShell variable names are case-insensitive, so `$pages` and a `[int]$Pages` parameter are the same variable.** Assigning an array to the local therefore fails the *parameter's* type constraint:

```powershell
function Test-Thing {
    param([int]$Pages = 3)
    $pages = @()        # same variable - "Cannot convert System.Object[] to System.Int32"
```

What makes it a trap rather than a typo is the diagnostic. The error is reported against the **call site**, with no line number inside the function and no mention of the assignment, so it reads as a bad argument from the caller — which is where you then go looking. It also parses clean, so no `-Check` or lint pass catches it.

Same family as the ASCII rule above: legal to write, invisible until it runs, and the message points somewhere other than the cause. Give a local a distinct **word**, not a distinct case — `$pageKeys`, not `$pages`.
