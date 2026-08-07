# Development Guide

Setup, running, migrations, and what each script guarantees. For coding rules see [coding-standards.md](coding-standards.md); for diagnosing a broken run see [ops-runbook.md](ops-runbook.md).

## First, on any new machine: set the commit identity

**This repository is public. Its git identity is deliberately not the machine's default.**

```powershell
git config user.name  "Hien Nguyen"                  # repo-local — no --global
git config user.email "hien_d_nguyen@outlook.com"
git config user.email                                # confirm before the first commit
```

**`.git/config` is not committed**, so this does not survive a clone. On a fresh machine the global
config wins silently and the next commit publishes whatever address that holds — typically a work
address. That is the whole trap: it lands in the author and committer headers, which are metadata,
so nothing in a file-level review or a `grep` of the working tree will ever surface it. It is only
visible in `git log`, and by then it is in history.

**Never `--global`.** The address here is for this repository only; every other repository on the
machine should keep the machine's normal identity. A global change would silently re-attribute
unrelated work.

This already had to be corrected once — the first five commits were authored under a work address
and needed a history rewrite before publication. That is cheap with no remote and expensive after,
because every clone and fork keeps the original headers.

The same care applies to content: no employer names, internal system or tool names, ticket keys, or
real email addresses. The seeded identities use the reserved `.local` domain precisely so nothing
here resolves to a real mailbox.

**Both halves of this were observed, not assumed.** TM-008 cloned the repository into an empty
directory and the clone's `git config user.email` was the machine's work address, exactly as above.

### A machine package feed can hide a vulnerability

`dotnet restore` uses whatever feed the machine is configured with, and a private mirror does not
always carry the advisory database. On the machine TM-008 ran on:

| Feed | `Microsoft.OpenApi 2.0.0` |
|---|---|
| the machine's mirror | no warning |
| `nuget.org` (what the Docker build uses) | `NU1903`, high severity |

So a **clean `dotnet restore` on the host is not an audit.** Check with the feed named explicitly:

```powershell
dotnet list src/TicketManager.WebApi/TicketManager.WebApi.csproj package --vulnerable `
    --include-transitive --source https://api.nuget.org/v3/index.json
