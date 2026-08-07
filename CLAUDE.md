# TicketManager — Claude Instructions

Lightweight Jira clone. A proof of concept whose real subject is a **fully self-contained AI-assisted development workflow** — this repository must supply every piece of context a fresh Claude Code install needs, with no MCP servers and no external services.

**This file is loaded on every session. Every line is paid for repeatedly. Hard cap: 150 lines. Detail belongs in `docs/`, behind a link.**

## Stack

.NET 10 / C# 14 · minimal API endpoint groups · PostgreSQL 17 + EF Core 10 · Serilog + OpenTelemetry
Vite + React + TypeScript in `ui/`, served by the `api` container from `wwwroot` — one origin, no CORS
Docker Compose (`db`, `api`, `dashboard`) · xUnit + Shouldly + Moq · Playwright · CSharpier + Prettier

## Hard rules

*Inclusion test for this list — apply it before adding anything: **would omitting this line cause a wrong action before the relevant doc gets read?** Rules applied continuously while writing qualify. One-time architectural decisions do not — they belong in the doc that owns the topic, and RPIV's Research phase reaches them.*

1. **No MCP servers.** No JIRA, Splunk, Datadog, Azure DevOps. Everything runs locally. → [rpiv-workflow](docs/rpiv-workflow.md)
2. **Async only where real I/O happens** (EF, HTTP), always with a `CancellationToken`. `Domain` has zero `Task`-returning methods. Banned: `async void`, `Task.Run` for fake parallelism, `.Result`, `.Wait()`, `async` wrappers over `Task.FromResult`, fire-and-forget. → [coding-standards](docs/coding-standards.md)
3. **No database in any test.** Moq the repository interfaces — no Testcontainers, no EF InMemory. Postgres is proven by `scripts/verify.ps1` during Validate — and **a probe that cannot fail proves nothing**, so break the implementation once and watch it go red. → [testing-guide](docs/testing-guide.md)
4. **Dependency direction:** `Domain` ← `Application` ← `Infrastructure` ← `WebApi`. Never reference downward.
5. **Comments explain *why*, never *what* — and a correct *why* is still noise if it is long.** Necessary level only: one line beats a paragraph, a `//` block over four lines needs a reason to be that long, and a rule already in `docs/` gets a pointer rather than a restatement. Never narrate your own reasoning — that belongs in `ai_docs/`. A `///` is the exception and is **published to API consumers** through Scalar, so a factual claim in one is production text and maintainer rationale belongs in a `//` beside it. → [coding-standards](docs/coding-standards.md)
6. **Log an exception exactly once**, at the layer that handles it. Log-and-rethrow is banned. → [coding-standards](docs/coding-standards.md)
7. **Docs are reconciled once, in the commit that closes the unit** — not per slice, not per intermediate commit. A doc can only describe a settled state, and nothing is settled until Validate. Docs still describing the old state when the unit closes are a bug. → [rpiv-workflow](docs/rpiv-workflow.md)
8. **`docs/` is permanent and committed. `ai_docs/` is working papers and gitignored** — except its `README.md` and `roadmap.md`, which a cold session needs. Nothing temporary goes in `docs/`.
9. **Simplest thing that works; build nothing not asked for.** KISS and YAGNI, applied when you reach for an abstraction — name the caller that needs it *today* or don't write it. Not a licence to collapse the layers or drop a documented rule; those are settled, not speculative. → [coding-standards](docs/coding-standards.md)
10. **Never trust the request body for identity or for SQL.** Actor identity comes from `ClaimsPrincipal`, never a body field. A request DTO is an **allow-list** — a field it omits cannot be set, which is why `Status` is absent from the issue PATCH contract. Any user-supplied value reaching hand-written SQL goes through `FromSql`, never `FromSqlRaw`. → [coding-standards](docs/coding-standards.md#security)

Architectural constraints that are *not* listed here because they are settled decisions rather than daily rules — no MediatR, layered over vertical slices, standalone Aspire dashboard, committed dev signing key — live with their reasoning in [architecture.md](docs/architecture.md).

## Agents and effort

- Spawn only `opus` or `sonnet`. Pass `model` **explicitly** on every `Agent` call — never inherit it from agent frontmatter. Never Haiku.
- **Opus owns the main loop** for the whole session — planning *and* core implementation. Delegation is the exception, justified per case.
- Delegate to `sonnet` only when the work is **parallel** (3+ independent items), **cheap to verify** (tests against a written spec, mechanical refactors, doc sweeps), or **needs fresh context** (the pre-commit review).
- Never delegate: domain invariants, ambiguous specs, or anything finishable in a handful of tool calls.
- **I cannot change my own `effort`.** When a task warrants a different level, say so explicitly — name the level and the reason in one clause — then continue at the current setting unless told otherwise. `medium` for mechanical slices · `high` default, cross-layer wiring included · `xhigh` when a mistake would be **silent** — domain invariants, migrations, anything Validate would not catch.
- **Review is two passes, both mandatory, never one instead of the other:**
  1. Read every changed file **end to end** yourself — not greps, not "tests are green".
  2. **Then** spawn `code-reviewer` on the diff. Fresh eyes beat curse-of-knowledge, and in practice this pass catches a lot that pass 1 misses.
  Applies *more* to sub-agent output, not less. → [code-review skill](.claude/skills/code-review/SKILL.md)
- Do **not** add "verify your work" instructions to prompts. Opus 5 already self-verifies; asking causes over-verification.

Reasoning behind the delegation rule (price ratio, rework budget): [rpiv-workflow](docs/rpiv-workflow.md).

## Workflow

RPIV — **Research → Plan → Implement → Validate**. Artifacts live in `ai_docs/TM-###-slug/`, gitignored.
**Starting a unit of work? Read `ai_docs/roadmap.md` first.** It holds the ordered units with their scope boundaries — what the next one is, and what is deliberately out of it. Do not infer scope from the code.
Commit direct to `master`, no branches — but every commit carries PR-level rigor: read every changed file end to end, *then* spawn `code-reviewer`. Both, not either.
**This repository is public, and machine-level settings leak into it.** Two have already done so, both through files no line-by-line review reads. Check `git config user.email` returns `hien_d_nguyen@outlook.com` before the first commit on any machine — `.git/config` is not committed, so a fresh clone falls back to the global work address and publishes it in commit metadata. Set it with `git config user.email …`, **never `--global`**: every other repo on that machine wants the work address. And `.npmrc` pins the public npm registry, because otherwise `npm install` writes the machine's mirror host into every `resolved` URL in `package-lock.json` — which both names an internal host and makes `npm ci` fail for anyone who cannot reach it. Same rule for content — no employer names, internal systems, ticket keys, or real addresses. → [development-guide](docs/development-guide.md)
**No lesson may be left in `ai_docs/`.** It graduates to `docs/` or this file before the unit of work closes.
→ [rpiv-workflow](docs/rpiv-workflow.md)

## Commands

```
scripts/up.ps1        compose up — db, api, dashboard
scripts/down.ps1      compose down
scripts/test.ps1      dotnet test — every tier, no Docker required
scripts/verify.ps1    smoke the API against real Postgres; output feeds validation.md
scripts/migrate.ps1   add / apply / list migrations
scripts/format.ps1    CSharpier + Prettier
scripts/token.ps1     fresh dev bearer token, copied to clipboard
scripts/e2e.ps1       drive the SPA in a browser; needs the stack up
```

UI <http://localhost:8080/> · Scalar <http://localhost:8080/scalar> · Health <http://localhost:8080/health> · Aspire dashboard <http://localhost:18888>

Diagnosing a failure: read the console logs first (`docker compose logs api --since 5m`), not the dashboard — the dashboard is a browser UI and invisible to an agent. → [ops-runbook](docs/ops-runbook.md)

## Docs

| File | Covers |
|---|---|
| [architecture.md](docs/architecture.md) | layers, domain model, status workflow, endpoint map, why this shape |
| [coding-standards.md](docs/coding-standards.md) | C#, async, logging rules, comments, formatting |
| [development-guide.md](docs/development-guide.md) | prerequisites, compose, migrations, script contracts |
| [testing-guide.md](docs/testing-guide.md) | tiers, factory patterns, what deliberately isn't tested |
| [rpiv-workflow.md](docs/rpiv-workflow.md) | the loop, artifact templates, agent-policy rationale |
| [ops-runbook.md](docs/ops-runbook.md) | run, read logs, diagnose, reset, gather evidence |
| [docs/snippets/](docs/snippets/) | copy-paste patterns at the correct comment and log density |
| [mockups/](mockups/) | static UI reference; `ui/` is the React app built from it |

## Out of scope

AI features inside the app · multi-tenancy · sprints and releases · attachments · notifications · real-time collaboration · production hardening.

**Comments and Labels are fully specified but deliberately unimplemented** — they are the live-demo slice. Do not implement them without being asked. → [architecture.md](docs/architecture.md)
