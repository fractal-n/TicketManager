# TicketManager

A lightweight Jira clone — epics, stories, tasks, a status workflow, assignment, a board, and search — built as a proof of concept.

The application is the vehicle. **The real subject is the development workflow**: this repository is an experiment in whether an AI-assisted process can be made fully self-contained, so that a fresh Claude Code install on an unfamiliar machine can pick up the architecture, standards, routine, and the reasoning behind past decisions from the repository alone — with no MCP servers, no external services, and nothing living in someone's head.

## Quick start

```powershell
git clone <this repo>
cd TicketManager
scripts/up.ps1            # docker compose up — db, api, dashboard
```

| Surface | URL |
|---|---|
| API (Scalar browser) | <http://localhost:8080/scalar> |
| Health, with per-check detail | <http://localhost:8080/health> |
| Aspire dashboard — traces, logs, metrics | <http://localhost:18888> |

A dev bearer token is logged at startup and Scalar pre-populates it, so the API is browsable immediately. `scripts/token.ps1` mints a fresh one and copies it to the clipboard. Development tokens last 30 days, so you will not spend time re-authenticating.

Nothing else to configure. The Development signing key is committed on purpose — see [architecture.md](docs/architecture.md#auth) for why self-containment outweighs the habit here.

## Stack

.NET 10 / C# 14 · minimal API endpoint groups · PostgreSQL 17 + EF Core 10 · Serilog + OpenTelemetry → Aspire dashboard · Docker Compose · xUnit + Shouldly + Moq · CSharpier + Prettier

The UI is currently **static HTML mockups** in [mockups/](mockups/). React is deliberately deferred until the API is proven — the backend is the focus.

## Layout

```
src/
  TicketManager.Domain/           zero dependencies — entities, invariants, workflow
  TicketManager.Application/      use-case services, DTOs, repository interfaces
  TicketManager.Infrastructure/   EF Core, migrations, JWT, observability, seeding
  TicketManager.WebApi/           endpoint groups, DI composition, middleware
tests/                            unit + critical-path integration; no database, by design
docs/                             permanent, committed documentation
mockups/                          static UI reference
scripts/                          up, down, test, verify, migrate, format, token
ai_docs/                          roadmap + per-unit papers; only the roadmap and README are committed
```

## Documentation

Start with [CLAUDE.md](CLAUDE.md) — it holds the rules and links to everything else. Then, depending on what you need:

| Question | Read |
|---|---|
| How is this put together, and why this shape? | [docs/architecture.md](docs/architecture.md) |
| How do I write code that fits? | [docs/coding-standards.md](docs/coding-standards.md) |
| How do I run it, migrate it, build it? | [docs/development-guide.md](docs/development-guide.md) |
| What gets tested, and what deliberately doesn't? | [docs/testing-guide.md](docs/testing-guide.md) |
| How does a unit of work flow start to finish? | [docs/rpiv-workflow.md](docs/rpiv-workflow.md) |
| It's broken — where do I look? | [docs/ops-runbook.md](docs/ops-runbook.md) |

## Notable choices

Several decisions here run against the mainstream default. Each is deliberate, and the reasoning lives in the document that owns the topic so you meet it at the moment you'd otherwise reverse it:

- **Layered, not vertical slices** — the architecture is meant to be legible and diagrammable. → [architecture.md](docs/architecture.md)
- **No MediatR** — a constructor-injected service already does the job, without commercial licensing or pipeline ceremony. → [architecture.md](docs/architecture.md)
- **No database in any test** — repositories are Moq'd; Postgres is proven during Validate by `scripts/verify.ps1`, which is mandatory anyway. → [testing-guide.md](docs/testing-guide.md)
- **Async only at I/O boundaries** — the domain layer is entirely synchronous. → [coding-standards.md](docs/coding-standards.md)
- **Logs are designed for an agent to read**, not just a human on call. That changes what gets logged. → [coding-standards.md](docs/coding-standards.md), [ops-runbook.md](docs/ops-runbook.md)

## Deliberately unimplemented

**Comments** and **Labels** are fully specified in the docs and shipped as no code. They are the live-demo slice: two additive vertical slices, one of which forces a real EF migration. Please don't implement them casually.

## Out of scope

AI features inside the application, multi-tenancy, sprints and releases, attachments, notifications, real-time collaboration, and production hardening. All intentional — see the non-goals in [architecture.md](docs/architecture.md).
