import { expect, test, type APIRequestContext, type Locator, type Page } from "@playwright/test";

// The UI half of scripts/_probe.ps1's Test-NarrativeJourney. That function is PowerShell over
// HttpClient and has no seam a browser can enter, so nothing here reuses it as code. What is reused
// is the narrative: the same ten step names, the same value carried from each step into the next, and
// the same terminal assertion on who the activity row credits. Pasted side by side in validation.md,
// the two read as one journey in two runtimes.
//
// The title prefix differs from the PowerShell one on purpose. Both journeys assert "exactly one
// match" on a title search, and a shared prefix would make each fail as the other's creations
// accumulate.
const TITLE = `UI journey probe ${Date.now()}`;

const ALICE = "alice@ticketmanager.local";
const PASSWORD = "Password123!";

test("narrative journey, login to activity", async ({ page, request }) => {
  let key = "";
  let userId = "";

  await test.step("1 login", async () => {
    await page.goto("/login");
    await page.getByTestId("login-email").fill(ALICE);
    await page.getByTestId("login-password").fill(PASSWORD);
    await page.getByTestId("login-submit").click();

    // Landing on the board is the assertion: it means a token was stored and RequireAuth accepted it.
    await expect(page).toHaveURL(/\/board$/);
  });

  await test.step("2 me", async () => {
    // The topbar identity is rendered from GET /auth/me, not from the login response - so this is the
    // browser's version of reading the id back out of the token's own claims.
    await expect(page.getByTestId("current-user")).toHaveAttribute("title", "Alice Adams");

    userId = await signedInUserId(request);
    expect(userId).not.toBe("");
  });

  await test.step("3 create", async () => {
    await page.getByTestId("create-open").click();
    await page.getByTestId("create-title").fill(TITLE);
    await page.getByTestId("create-type").selectOption("Task");
    await page.getByTestId("create-submit").click();

    // The dialog navigates to the new issue, which is where its key comes from. Every later step
    // consumes this value.
    await page.waitForURL(/\/issues\/TM-\d+$/);
    key = page.url().split("/").pop() ?? "";
    expect(key).toMatch(/^TM-\d+$/);
  });

  await test.step("4 search by title", async () => {
    await page.getByTestId("topbar-search").fill(TITLE);
    await page.getByTestId("topbar-search").press("Enter");
    await expect(page).toHaveURL(/\/backlog\?q=/);

    // Exactly one, not "at least one". A create that answers 201 but is not findable is the failure
    // this catches, and a contains-style assertion would miss it.
    const rows = page.locator("table.list tbody tr");
    await expect(rows).toHaveCount(1);
    await expect(rows.first()).toContainText(key);
  });

  await test.step("5 board before", async () => {
    await page.goto("/board");
    await expect(column(page, "Backlog").getByTestId(`issue-card-${key}`)).toBeVisible();
  });

  await test.step("6 transition x2", async () => {
    // Two drags, because Backlog -> InProgress is not an edge in the workflow table. Same reason
    // Test-NarrativeJourney transitions twice.
    await dragCard(page, key, "Todo");
    await expect(column(page, "Todo").getByTestId(`issue-card-${key}`)).toBeVisible();

    await dragCard(page, key, "InProgress");
    await expect(column(page, "InProgress").getByTestId(`issue-card-${key}`)).toBeVisible();
  });

  await test.step("7 assign to self", async () => {
    await page.goto(`/issues/${key}`);
    await page.getByTestId("assignee").selectOption({ label: "Alice Adams" });
    await expect(page.getByTestId("assignee")).toHaveValue(userId);
  });

  await test.step("8 reload", async () => {
    // Also the only browser-level proof that MapFallbackToFile works: this is a deep client route, so
    // without the SPA fallback the reload is a 404 rather than the same screen.
    await page.reload();
    await expect(page.getByTestId("issue-status")).toContainText("In Progress");
    await expect(page.getByTestId("assignee")).toHaveValue(userId);
  });

  await test.step("9 activity actor", async () => {
    // Read out of band, through a separate HTTP client rather than the page, so nothing the app holds
    // in memory can answer it. This is the load-bearing assertion of the whole spec: the activity row
    // is written server-side from ClaimsPrincipal, so it cannot exist unless a real, attributed,
    // persisted mutation happened. A DOM assertion is not evidence that Postgres changed; this is.
    const activity = await apiJson(request, `/api/v1/issues/${key}/activity`);
    const moved = (activity.items as ActivityRow[]).find(
      (row) => row.field === "Status" && row.newValue === "InProgress",
    );

    expect(moved, "no Status -> InProgress activity row was written").toBeDefined();
    expect(moved!.actorId).toBe(userId);

    const issue = await apiJson(request, `/api/v1/issues/${key}`);
    expect(issue.status).toBe("InProgress");
    expect(issue.assigneeId).toBe(userId);
  });

  await test.step("10 board after", async () => {
    await page.goto("/board");
    await expect(column(page, "InProgress").getByTestId(`issue-card-${key}`)).toBeVisible();
  });
});

