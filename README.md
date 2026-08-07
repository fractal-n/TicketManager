# TicketManager

A lightweight Jira clone — epics, stories, tasks, a status workflow, assignment, a board, and search — built as a proof of concept.

The application is the vehicle. **The real subject is the development workflow**: this repository is an experiment in whether an AI-assisted process can be made fully self-contained, so that a fresh Claude Code install on an unfamiliar machine can pick up the architecture, standards, routine, and the reasoning behind past decisions from the repository alone — with no MCP servers, no external services, and nothing living in someone's head.

## Quick start

Needs **Docker Desktop**, the **.NET 10 SDK** and **Node 22.12+ or 24**. Nothing else — no feed
configuration, no secrets, no environment variables.

```powershell
git clone <this repo>
cd TicketManager
scripts/up.ps1            # compose up — db, api, dashboard. The api container serves the UI too.
```

| Surface | URL |
|---|---|
| **The app** | <http://localhost:8080/> |
| API (Scalar browser) | <http://localhost:8080/scalar> |
| Health, with per-check detail | <http://localhost:8080/health> |
| Aspire dashboard — traces, logs, metrics | <http://localhost:18888> |

That single command is enough to *run* the system: the image builds the React bundle itself, and the
API serves it from `wwwroot` on the same port — one origin, so there is no CORS policy anywhere. To
work on it from the host, install the two toolchains as well:

```powershell
dotnet tool restore      # CSharpier
npm install              # Prettier, Playwright
npm --prefix ui install  # React, Vite. NOT implied by the line above — there are no npm workspaces
```

A dev bearer token is logged at startup and Scalar pre-populates it, so the API is browsable immediately. `scripts/token.ps1` mints a fresh one and copies it to the clipboard. Development tokens last 30 days, so you will not spend time re-authenticating.

The Development signing key is committed on purpose — see [architecture.md](docs/architecture.md#auth) for why self-containment outweighs the habit here.

## Using the app

Sign in as any seeded user — `alice@ticketmanager.local`, `bob@…` or `carol@…`, all with password
`Password123!` — or take the dev-token shortcut on the login screen and skip credentials entirely.

| Screen | What it does |
|---|---|
| **Board** | Five columns. **Drag a card between columns to change its status.** No reordering within a column — there is no rank field, [deliberately](docs/architecture.md). |
| **Backlog** | Search, filter by status / type / assignee / priority, sort, page. |
| **Issue detail** | Fields, child issues, full activity history, assignment, and only the transitions the workflow table allows. |

Four things worth trying, because each shows something the API enforces rather than the UI:

- **Drag a card two columns at once** — say Backlog straight to Done. The server refuses it with a
  `409` naming both states, the card springs back, and the reason appears above the board. The board
  deliberately does not pre-check the rule, so this is the real server response.
- **Open an issue and read its activity.** Every transition and assignment is recorded against
  whoever made it, taken from the token and never from the request body.
- **Switch user from the avatar menu** (Development only) and reassign something. Assignment and
  "who did this" are invisible from a single account, which is the whole reason sign-out exists.
- **Look at Comments and Labels on the issue detail.** They are drawn as hatched, empty panels on
  purpose — see *Deliberately unimplemented* below.

## Stack

.NET 10 / C# 14 · minimal API endpoint groups · PostgreSQL 17 + EF Core 10 · Serilog + OpenTelemetry → Aspire dashboard · Docker Compose · xUnit + Shouldly + Moq · Playwright · CSharpier + Prettier

The UI is **Vite + React + TypeScript** in [ui/](ui/), built into the API image and served from
`wwwroot`. It is deliberately functional rather than finished — no design-system layer, no loading
skeletons, no responsive work. The backend and the workflow are the subject; the UI exists to make
them demonstrable on one machine. [mockups/](mockups/) remains the visual reference its stylesheet was
copied from.

## Layout

```
src/
  TicketManager.Domain/           zero dependencies — entities, invariants, workflow
  TicketManager.Application/      use-case services, DTOs, repository interfaces
  TicketManager.Infrastructure/   EF Core, migrations, JWT, observability, seeding
  TicketManager.WebApi/           endpoint groups, DI composition, middleware
ui/                               Vite + React + TypeScript; built into the API image as wwwroot
tests/                            unit + critical-path integration; no database, by design
tests/e2e/                        Playwright browser evidence; Validate-phase, not part of dotnet test
docs/                             permanent, committed documentation
mockups/                          static UI reference the stylesheet came from
scripts/                          up, down, test, verify, e2e, migrate, format, token
ai_docs/                          roadmap + per-unit papers; only the roadmap and README are committed
```

## Documentation

Start with [CLAUDE.md](CLAUDE.md) — it holds the rules and links to everything else. Then, depending on what you need:

| Question | Read |
|---|---|
| How is this put together, and why this shape? | [docs/architecture.md](docs/architecture.md) |
| How does the UI work — routes, token, drag? | [docs/architecture.md](docs/architecture.md) § The UI |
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
