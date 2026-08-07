# Architecture

## Purpose and non-goals

TicketManager is a proof of concept. The application demonstrates a self-contained AI-assisted development workflow; it is not aiming at production readiness.

**Deliberately out of scope** — documented so no future session treats these as gaps:

AI features inside the application · MCP server dependencies of any kind · multi-tenancy, organisations, permission schemes · sprints, versions, releases · attachments, email, notifications, real-time collaboration · rate limiting, secret rotation, HA, backups.

## Layers

```
src/
  TicketManager.Domain/           no dependencies
  TicketManager.Application/      → Domain
  TicketManager.Infrastructure/   → Application, Domain
  TicketManager.WebApi/           → all
```

| Layer | Owns | Never contains |
|---|---|---|
| **Domain** | Entities, value objects, enums, invariants, the workflow transition table | EF attributes, `Task`, `ILogger`, DI, anything I/O |
| **Application** | Use-case services per feature, DTOs, validators, repository *interfaces* | EF types, `DbContext`, HTTP concerns |
| **Infrastructure** | `AppDbContext`, EF configurations, migrations, repository implementations, JWT issuance, Serilog/OTel wiring, seeding | Business rules |
| **WebApi** | Endpoint groups, DI composition, middleware, `ProblemDetails` mapping, OpenAPI | Business rules, direct EF access |

Dependency direction is enforced by project references alone — there is no architecture-test package. Inside each layer, organise by **feature folder**: `Issues/`, `Boards/`, `Comments/`, `Labels/`, `Users/`, `Auth/`.

The Domain layer having no `ILogger` and no `Task` is not incidental. It is what makes the interesting rules — status transitions, hierarchy, key generation — unit-testable with zero setup and zero mocking.

## Why this shape

Two choices here run against common modern defaults. Both were argued and settled; this section exists so they are not silently reversed.

### Layered rather than vertical slices

Vertical Slice Architecture is a legitimate, well-adopted .NET pattern, and the criticism that it is somehow non-standard would be unfair. It was rejected here for a specific reason: slices deliberately flatten architecture into feature folders, and **this project wants the architecture itself to be legible and diagrammable**, since demonstrating structure is part of the point. Enterprise .NET convention is also layered/Clean, which makes the shape immediately readable to the intended audience.

The cost is accepted knowingly: a change often touches four projects instead of one. Feature-foldering *inside* each layer keeps the files small and the navigation short.

### No MediatR

MediatR moved to commercial licensing at v13, and adopting it means importing pipeline behaviours, notifications, and stream handlers to obtain what a constructor-injected `IssueService` already provides. It also adds an indirection hop when tracing a request from endpoint to database.

The replacement is nothing: an endpoint takes `IssueService` in its handler signature, and the service takes repository interfaces. If a genuine cross-cutting concern appears later, ASP.NET middleware or a decorator covers it without a mediator.

## Domain model

| Entity | Fields |
|---|---|
| `User` | `Id`, `Email`, `DisplayName`, `PasswordHash`, `IsActive` |
| `Project` | `Id`, `Key` (`TM`), `Name`, `IssueSequence` |
| `Issue` | `Id`, `Key` (`TM-14`), `ProjectId`, `Type`, `Title`, `Description`, `Status`, `Priority`, `StoryPoints?`, `AssigneeId?`, `ReporterId`, `ParentId?`, `CreatedAt`, `UpdatedAt` |
| `Comment` | `Id`, `IssueId`, `AuthorId`, `Body`, `CreatedAt`, `UpdatedAt?` |
| `Activity` | `Id`, `IssueId`, `ActorId`, `Field`, `OldValue`, `NewValue`, `OccurredAt` — append-only |
| `Label` | `Id`, `Name`, `Color` |
| `IssueLabel` | `IssueId`, `LabelId` — plain join table, no Postgres arrays |

### Issue keys

`Project.IssueSequence` is the source of issue keys. **Key generation increments the sequence inside the same transaction as the issue insert.** This is the one place a naive implementation produces duplicate keys under concurrent creates — read the sequence, increment, and insert atomically, never read-then-write across two round trips.

### Hierarchy