```

This is the NuGet twin of what `.npmrc` fixes for npm, with one difference worth knowing: **nothing
leaks here.** There is no NuGet lock file in this repository, so no committed file records a feed URL
the way `package-lock.json` recorded a registry host. The risk is a silenced warning, not a
disclosure. Adding a committed `nuget.config` would pin the feed — it is not done today because it
would also override the mirror a machine may genuinely need.

## Prerequisites

| Tool | Version | Notes |
|---|---|---|
| .NET SDK | 10.x | `dotnet --version` |
| Docker Desktop | current | Hosts Postgres, the API, and the dashboard. **Never runs tests.** |
| PowerShell | **5.1** (7.x works too) | 5.1 is the compatibility floor, not a minimum — see below. Nothing may require `pwsh` |
| Node.js | **22.12+ or 24 LTS** | Prettier, the `ui/` build, and Playwright. Vite 7 does not run on 20 |

No package feed configuration, no secret provisioning, no environment variables to set — a fresh clone must boot with one command, or the self-containment goal fails.

```powershell
dotnet tool restore     # CSharpier, pinned in .config/dotnet-tools.json
npm install             # Prettier and Playwright, pinned in package.json
npm --prefix ui install # React and Vite. NOT covered by the line above - see below
scripts/up.ps1
```

**The third line is not optional, and it is not implied by the second.** There are no npm workspaces
here, deliberately — hoisting would drag Prettier and Playwright into the image build — so a root
`npm install` never touches `ui/`. `scripts/up.ps1` still works without it, because the image runs its
own `npm ci`. What silently does not work is everything on the host: `npm --prefix ui run dev` fails
with `'tsc' is not recognized`, and the pre-commit typecheck gate **skips**, so a broken `.tsx` commits
freely. The gate now says when it has skipped rather than printing nothing.

**One exception to "nothing else", and it is the only one.** `scripts/e2e.ps1` needs a browser binary
that `npm install` does not fetch:

```powershell
npx playwright install chromium     # ~150 MB, once per machine
```

Everything else — the app, the API, the database — needs only the three tools above. The browser is
required to *re-run the browser evidence*, not to run the system.

### Invoking a script from something other than PowerShell

Every command in this guide is written the way you type it **in a PowerShell prompt**. From Git Bash, cmd, or an agent's shell tool, `scripts/up.ps1` is not executable — spell out the interpreter:

```bash
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/up.ps1
```

`-ExecutionPolicy Bypass` is not decoration. The Windows *client* default is `Restricted`, which refuses `-File` on an unsigned script, and every script here is unsigned.

**Why `powershell` and not `pwsh`:** `pwsh` is PowerShell 7, and it is **not present on a stock Windows install**. `powershell.exe` always is. That is why 5.1 is the floor and why the hooks in `.claude/settings.json` name `powershell` — an earlier revision called `pwsh`, and on a machine without it all three hooks failed silently, so the format-on-write and the pre-commit build gate were both configured and doing nothing for the length of a unit of work. A missing interpreter does not announce itself.

**And `Write-Host` is not `stdout` — until it is.** PowerShell keeps them apart: `Write-Host` goes to
the host and `Write-Output` to the success stream, so inside PowerShell `$t = scripts/token.ps1`
captures the token *alone*. Run the same script from bash and both land on the process's stdout, so a
naive `$(…)` capture picks up the chatter too:

```bash
TOKEN=$(powershell … -File scripts/token.ps1)          # 372 chars - "token: copied to clipboard." included
TOKEN=$(powershell … -File scripts/token.ps1 | tail -1) # 345 chars - the token
```

The first form produces a malformed `Authorization` header, and the API answers `401` on a read and
`400` on a transition — neither of which points at the token. It cost real time once. Any script here
that prints progress alongside a value needs `tail -1` from a non-PowerShell shell.

The practical constraint that follows: **no 7-only syntax in a `.ps1`.** No `??`, no `?.`, no ternary, no `-SkipHttpErrorCheck`, no `&&`/`||` chaining. `scripts/_probe.ps1` uses `HttpClient` rather than `Invoke-WebRequest` for exactly this reason — 5.1's cmdlet throws on any non-2xx and has no `-SkipHttpErrorCheck`, so an expected `401` would have to be recovered from an exception. Keep `.ps1` files ASCII too; [coding-standards.md](coding-standards.md) explains what a stray em-dash does to 5.1's parser.

## Running

`scripts/up.ps1` brings up three containers and waits for health:

| Service | Port | Purpose |
|---|---|---|
| `db` | 5432 | postgres:17, volume-backed so data survives `down` |
| `api` | 8080 | Built from `Dockerfile`. Serves the API **and** the SPA. `restart: "no"` — see below |
| `dashboard` | 18888 | Aspire dashboard, consumes OTLP from `api` |

| Surface | URL |
|---|---|
| **TicketManager UI** | <http://localhost:8080/> |
| Scalar API browser | <http://localhost:8080/scalar> |
| Health, per-check detail | <http://localhost:8080/health> |
| Liveness | <http://localhost:8080/alive> |
| Aspire dashboard | <http://localhost:18888> |

**`restart: "no"` on `api` is intentional.** An auto-restarting container interleaves every failed boot attempt in one log stream, turning a single diagnosable crash into an unreadable loop. If the API exits, it stays exited and its logs stay readable.

**How "waits for health" actually works.** `db` gates on `pg_isready`, and `api` on a healthcheck that curls `/health` — the .NET runtime image has shipped **without curl since .NET 8**, so the `Dockerfile` installs it. The Aspire dashboard image has no shell at all, so it can carry no healthcheck; `docker compose up --wait` treats it as ready once it is merely *running*, which is why `up.ps1` probes 18888 from the host and prints the status it got. Expect a blank `Health` column for `dashboard` in `docker compose ps` — that is the design, not a fault.

Migrations apply automatically at startup, and the seeder is idempotent — bringing the stack up on an existing volume does not duplicate data.

### Authentication in development

A bearer token is logged at startup and Scalar pre-populates it, so the API is browsable with no login step. Development tokens last **30 days**; you should never re-authenticate during normal work.

```powershell
scripts/token.ps1              # fresh token for the seeded admin → clipboard
scripts/token.ps1 -Email bob@ticketmanager.local
$t = scripts/token.ps1         # only the token reaches the pipeline
```

`GET /api/v1/auth/dev-token` backs this and needs no credentials. It is registered inside an `IsDevelopment()` check, so outside Development the route does not exist at all.

**Only the token goes to stdout**; every status line goes to the host. That is what makes `$t = scripts/token.ps1` yield a usable token rather than a token with three lines of chatter attached. A clipboard failure — a headless or remote session has no clipboard — warns and still exits 0, because the token on stdout is the load-bearing output.

### Seeded identities

Three users, all sharing the password **`Password123!`**. `alice` is the admin `dev-token` mints for
when no `?email=` is given.

| Email | Display name |
|---|---|
| `alice@ticketmanager.local` | Alice Adams |
| `bob@ticketmanager.local` | Bob Baker |
| `carol@ticketmanager.local` | Carol Chen |

`.local` is reserved by RFC 6762, so none of these resolves to a real mailbox — deliberate, in a
public repository. Their ids are fixed literals rather than generated, so a `down.ps1 -Volumes`
followed by `up.ps1` produces the same assignee and reporter values and evidence captured in one
`validation.md` still means something in the next.

Alongside them: one project, key `TM`, and twelve issues spread across every status, type and
priority, with an `Activity` row for each creation, assignment and transition. The seeder reaches
each issue's status by walking **legal** transitions rather than assigning the field, so a wrong edge
in the workflow table fails the boot instead of quietly producing impossible data.

## Common commands

```powershell
scripts/up.ps1              # compose up, wait for health, print URLs and token
scripts/down.ps1            # compose down (add -Volumes to drop the database)
scripts/test.ps1            # full suite on the host — no Docker required
scripts/verify.ps1          # smoke the running API; output feeds validation.md
scripts/migrate.ps1         # add / apply / list migrations
scripts/format.ps1          # CSharpier + Prettier across the repo
scripts/token.ps1           # fresh dev bearer token → clipboard
scripts/e2e.ps1             # drive the SPA in a browser; output feeds validation.md
```

**Running the UI.** `scripts/up.ps1` then <http://localhost:8080/> is the whole thing — the image
builds the SPA and the `api` container serves it. For an inner loop with hot reload, run the Vite dev
server alongside it; it proxies `/api` to port 8080, so the stack still has to be up:

```powershell
npm --prefix ui run dev     # http://localhost:5173, proxying /api to :8080
```

Nothing is deployed anywhere. Local only, which is a [non-goal](architecture.md) rather than an
omission.

Raw equivalents, when a script is in the way:

```powershell
dotnet build TicketManager.sln
dotnet test --collect:"XPlat Code Coverage"
docker compose up -d --build api          # rebuild just the API
docker compose logs api --since 5m        # the primary diagnostic channel
docker compose exec db psql -U postgres -d ticketmanager
```

## Script contracts

Each script is a thin, predictable wrapper. Exit codes matter — hooks and the RPIV loop branch on them.

| Script | Arguments | Exit 0 | Non-zero | Output |
|---|---|---|---|---|
| `up.ps1` | `-Rebuild` | all containers healthy | any container unhealthy after timeout | URLs, dev token, container status |
| `down.ps1` | `-Volumes` | stack stopped | compose error | — |
| `test.ps1` | `-Filter <expr>`, `-Coverage` | every test passed | any failure | test summary; coverage when asked |
| `verify.ps1` | `-Paths <list>` | every probe returned its expected status | any probe failed, or API unreachable | one line per probe: method, path, status, elapsed — paste into `validation.md`. **`-Paths` asserts the status code only**, dropping the table's `BodyContains` and `BodyExcludes`; a body assertion needs a bare run |
| `migrate.ps1` | `add <Name>` \| `apply` \| `list` | migration succeeded | EF error | migration names applied |
| `format.ps1` | `-Check` | formatted, or already clean | `-Check` and files need changes | changed file list |
| `token.ps1` | `-Email <addr>` | token minted | API unreachable, or no such seeded user | the raw token on the **success stream**, so `$t = scripts/token.ps1` is clean in PowerShell. From bash the clipboard line shares stdout — pipe through `tail -1`. See above |
| `e2e.ps1` | `-Grep <pattern>`, `-Headed`, `-BaseUrl` | every browser spec passed | any spec failed, stack down, or Playwright not installed | one line per step, mirroring `verify.ps1`'s chain block — paste into `validation.md` |

`verify.ps1` is the one to understand properly: it is the **only** thing that proves the Postgres queries work, because no test touches the database. Its output is pasted verbatim into `validation.md`. See [testing-guide.md](testing-guide.md) for why the suite is arranged that way.

## Migrations

```powershell
scripts/migrate.ps1 add AddIssueLabels     # create a migration
scripts/migrate.ps1 apply                  # apply to the running database
scripts/migrate.ps1 list                   # what is applied
```

Rules:

- **One migration per unit of work.** Do not accumulate several schema changes into one migration; a failure then tells you nothing about which change broke.
- **Read the generated migration before applying it.** EF's guess at a rename is usually drop-and-create, which silently discards data.
- **Never edit an applied migration.** Add a new one.
- **Migrations are named descriptively** — `AddIssueLabels`, not `Migration2`. Startup logs each migration by name, and a name is only diagnostic if it says something.
- Keep the schema plain relational. No `jsonb`, no arrays — a join table is clearer and keeps queries translatable.

Three things about the generated files are settled and easy to undo by accident:

- They land in `src/TicketManager.Infrastructure/Persistence/Migrations/`, because `migrate.ps1`
  passes `--output-dir`. EF's own default is `Migrations/` at the project root, away from the
  `DbContext` and configurations they belong with.
- They are excluded from CSharpier (`.csharpierignore`) and marked `generated_code = true` in
  `.editorconfig`. EF rewrites `AppDbContextModelSnapshot.cs` on **every** `migrations add`, so
  formatting them would put a wholesale reformat of the snapshot into the next migration's diff, and
  EF's block-scoped namespace would report `IDE0161` on every build forever. A permanent warning is
  how a build stops being read.
- `migrate.ps1` sets `ASPNETCORE_ENVIRONMENT=Development` itself. Unset, `dotnet ef` resolves
  Production, never loads `appsettings.Development.json`, and `apply` has no connection string at all.

**`dotnet ef` runs `Program.cs` only as far as `builder.Build()`.** Its host resolver intercepts
there, which is precisely why the migrate-and-seed sequence sits *after* that line — at design time
it never executes, so `migrations add` cannot try to migrate the database it is describing. Anything
moved above `builder.Build()` runs on every `dotnet ef` invocation.

Resetting the database entirely is in [ops-runbook.md](ops-runbook.md).

## Configuration

| File | Committed | Contains |
|---|---|---|
| `appsettings.json` | yes | Defaults common to all environments |
| `appsettings.Development.json` | **yes, including the JWT signing key** | Local connection string, 30-day token lifetime, dev signing key |
| `appsettings.IntegrationTest.json` | yes | Turns the database and the log file off — the tier boots in-process against neither. Carries **its own** signing key, so a token minted by the suite cannot open the running stack |
| `*.local.json` | no — gitignored | Anything you need locally that others should not have |
| compose environment | n/a | Overrides such as `Logging__EfSql=true` |

Keys the application reads directly:

| Key | Default | Effect |
|---|---|---|
| `ConnectionStrings:Default` | — | Required wherever `Database:Enabled` is true |
| `Jwt:SigningKey` | — | **Required always.** HS256, read as UTF-8, minimum 32 characters. Startup throws naming the key if it is missing or short |
| `Jwt:Issuer` / `Jwt:Audience` | `ticketmanager` | Both validated on every request; a token signed for one issuer will not open another |
| `Jwt:AccessTokenLifetime` | `08:00:00` | A `TimeSpan`. `appsettings.Development.json` overrides it to `30.00:00:00` |
| `Database:Enabled` | `true` | False removes the `DbContext`, the three health checks **and** the startup migrate/seed together. `/health` then reports an empty `checks` object rather than Unhealthy |
| `Logging:EfSql` | `false` | True logs generated SQL. Off is *silent*, not Warning — EF probes `__EFMigrationsHistory` before it exists and logs that expected miss at Error, which would put two Error lines in every clean boot |
| `Observability:LogFilePath` | `logs/api-.log` | Empty disables the rolling file sink |
| `Observability:MinimumLevel` | `Information` | Floor for the application's own logs |

**The connection string is `localhost` in the file and `db` in compose, and that is not a mistake.**
`scripts/migrate.ps1` runs `dotnet ef` on the *host*, where Postgres is `localhost:5432`; inside the
container `localhost` is the container. The container value is a compose environment override, so the
file stays correct for the tool that reads it.

The compose `api` service supplies four overrides, each for a reason worth knowing:

```
ConnectionStrings__Default      the container's route to db
OTEL_EXPORTER_OTLP_ENDPOINT     http://dashboard:18889 - the dashboard's OTLP listener, not the
                                18888 browser UI, which is the only port published
