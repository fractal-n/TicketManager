---
name: db-migration
description: Adds, reviews, applies, and recovers from an EF Core migration. Use whenever a change touches the database schema.
---

# Database migration

## Add

```powershell
scripts/migrate.ps1 add AddIssueLabels
```

**One migration per unit of work.** Accumulating several schema changes into one means a failure tells you nothing about which change broke it — and startup logs each migration by name precisely so a failure is attributable.

Name it descriptively. `AddIssueLabels` is diagnostic in a log line; `Migration2` is not.

## Review before applying — this is the step people skip

**Read the generated file.** EF infers intent from the model diff and gets renames wrong in a way that loses data:

| What you meant | What EF generates | Consequence |
|---|---|---|
| Rename a column | `DropColumn` + `AddColumn` | Every existing value silently discarded |
| Rename a table | `DropTable` + `CreateTable` | Every row gone |
| Change a type | Drop and re-add | Data lost, or the migration fails on existing rows |

For a genuine rename, replace the generated pair with `migrationBuilder.RenameColumn(...)` by hand.

Also check:

- [ ] A new non-nullable column has a default, or the migration fails against existing rows
- [ ] The `Down` method actually reverses `Up`
- [ ] No unintended index or constraint drop
- [ ] Column types are what you intended — EF's default for a `decimal` or a `string` is often not what you want

## Apply

```powershell
scripts/migrate.ps1 apply
scripts/migrate.ps1 list      # confirm it is recorded
```

Migrations also apply automatically at API startup, so `scripts/up.ps1` applies pending ones. In a normal loop you rarely call `apply` directly.

## Schema conventions

- **Plain relational only.** No `jsonb`, no Postgres arrays. A join table is clearer, keeps queries translatable, and does not surprise anyone reading the schema.
- **Explicit EF configuration** in `Persistence/Configurations/`, one file per entity. Convention-based mapping guesses column types, and a guessed type is a bug waiting for production data.
- **`timestamptz` for every timestamp**, and always write `DateTimeOffset`. Npgsql throws on a `DateTime` with `Kind = Unspecified` written to `timestamptz` — a runtime failure no test will catch.
- **Index what you filter on.** Issue search filters status, assignee, and project; the board query filters project and status.
- **Foreign keys explicit**, with a deliberate delete behaviour. Do not let EF pick cascade for you.

## Never

- **Edit an applied migration.** Add a new one. Editing one that has run leaves the database and the migration history disagreeing, and the next `apply` does something arbitrary.
- **Hand-edit the `__EFMigrationsHistory` table** to "fix" a bad state. Reset the volume instead.

## Recovery

Migration fails halfway, or the schema is wedged:

```powershell
scripts/down.ps1 -Volumes     # drop the volume — the data is disposable here
scripts/up.ps1                # recreate, migrate from scratch, reseed
```

This is a local POC with seeded data, so a reset is cheap and is usually the right answer. Do not spend time surgically repairing a broken local schema.

The seeder is idempotent, so `up.ps1` against an existing volume does not duplicate rows.

## Verify

A migration is not done until the app runs against it:

```powershell
scripts/up.ps1 -Rebuild
scripts/verify.ps1            # exercise the queries the new schema affects
```

A migration that applies cleanly can still break a query — a renamed column, a changed type, a new non-nullable field the projection does not set. Enable `Logging__EfSql=true` to see the generated SQL if a query fails. See `docs/ops-runbook.md`.