```
Epic → Story → (Task | Bug)
```

- An `Epic` never has a parent.
- A `Story`'s parent, if present, must be an `Epic`.
- A `Task` or `Bug`'s parent, if present, must be a `Story`.
- All parents are optional. An orphan `Task` is valid.

Enforced in `Domain`, not by database constraints, so the rule is unit-testable without I/O and the error message is domain-authored. Violations surface as `409 Conflict`.

### Status workflow

The transition table lives in `Domain/Issues/IssueWorkflow.cs` and is explicit. Anything not listed is rejected with `409 Conflict` and a message naming both states.

```
Backlog  ⇄  Todo  →  InProgress  ⇄  InReview  →  Done
              ↑           │                        │
              └───────────┘                        │
              └──────────── reopen ────────────────┘
```

Allowed: `Backlog→Todo`, `Todo→Backlog`, `Todo→InProgress`, `InProgress→Todo`, `InProgress→InReview`, `InReview→InProgress`, `InReview→Done`, `Done→Todo`.

Every transition writes an `Activity` row in the same transaction as the status change.

### Ordering — there is no rank field, deliberately

Board columns and the backlog order by **`CreatedAt`, with `Id` as tiebreaker**. There is no `Rank` field and no drag-to-reorder-within-a-column.

This will look like a missing feature to anyone who knows Jira, so the reasoning is recorded here rather than left to be rediscovered:

- **Manual within-column ordering is a Scrum backlog concept, not a Kanban one.** A sprint backlog is strictly ordered because the team pulls from the top. A Kanban column is a work-in-progress bucket, where "which of these three In Progress items is *most* in progress" is not a meaningful question. This board is Kanban.
- **A sparse-decimal rank carries a lot for what it delivers.** It brings midpoint arithmetic, a precision ceiling (~100 consecutive inserts in one spot before a `decimal` gap becomes unrepresentable), a renumbering escape hatch, an EF column-mapping constraint (any declared scale slashes that ceiling), and an atomicity problem — a cross-column drag changes status *and* position, so it needs both in one transaction or it shows a visible wrong intermediate state.
- **Dropping it removes all of that**, and a cross-column drag reduces to a plain status transition.
- **`CreatedAt`, not `UpdatedAt`.** Sorting by `UpdatedAt` teleports a card to the top of its column on any edit — a comment, a title fix — which reads as a bug.

Priority is expressed through the `Priority` field, not position. If manual prioritisation is ever genuinely needed, the upgrade path is **LexoRank** — base-36 strings whose midpoint is computed lexicographically and which grow in length rather than exhausting precision, which is what Jira actually uses. Do not reintroduce decimal ranking.

## API surface

Prefix `/api/v1` as a plain path segment — no versioning package. OpenAPI comes from the built-in `Microsoft.AspNetCore.OpenApi` and is browsed with Scalar.

**The document's prose is generated from `///` comments, and nothing about that is automatic.** Two `.csproj` switches and `internal` handlers are what make it work, and losing any of them leaves a working API behind a blank page — silently, which is why `OpenApiDocumentTests` asserts it. Two transformers in `WebApi/Common/` correct what the generator cannot know: a **schema** transformer publishes `Patched<T>` as its inner type rather than as an empty schema with every property required, and an **operation** transformer publishes query parameters as `q`/`type` rather than the C# property names `[AsParameters]` gives them. Different extensibility points, registered with `AddSchemaTransformer` and `AddOperationTransformer` respectively. → [coding-standards.md](coding-standards.md)

```
POST   /api/v1/auth/login                     seeded credentials → JWT
GET    /api/v1/auth/dev-token   ?email=       Development only; no credentials needed
GET    /api/v1/auth/me                        the caller, read from the token's claims
GET    /api/v1/users            GET /api/v1/projects *      GET /api/v1/labels *

GET    /api/v1/issues        ?q= &type= &status= &assigneeId= &epicId=
                             &label= &priority= &sort= &page= &pageSize=
                             sort=Newest|Oldest|Priority   page=1  pageSize=25, max 100
POST   /api/v1/issues
GET    /api/v1/issues/{key}
PATCH  /api/v1/issues/{key}
POST   /api/v1/issues/{key}/transition        { toStatus }
POST   /api/v1/issues/{key}/assign            { assigneeId }

GET    /api/v1/issues/{key}/comments *        POST /api/v1/issues/{key}/comments *
PATCH  /api/v1/comments/{id} *                DELETE /api/v1/comments/{id} *
GET    /api/v1/issues/{key}/activity

GET    /api/v1/boards/{projectKey}            columns, each ordered by CreatedAt; no query parameters

GET    /health          readiness, with per-check detail
GET    /alive           liveness only
```

