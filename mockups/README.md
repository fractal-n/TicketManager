# Mockups

Static HTML and one stylesheet. **No build step, no framework, no JavaScript.** Open a file in a
browser directly.

These exist so the API is designed against a concrete UI instead of an imagined one. Every screen
names the endpoint it consumes, which turns the API surface into something reviewable before any
code is written.

**The React app landed in TM-009 and lives in [`ui/`](../ui/).** These files stay as the reference
they were written to be: `ui/src/app.css` is a copy of `styles.css`, so a token changed here can be
copied straight across, and the four pages remain the readable statement of what each screen is
meant to contain. They are not a component library that was ported — `ui/` reuses the class names and
the markup shape, not the file structure. → [architecture.md](../docs/architecture.md) § The UI

## Screens

| File | Screen | Endpoints |
|---|---|---|
| [board.html](board.html) | 5-column Kanban board | `GET /api/v1/boards/{projectKey}` |
| [backlog.html](backlog.html) | Filterable, paged issue table | `GET /api/v1/issues?q=&type=&status=&assigneeId=&epicId=&label=&priority=&sort=&page=&pageSize=` |
| [issue-detail.html](issue-detail.html) | Single issue, fields, children, activity | `GET /api/v1/issues/{key}`, `GET /api/v1/issues/{key}/activity`, `POST .../transition`, `POST .../assign` |
| [login.html](login.html) | Sign in | `POST /api/v1/auth/login`, `GET /api/v1/auth/dev-token` |

Cross-links between the pages work, so the set is clickable end to end. The topbar avatar on the
three app screens is a real `<details>` menu — click it. It carries the signed-in identity, a
Development-only user switcher, and Sign out.

## What the mockups deliberately show

**Only cross-column drag — no reordering inside a column.** Columns order by `CreatedAt` with `Id`
as tiebreaker; there is no rank field. A drag between columns is a plain status transition, nothing
more. Both the board and backlog headers say so on the page, because a reviewer who knows Jira will
otherwise read it as a missing feature. Reasoning:
[architecture.md](../docs/architecture.md#ordering--there-is-no-rank-field-deliberately).

**Only valid transitions are offered.** `issue-detail.html` shows two buttons from `In Progress` —
`In Review` and `To Do` — because those are the only transitions the workflow table allows. The UI
mirrors the domain rather than offering all five statuses and letting the API reject four.

**The login screen has exactly two triggers**, and they are printed on the page: nothing in storage,
or Sign out. An earlier draft drew a login screen with no trigger at all — a 30-day token that the
API logs at boot means you never meet one by accident. **Sign out is not security**; it is the only
way to change identity, and identity is what makes assignment, "Assigned to me", and author-only
permissions demonstrable. Reasoning:
[architecture.md](../docs/architecture.md#the-ui-auth-flow-and-why-sign-out-exists).

**Unimplemented features are drawn, not omitted.** Comments and Labels are fully specified and
deliberately unbuilt — they are the live-demo slice. They appear in `issue-detail.html` inside
hatched `.pending` panels, each naming its endpoints. Showing them keeps the mockup honest about
scope; omitting them would make the gap look like an oversight instead of a decision. **Do not
implement them without being asked.**

## Design tokens

All tokens are CSS custom properties in the `:root` block of [styles.css](styles.css) — one source
for the eventual React implementation. Groups: surfaces, text, accent, issue types, statuses,
priorities, fonts, radii, shadows.

The accent is **deep teal `#146b7a`**, not blue or purple. Jira is blue and Linear is purple;
looking like neither makes screenshots unambiguous about which tool is on screen.

Type, status, and priority each get their own token family and their own badge shape — a coloured
square for type, a filled pill for status, plain coloured text for priority. Three visual channels
means a card is scannable without reading it.

## Data in the mockups

Issue keys, titles, and dates are illustrative and hand-written. The three identities — `Alice Adams`
(the admin `dev-token` mints for), `Bob Baker`, `Carol Chen` — are the users the seeder actually
creates, at `@ticketmanager.local`; three is the minimum that makes the user switcher meaningful and
matches the `3 users` in the `/health` example in [ops-runbook.md](../docs/ops-runbook.md). They were
placeholders until TM-003 settled the seed and TM-004 built the switcher. Nothing else here is a
contract — the endpoint names in the table above are.

## Conventions

- Every page opens with a `.mock-banner` naming its endpoints. Keep it. It is what stops a static
  file being mistaken for a working screen.
- Prettier formats these files: `scripts/format.ps1`.
- Semantic HTML with `aria-label` on unlabelled controls, so the markup carries accessibility intent
  forward into the React version.
