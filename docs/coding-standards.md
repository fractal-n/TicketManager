# Coding Standards

Rules you follow while writing code. For *reading* logs and diagnosing failures, see [ops-runbook.md](ops-runbook.md).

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

An **environment variable override**, off by default: `Logging__EfSql=true` in compose, then `docker compose up -d api`. It must not live only in `appsettings.Development.json` — that file is baked into the image at build time, so toggling it there costs a rebuild. Command logging is far too noisy to read routinely but is precisely the diagnostic for a LINQ expression that will not translate, so it has to be flippable in seconds. Symptom-to-toggle mapping is in [ops-runbook.md](ops-runbook.md).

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

**XML doc comments** are the one place to be generous, and only there: `///` summaries on endpoint definitions, request/response DTOs, and public domain types, because those feed generated OpenAPI descriptions and become the API's documentation. Never on private methods or internal helpers, where they cost tokens and produce nothing.

## Errors and validation

- Validation failures, workflow violations, and missing resources all return RFC 9457 `ProblemDetails`. Never a bare string, never a 500 for an expected condition.
- **Every error response includes the `TraceId`**, so a failing request names the log line that explains it.
- Domain invariant violations throw a domain exception; middleware translates it to `409`. The domain does not know about HTTP status codes.
- Validate at the boundary. Do not re-validate the same invariant in three layers — pick the layer that owns the rule and trust it downstream.
- No defensive error handling for conditions that cannot occur. Trust internal code and framework guarantees; guard only at genuine boundaries (request input, database).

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

Two tools with distinct jobs, both pinned so versions cannot drift between machines:

| Tool | Governs | Pinned in |
|---|---|---|
| `.editorconfig` | Rules — nullable, naming conventions, analyzer severities, style violations as build warnings | repo root |
| **CSharpier** | C# layout | `.config/dotnet-tools.json` |
| **Prettier** | HTML, CSS, and later JS/TSX layout | `package.json` |

`dotnet format` ships with the SDK but is a style *fixer*, not a reformatter — it will not reflow argument lists, so layout stays negotiable. Opinionated formatters remove the argument entirely, and using the same philosophy on both sides of the stack means the format hook applies one thing consistently.

Run `scripts/format.ps1`, or let the format-on-write hook do it. Formatting should never appear in a diff as noise.