`*` **marks a route with no producer — it 404s today.** `/labels` and the four comment routes arrive with the live-demo slice. `/projects` has no unit and no caller: the board response already carries `projectKey`, so nothing needs it yet. All of them stay listed because this is the shape the API grows into, the same reason `403` and `422` stay in the status-code contract below. Status lives in [roadmap.md](../ai_docs/roadmap.md) § Notes, not here.

### Contracts

- Errors are RFC 9457 `ProblemDetails` everywhere, including validation failures, and **every error response carries the `TraceId`** so a failing request names the log line that explains it.
- `400` validation · `401` unauthenticated · `403` unauthorised · `404` missing · `409` workflow or hierarchy violation · `422` semantically invalid payload.
- **`403` has exactly one producer, and it is not built yet.** A non-author editing or deleting a comment — the single authorship rule, settled under § What authorisation actually enforces and arriving with the Comments slice. Nothing else can produce it: authentication is the entire boundary everywhere else, so there is nothing an authenticated caller can be forbidden *from*. A `403` from any other route means something was added without this list being updated.
- **`422` has no producer, deliberately**, because **every boundary rejection answers `400`**: a blank title, an out-of-range enum, a negative `StoryPoints` and a malformed body are one class of bad request, and splitting them across `400` and `422` would give that class two response shapes with nothing consuming the difference. It stays listed because it is the contract this shape would grow into; it is not a gap to fill. A `422` observed from this API means the same thing as a stray `403`.
- List responses are enveloped: `{ items, page, pageSize, totalCount }`. Two of them are **enveloped but unpaged** and return everything: `GET /users`, because there is no registration endpoint so the set is whatever the seeder wrote, and `GET /issues/{key}/activity`, whose rows do grow with every mutation. The envelope is the shape paging needs, so adding `page` and `pageSize` to either is additive rather than breaking.
- **`GET /boards/{projectKey}` is deliberately not enveloped.** The envelope is the shape a *list* takes; a board is `{ projectKey, columns[] }`, and a page number on it would name no single sequence. Its five columns are always present and always in workflow order, empty ones included, because they are built from `IssueStatus` rather than by grouping the rows that came back. Column rows carry `IssueSummary`, which omits `Description` — a full board would otherwise ship one unbounded `text` field per card for a UI that renders none.
- `PATCH` accepts partial bodies. Absent properties are untouched; an explicit `null` clears a nullable field.
- Every mutation writes one or more `Activity` rows in the same transaction as the change.

### Paging must have a deterministic sort

`OrderBy(x => x.Priority).Skip(20).Take(20)` over a non-unique key silently returns duplicated and missing rows across pages. **Every paged query appends a unique tiebreaker** (`.ThenBy(x => x.Id)`), ascending even under a descending primary sort — what paging needs is a *total* order, not a matching direction. This class of bug is invisible to a Moq'd repository returning a `List<>`, which is exactly why the rule is written down rather than left to be discovered, and why `scripts/verify.ps1` walks three pages of a filter sorted on a four-valued column rather than settling for a `200`.