OTEL_SERVICE_NAME               what the dashboard labels the traces
Logging__EfSql                  declared as ${Logging__EfSql:-false}, because compose does not
                                forward a host variable it was not told about - without the
                                declaration the toggle below appears to work and changes nothing
```

The committed Development signing key is a deliberate decision, not an oversight — see [architecture.md](architecture.md#auth). Do not "fix" it by gitignoring the file; that breaks boot on every fresh clone. Any non-Development environment reads its key from configuration that is already excluded.

Environment-variable overrides use the standard double-underscore form and take precedence over files, which is what makes them the right mechanism for a diagnostic toggle: they apply on `docker compose up -d api` with **no image rebuild**.

```
Logging__EfSql=true                    # log generated SQL — noisy, on demand only
Jwt__AccessTokenLifetime=30.00:00:00   # a TimeSpan, so 8 hours and 30 days share one key
ConnectionStrings__Default=…
```

## Adding a feature

The recurring shape, in dependency order. The `add-feature-slice` skill walks it; this is the reference.

1. **Domain** — entity or invariant, plus unit tests for the rule. No I/O, no `Task`.
2. **Application** — repository interface, service method, DTOs, validator, plus unit tests against a Moq'd repository.
3. **Infrastructure** — EF configuration, repository implementation, migration if the schema changed.
4. **WebApi** — endpoint in the feature's group, `ProblemDetails` mapping, endpoint tests.
5. **Integration test** — only if this is a critical path. Happy path plus the one or two failure modes that matter.
6. **Verify** — `scripts/test.ps1`, then `scripts/up.ps1` and `scripts/verify.ps1` against real Postgres.
7. **Review — two passes, both required.** Read every changed file end to end yourself, *then* spawn `code-reviewer` on the diff. Never one as a substitute for the other; the second pass reliably catches things the first misses, because the author cannot see what they assumed. → [rpiv-workflow.md](rpiv-workflow.md)
8. **Docs** — reconciled **once, in the commit that closes the unit**, not once per slice. → [rpiv-workflow.md](rpiv-workflow.md)

Going in this order matters: it means every layer is tested before the layer above it exists, so a failure is always in the code you just wrote rather than somewhere below it.

## Build and Docker

```powershell
docker compose build api          # three stages: Node builds the SPA, SDK builds the API, runtime ships
docker compose up -d --build api  # rebuild and restart just the API
```

The `web` stage runs `npm ci` and `npm run build` in `ui/`, and the final stage copies `ui/dist` to
`wwwroot` rather than routing it through `dotnet publish`. That keeps a generated `wwwroot` out of the
source tree entirely, so the integration tier — which boots the same `Program` with **no** web root —
behaves identically on every machine, and a CSS edit never invalidates the restore layer.

A `docker build` failure that `dotnet build` did not catch is almost always a missing file in `.dockerignore`, or a path that is case-insensitive on Windows and case-sensitive in the Linux container. **`.dockerignore` is an allow-list**, so a new top-level directory is invisible to the build until it is named — `ui/` needed `!ui/` plus a re-exclusion of its `node_modules` and `dist`.

**Docker builds and hosts. It does not run tests** — `scripts/test.ps1` runs on the host, in milliseconds, with no container involved.
