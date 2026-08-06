---
name: add-feature-slice
description: Adds a feature through all four layers in dependency order. Use when implementing a new endpoint, entity, or business rule during the Implement phase.
---

# Add a feature slice

Always **Domain → Application → Infrastructure → WebApi → tests**. This order means every layer is tested before the layer above it exists, so a failure is always in the code you just wrote rather than somewhere beneath it. Working outside-in reverses that and turns every failure into a search.

Copy from `docs/snippets/` — those files carry the correct log placement and comment density, not just the shape.

## 1. Domain

Entity, value object, or invariant, in `src/TicketManager.Domain/<Feature>/`.

- No `ILogger`, no `Task`, no EF attributes, no DI. That absence is what makes the rules testable with zero setup.
- Invariants throw a domain exception carrying a message that names the values involved — `"Cannot transition from Backlog to Done"`, not `"invalid transition"`.
- Private setters; mutate through intention-named methods (`TransitionTo`, `AssignTo`), not property assignment.

**Write the domain tests now**, before moving up. `Domain.Tests` needs no mocks at all.

## 2. Application

In `src/TicketManager.Application/<Feature>/`:

- Repository **interface** — the Application layer owns it, Infrastructure implements it.
- Service method: load, call the domain, write `Activity`, save, log the outcome with `ElapsedMs`.
- Request/response records. Named by intent (`CreateIssueRequest`), never suffixed `Dto`.
- Validator for shape; the domain owns invariants. Do not validate the same rule in both.

Async here because it touches EF through the repository, with a `CancellationToken` threaded through. The domain calls inside remain synchronous.

**Write the service tests now**, Moq'ing the repository interface.

## 3. Infrastructure

- EF configuration in `Persistence/Configurations/`. Explicit, not convention-guessed.
- Repository implementation.
- Migration if the schema changed: `scripts/migrate.ps1 add <DescriptiveName>` — **read the generated file before applying it.** EF's guess at a rename is usually drop-and-create, which silently discards data.
- **Any paged or sorted query needs a unique tiebreaker** (`.ThenBy(x => x.Id)`). Without one, paging silently duplicates and skips rows across pages — and a Moq'd repository returning a `List<>` will never reveal it.

## 4. WebApi

Endpoint in the feature's group (`docs/snippets/endpoint-group.cs`):

- `///` XML doc on the handler and its DTOs — these feed the OpenAPI description Scalar renders. Not on private helpers. **The handler must be `internal`, not `private`**, or the generator cannot reach it and the prose publishes nothing while everything still compiles. One line in `<summary>`, the rest in `<remarks>`, no `<para>`, and maintainer rationale in a `//` rather than a `///`. → [coding-standards.md](../../../docs/coding-standards.md)
- Actor identity from `ClaimsPrincipal`, **never** from the request body.
- Do not catch domain exceptions here. Middleware maps them to `409`; catching to log and rethrow produces the same stack twice, which is banned.

**Write the endpoint tests now.** Add an integration test only if this is a critical path.

## 5. Verify

```powershell
scripts/format.ps1
scripts/test.ps1
scripts/up.ps1 -Rebuild
scripts/verify.ps1
```

If `verify.ps1` fails on a query, the diagnostic is `Logging__EfSql=true` — see `docs/ops-runbook.md`. That failure class is exactly what the test suite deliberately does not catch.

## 6. Review and document

- Invoke the `code-review` skill — two passes, both mandatory.
- **Note** which `docs/` pages this slice falsified — a new endpoint changes the endpoint map in `architecture.md`; a new rule changes its section. Do **not** edit them here. The doc sweep happens once, in the commit that closes the unit of work, and a slice is rarely the whole unit. → `CLAUDE.md` rule 7, [rpiv-workflow.md](../../../docs/rpiv-workflow.md)

## Common mistakes in this repo

| Mistake | Why it bites |
|---|---|
| A request DTO accepting a field the server owns | `ReporterId`, `Key`, `Id`, `CreatedAt`, or `Status` on an update contract. The DTO is an allow-list, and a `Status` field on a PATCH routes around the transition table. Unknown properties are discarded silently, so nothing fails to tell you → `CLAUDE.md` rule 10 |
| `FromSqlRaw` with an interpolated value | Concatenation, not parameterisation. `FromSql` takes a `FormattableString` and binds it; the names differ by three characters and the call sites look identical → [coding-standards.md](../../../docs/coding-standards.md) § Security |
| Business logic in the endpoint | Untestable without booting a host; invisible to domain tests |
| Repository returning `IQueryable` | Leaks EF into Application and defers translation failures to the endpoint |
| Reaching for `Rank` or a position field | There is none, deliberately — ordering is `CreatedAt`, `Id`. See `architecture.md` § Ordering |
| Adding Testcontainers or EF InMemory to "test properly" | Explicitly rejected. Postgres is proven at Validate |
| `logger.LogError(ex.Message)` | Discards the stack and inner exception — the actual cause |
| Catch, log, rethrow | The same failure logged three times; the reader cannot tell which layer owned it |
| A validator re-checking a domain invariant | Two sources of truth that will drift |