The sort *itself* is the other half, and `Priority` is the trap: enum columns are stored as names, so ordering on one sorts alphabetically unless an explicit rank is used. → [coding-standards.md](coding-standards.md#a-string-converter-also-changes-how-the-column-sorts)

### The search filter set

- **`q`** matches the **title and the key**, case-insensitively, so typing `TM-11` in a search box finds TM-11. Not `description`: it is unbounded `text` with no index, and a hit there gives no visible reason why the row matched.
- **`assigneeId`** takes a user id **or the literal `unassigned`**. One parameter rather than an id plus a boolean, because one dropdown offering "All assignees / … / Unassigned" is one parameter, and a pair would need a documented answer for sending both.
- **`epicId`** matches the **whole subtree** beneath an epic — its stories *and* the tasks and bugs beneath those. Direct children only would return an epic's stories and drop every task under them, which on a board of mostly tasks reads as a broken filter. It is the one query here whose EF translation is not obvious, so `verify.ps1` asserts a grandchild comes back.
- **`label` has no producer yet.** Labels are the live-demo slice, and an unknown query parameter is discarded rather than refused — so `?label=bug` returns *unfiltered* results rather than a `400`. It is listed above because it is the contract this shape grows into, in the same spirit as `403` and `422`.
- **Enum filters take the member name exactly, and a filter you are not applying is omitted rather than sent empty.** Both are measured framework behaviour, not choices. → [coding-standards.md](coding-standards.md#a-string-converter-does-not-validate-the-value)

## Auth

Own-issued JWT, HS256 symmetric. The API is its own issuer, so there is no key distribution problem and no OIDC discovery to configure — asymmetric RSA/JWKS would be pure ceremony here.

- Seeded users with hashed passwords; `POST /auth/login` returns an access token. **No refresh tokens at any point.**
- Authenticated by default, through an authorization **fallback policy** rather than a `RequireAuthorization()` per group. That is the direction the mistake should fall: a new endpoint is protected until someone opts it out, not open until someone remembers.
- Anonymous, each saying so explicitly in `Program.cs`: `/auth/login`, `/auth/dev-token`, `/health`, `/alive` — **and** `/openapi/v1.json`, `/scalar`, and both fallbacks below. Miss one of the last three and the API browser answers `401`, which reads as a broken Scalar rather than a working policy.
- **The SPA bundle is the one anonymous surface with no `.AllowAnonymous()`**, and it is anonymous by *pipeline position* rather than by metadata: `UseStaticFiles` runs above `UseAuthorization` and short-circuits before the fallback policy ever sees the request. Auditing this list for "everything anonymous says so" would otherwise conclude the JavaScript is protected.
- **Two catch-all routes, because the API and the UI need opposite answers.** `/api/{*path}` returns `404`; everything else returns `index.html` so a refresh on a client route survives. ASP.NET Core applies the fallback policy to requests matching *no endpoint at all*, so without a catch-all an unknown URL answers `401` — and [ops-runbook.md](ops-runbook.md) sends anyone seeing a `401` after a token problem that, for a typo'd path, does not exist. Scoping matters in both directions: unscoped, an API typo would serve `index.html` at `200`, and a single-segment pattern (`{path}` rather than `{*path}`) puts `/thing.json` back on the `401` path. Both were measured going wrong. → [testing-guide.md](testing-guide.md)
- `Issue.ReporterId` and `Activity.ActorId` are read from `ClaimsPrincipal`, **never from the request body**. Accept an actor id from a client and any caller can forge history; this single rule is what makes the audit trail worth having, and it is the main thing real JWT buys over a trusted header. This document owns that rule; [coding-standards.md](coding-standards.md) § Security points here rather than restating it.

### What authorisation actually enforces — authentication, and nothing finer

Stated positively, because the non-goals above say what is *absent* and nothing says what is in force. **Authentication is the entire boundary.** Any authenticated user may read, create, patch, transition and assign any issue. There is no per-issue ownership check, no reporter-only edit, no role, and no reason for the reader to go looking for one.

That follows from the non-goals — permission schemes are out of scope — but it needs saying in its own right, because the alternative is worse than the absence. **A partial ownership check is a liability, not a half-measure:** one endpoint enforcing "only the reporter may edit" reads, to the next person, as evidence that the application has an authorisation model. They then trust it on every other endpoint, none of which has one. An absent boundary is understood correctly by everyone; an inconsistent boundary is understood correctly by nobody.

So the rule for adding an endpoint is: authenticated by default via the fallback policy, and no resource-level check unless permission schemes come *into* scope as a unit of work — at which point every endpoint gets one together.

**One specified exception, named here so the Comments slice does not read as a violation of this section:** **author-only comment editing**, listed under the UI auth flow below as one of the features user switching exists to demonstrate. That is not a permission scheme creeping in — it is an authorship rule on a user-authored artefact, sitting beside the identity rule rather than above it, and it reaches exactly one entity. Nothing about it generalises to issues, and it does not license a second exception.

#### The three things that rule had left open, settled here

These were deferred to "the Comments slice to settle". They are settled **before** that slice starts, on the precedent that KISS/YAGNI and the security standard both landed as written rules ahead of the code they governed — and because two of the three are contradictions in this document rather than open questions.

1. **It covers editing *and* deletion, symmetrically.** Same actor, same artefact, same reason. Splitting them would mean two rules where one does, and a reviewer meeting `DELETE /comments/{id}` would have to work out which applied.
2. **A non-author's attempt answers `403`, not `404`.** The usual argument for `404` — do not confirm the resource exists — **does not apply here, because comments are listable by design.** Any authenticated user can `GET /issues/{key}/comments` and read every comment with its author, so a `404` conceals nothing and actively misleads: the client is looking at the comment in a list it just rendered. `403` is the honest answer, and it is why § Contracts now gives `403` exactly one producer.
3. **There is no admin override, and there is no admin.** `User` carries `Id`, `Email`, `DisplayName`, `PasswordHash`, `IsActive` — **no role field**, and "admin" elsewhere in these docs means only *the seeded user `dev-token` defaults to*. An admin-may-delete-any rule would need a role, which is precisely the inconsistent boundary this section argues is worse than none: one endpoint consulting a role teaches the next reader that the application has a role model, and every other endpoint would then be trusted wrongly. If roles are ever genuinely wanted they arrive as their own unit, applied everywhere at once.

Two consequences worth stating rather than leaving to be rediscovered:

- **This is the mechanism behind `403` having only the one producer above** (§ Contracts): a fallback policy of `RequireAuthenticatedUser` cannot forbid an authenticated caller, because there is nothing to be forbidden *from*. An unauthenticated caller gets `401`, an unknown `/api` path gets `404` via the catch-all above, and the dev-token route 404s outside Development rather than 403ing. The comment authorship rule is a check inside a handler, not a policy — which is exactly why it does not generalise.
- **What this does not relax is the identity rule above.** Anyone may transition an issue; nobody may transition it as somebody else.

### Token lifetime, and why refresh tokens are absent

One local developer, no real data, no external consumers. Re-authenticating is pure friction, so it is designed out:

| Mechanism | Behaviour |
|---|---|
| **Lifetime** | **30 days in Development**, 8 hours elsewhere. A 30-day token spans the whole POC — you will not meet an expiry in normal work. This is what makes refresh genuinely unnecessary rather than merely deferred. |
| **`GET /auth/dev-token`** | Development only. Mints a token for the seeded admin with **no credentials**; `?email=` selects another seeded user to test assignment and permissions. Registered *inside* an `if (app.Environment.IsDevelopment())` block, so outside Development the route does not exist — it 404s rather than 403s. Absent beats forbidden: there is no code path to misconfigure. |
| **Startup log** | A ready-to-paste bearer token is logged on boot. |
| **`scripts/token.ps1`** | Fetches a fresh token and copies it to the clipboard. |
| **Scalar** | Pre-populates the bearer token, so the API browser is authenticated on open. |

## The UI

Vite + React + TypeScript in `ui/`, built into `wwwroot` by the image and served by the **same `api`
container on the same port**. One origin, so **there is no CORS policy and none should be added** —
the Vite dev server proxies `/api` for the inner loop, which is same-origin from the browser's view.

| Route | Calls | Does |
|---|---|---|
| `/login` | `POST /auth/login`, `GET /auth/dev-token` | signs in, stores the token |
| `/board` | `GET /boards/TM`, `POST /issues/{key}/transition` | five columns; a drag is a transition |
| `/backlog` | `GET /issues?...` | search, filter, sort, page |
| `/issues/:key` | `GET /issues/{key}`, `/activity`, `POST /transition`, `/assign` | fields, children, history |

Four facts a reader would otherwise have to find in the code:

- The token lives in `localStorage` under `tm.token`; every request sends it as `Authorization: Bearer`. Not a security posture — the database is disposable and the signing key is committed.
- **The dev-only switcher is shown when `GET /auth/dev-token` answers `200`, not when `import.meta.env.DEV` is true.** That flag is *false* in the bundle the API serves even while the API runs Development: the bundle's build mode and the server's environment are different things, and conflating them hides the switcher precisely where it belongs.
- **A drag posts the transition and reverts on `409`**, surfacing the `detail` that names both states. The board deliberately does not consult the transition table, so the server stays the only authority.
- The table *is* mirrored in `ui/src/domain/workflow.ts`, for the detail screen's buttons alone — the API publishes no allowed-transitions field. `IssueWorkflow.cs` remains authoritative.

Styling is `mockups/styles.css` copied to `ui/src/app.css`, so a token changed in one copies straight
across. The UI is deliberately functional rather than finished: no design-system layer, no loading
skeletons, no animation, no responsive work. Its job is to make the API demonstrable on one machine.

### The UI auth flow, and why sign-out exists

A 30-day token that the API logs at boot means the login screen has **no trigger in normal use** — a real hole in an earlier draft of the mockups, which drew a screen the design made unreachable. The flow is therefore stated explicitly:

| Trigger | Result |
|---|---|
| No token in storage | Login screen |
| `POST /auth/login` succeeds | Token stored; land on the board |
| Sign out | Token cleared; back to the login screen |
| Switch user (Development only) | `GET /auth/dev-token?email=` replaces the stored token in place — no logout, no credentials |

**Sign-out is not a security feature here** and should not be justified as one; the database is disposable and the signing key is committed. It exists because **user switching is how half the feature set becomes demonstrable.** Assignment, "Assigned to me", reporter-versus-assignee distinctions, and author-only comment editing are all invisible from a single account. Without a way to change identity, those features can be built but not shown.

That is also what keeps `POST /auth/login` honest: it is a real endpoint, and the login screen is the surface that exercises it rather than leaving it to be proven only by `scripts/verify.ps1`.

The dev-only switcher is a **convenience over the same endpoint** `scripts/token.ps1 -Email` already calls. It lives inside the same `IsDevelopment()` block, so it disappears with the route rather than needing its own guard.

**The Development signing key is committed** in `appsettings.Development.json`, labelled in-file as local-only. This is a deliberate trade against habit: without it a fresh clone cannot boot until someone generates a key, which breaks the self-containment that is this project's entire purpose. It signs tokens for a throwaway local database of seeded fake users — there is nothing behind it. Any non-Development environment reads its key from configuration `.gitignore` already excludes, and [ops-runbook.md](ops-runbook.md) states plainly that this key must never be reused anywhere real.

## Runtime topology

```
docker compose
├── db          postgres:17, volume-backed, 5432
├── api         built from Dockerfile, depends_on db healthy, restart: "no"
└── dashboard   mcr.microsoft.com/dotnet/aspire-dashboard, receives OTLP from api
```

Docker builds and hosts. **It never runs tests** — see [testing-guide.md](testing-guide.md).

The Aspire dashboard runs as a **standalone container**, not via an Aspire AppHost project. An AppHost would run the API as a local host process, contradicting "Docker builds and hosts the app"; the standalone image is the same dashboard, consumes OTLP from the containerised API, and adds no project to the solution.

`restart: "no"` on `api` is deliberate: an auto-restarting container interleaves every failed boot attempt in the log stream, turning one diagnosable crash into an unreadable loop.

## Deliberately unimplemented

**Comments** and **Labels** are specified above and ship as no code. They are the live-demo slice — two additive slices, chosen because neither is cross-cutting:

- **Comments** — entity, repository, service, four endpoints, tests, and an issue-detail UI panel. One clean pass through all four layers.
- **Labels** — a join table, so it forces a real EF migration, plus a query filter change and a chip UI.

`Activity` history looks like an equally good candidate and is not: every mutation writes to it, so deferring it would mean retrofitting eight endpoints live.

Do not implement either without being asked.
