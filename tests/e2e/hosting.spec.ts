import { expect, test } from "@playwright/test";

// What Invoke-HttpProbe structurally cannot assert. scripts/verify.ps1 owns status codes and response
// bodies; these two need a real browser: a parsed content type, and what the page does once it runs.
test.describe("hosting", () => {
  test("the module bundle is served as JavaScript, not as index.html", async ({ request }) => {
    const index = await request.get("/");
    const html = await index.text();

    const script = /<script[^>]+src="(\/assets\/[^"]+\.js)"/.exec(html);
    expect(script, "index.html referenced no /assets/*.js").not.toBeNull();

    const bundle = await request.get(script![1]);
    expect(bundle.status()).toBe(200);

    // The header, not the body. A bundle answering with index.html still returns 200, and the browser
    // then refuses to execute it - so the content type is what separates working from blank.
    expect(bundle.headers()["content-type"]).toContain("javascript");
  });

  // A tall viewport, deliberately. .app's rows are auto-sized, so with min-height:100vh the leftover
  // space was split between the topbar's row and the body's - invisible at 720px, where the content
  // already overflows, and 347px of dead space at 1440px. Only a short page on a tall window shows it.
  test("no dead space between the topbar and the body on a tall viewport", async ({ page }) => {
    await page.setViewportSize({ width: 1440, height: 1440 });
    await signIn(page);
    await page.goto("/backlog");
    await expect(page.locator("table.list")).toBeVisible();

    const gap = await page.evaluate(() => {
      const topbar = document.querySelector(".topbar")!.getBoundingClientRect();
      const sidebar = document.querySelector(".sidebar")!.getBoundingClientRect();
      return Math.round(sidebar.top - topbar.bottom);
    });

    expect(gap).toBe(0);
  });

  test("a full board load logs no console error and no failed request", async ({ page }) => {
    const problems: string[] = [];

    page.on("console", (message) => {
      if (message.type() === "error") problems.push(`console: ${message.text()}`);
    });
    page.on("requestfailed", (request) => {
      problems.push(`requestfailed: ${request.url()}`);
    });
    page.on("response", (response) => {
      if (response.status() >= 500) problems.push(`${response.status()}: ${response.url()}`);
    });

    await signIn(page);
    await expect(page.getByTestId("board-column-Backlog")).toBeVisible();

    expect(problems).toEqual([]);
  });
});

async function signIn(page: import("@playwright/test").Page) {
  await page.goto("/login");
  await page.getByTestId("login-email").fill("alice@ticketmanager.local");
  await page.getByTestId("login-password").fill("Password123!");
  await page.getByTestId("login-submit").click();
  await expect(page).toHaveURL(/\/board$/);
}