interface ActivityRow {
  field: string;
  newValue: string | null;
  actorId: string;
}

function column(page: Page, status: string): Locator {
  return page.getByTestId(`board-column-${status}`);
}

// A manual pointer sequence rather than locator.dragTo(). dnd-kit's PointerSensor needs a movement
// past its 5px activation distance and then further moves before the drop registers; dragTo can
// satisfy the first and not the second, which shows up as an intermittently ignored drag.
async function dragCard(page: Page, key: string, toStatus: string) {
  const card = page.getByTestId(`issue-card-${key}`);
  const target = column(page, toStatus);

  // scripts/verify.ps1 accumulates issues on purpose, so a column can hold far more cards than fit.
  // mouse.move takes viewport coordinates, so the card has to be on screen before its box is read.
  await card.scrollIntoViewIfNeeded();

  const from = await card.boundingBox();
  const to = await target.boundingBox();
  if (from === null || to === null) throw new Error(`No box for ${key} or column ${toStatus}.`);

  const startX = from.x + from.width / 2;
  const startY = from.y + from.height / 2;

  const dropX = to.x + to.width / 2;

  // Clamped into the target column rather than kept at the card's height. .board sets
  // align-items:start, so columns do NOT stretch to match each other - a short Todo column can end
  // above a card sitting lower in a taller Backlog, and a purely horizontal drag then lands in the gap
  // below it. That failed silently: the card picked up, no column reported a hit, and onDragEnd
  // returned with over === null.
  const dropY = Math.min(Math.max(startY, to.y + 24), to.y + to.height - 24);

  // Registered before the drop, so a response that arrives immediately is not missed.
  const accepted = page.waitForResponse(
    (response) =>
      response.url().includes(`/issues/${key}/transition`) &&
      response.request().method() === "POST" &&
      response.status() === 200,
  );

  await page.mouse.move(startX, startY);
  await page.mouse.down();
  // The first move only has to clear PointerSensor's 5px activation distance; the second does the
  // work. Both are stepped, because dnd-kit tracks intermediate positions to pick a droppable.
  await page.mouse.move(startX, startY + 12, { steps: 5 });
  await page.mouse.move(dropX, dropY, { steps: 12 });
  await page.mouse.up();

  // Waited for rather than assumed. Without it the assertion that follows can pass on the optimistic
  // render alone, which is exactly the evidence this step must not accept.
  await accepted;
}

async function signedInUserId(request: APIRequestContext): Promise<string> {
  const me = await apiJson(request, "/api/v1/auth/me");
  return String(me.id);
}

// The page's token lives in its own localStorage, which an APIRequestContext cannot see - and should
// not, since being a separate client is the point. A dev token is minted instead.
async function apiJson(
  request: APIRequestContext,
  path: string,
): Promise<Record<string, unknown> & { items?: unknown[] }> {
  const minted = await request.get("/api/v1/auth/dev-token");
  expect(minted.status(), "dev-token is Development-only; is the API in Development?").toBe(200);
  const { accessToken } = (await minted.json()) as { accessToken: string };

  const response = await request.get(path, {
    headers: { Authorization: `Bearer ${accessToken}` },
  });
  expect(response.status(), `${path} did not answer 200`).toBe(200);

  return (await response.json()) as Record<string, unknown>;
}
