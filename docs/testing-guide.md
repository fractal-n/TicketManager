# Testing Guide

## Tiers

| Project | Covers | I/O |
|---|---|---|
| `TicketManager.Domain.Tests` | workflow transitions, hierarchy rules, issue-key generation, **and the layer rules the compiler cannot see** (below) | none |
| `TicketManager.Application.Tests` | service logic against Moq'd repository interfaces, plus the same layer check | none |
| `TicketManager.WebApi.Tests` | endpoint mapping, auth policy, request validation, `ProblemDetails` shape | none |
| `TicketManager.WebApi.Integration.Tests` | **critical paths only** — `CustomWebApplicationFactory` with Moq'd repositories and real JWT issuance, plus the published OpenAPI document | none |

The whole suite runs in-process on the host, Docker-free, in milliseconds. `scripts/test.ps1` needs nothing running.

**Playwright is not a fifth tier.** `tests/e2e/` holds browser specs run by `scripts/e2e.ps1`, and they
sit beside `scripts/verify.ps1` as **Validate-phase evidence** rather than in the suite: they need the
stack up, Node, and a browser binary, and `dotnet test` neither knows nor should know about them. That
placement is what keeps `CLAUDE.md` rule 3 true word for word — no test touches a database, and these
are not tests in that sense. **Do not "fix" rule 3 on account of them.**

What they add over `verify.ps1` is the two things an HTTP prober structurally cannot reach: a parsed
content type, and what a page does once its JavaScript runs. The drag is the case that needed both —
see the third false-comfort shape below.

Stack: **xUnit + Shouldly + Moq**. xUnit **v2 on VSTest**, deliberately: that is what keeps `test.ps1 -Filter` mapping to `--filter` and `--collect:"XPlat Code Coverage"` working as [development-guide.md](development-guide.md) documents them. v3 moves to Microsoft.Testing.Platform and changes both.

### The layer rules the compiler cannot enforce

Project references make it impossible for `Domain` to *reference* an outer layer. They say nothing about what a layer **contains** — a `PackageReference` to EF Core added to `Domain` compiles perfectly, and so does a `Task`-returning method there.

So the two lower tiers each assert that half by reflection over the compiled assembly: `Domain` binds to no EF, Npgsql, Serilog or `Microsoft.Extensions.*` assembly and exposes no awaitable method; `Application` binds to no EF or ASP.NET assembly. `Microsoft.Extensions.*` is forbidden only in `Domain`, because Application services are required to log.

`GetReferencedAssemblies()` reports what the IL actually binds to, so a referenced-but-unused package does not trip it. That is the right granularity — the rule is about what a layer *contains*, not what its project file mentions.

This is **not** the architecture-test package [architecture.md](architecture.md) rules out: no new dependency, just reflection in the tier that owns the rule.

## No database in any test

This is the most consequential decision in the suite, and the one most likely to be reversed by someone who thinks it is an oversight. It is not.

"Does the database connection work" is a **one-time property**. Retesting it on every run forever is waste. What is *not* one-time is EF Core's LINQ→SQL translation, which changes every time a new query is written:

- EF throws `InvalidOperationException` at **runtime** when it cannot translate an expression. A Moq'd repository returning a `List<Issue>` never encounters this, so a new filter can pass every test and still 500 in the running app.
- `OrderBy(x => x.Priority).Skip(20).Take(20)` over a non-unique sort key silently returns duplicated and missing rows across pages. LINQ-to-Objects against a mock happens to behave; Postgres makes no such promise.
- `OrderBy` on a column mapped with `HasConversion<string>()` sorts by the **stored name**, so ordering an enum sorts alphabetically rather than by the enum. It compiles, translates, returns `200`, and is wrong. → [coding-standards.md](coding-standards.md#a-string-converter-also-changes-how-the-column-sorts)
- Npgsql throws on a `DateTime` with `Kind = Unspecified` written to `timestamptz`.

So the risk is real and it is **per-query**, not one-time. The reason it still does not justify database tests is that **the RPIV Validate phase already covers it**: every unit of work must produce evidence against the running stack, which means real Postgres, on exactly the paths that unit touched. It is mandatory, proportional to actual change, and needs no maintenance.

**The trade being accepted:** a bad query surfaces when you run `scripts/verify.ps1` rather than when you run `dotnet test`. With a mandatory validate step, that is a good trade. Two rules make it safe:

1. **Every paged query appends a unique tiebreaker** (`.ThenBy(x => x.Id)`). Non-deterministic paging is the one failure a mock actively conceals — it returns a `List<>` in a stable order and Postgres makes no such promise.
2. **`scripts/verify.ps1` must exercise the queries a unit of work touched**, not just its writes. A create that returns `201` proves nothing about the search filter you also changed.
3. **A probe has to be able to fail.** Two shapes of false comfort showed up in TM-006, and both looked like coverage. A presence-only assertion cannot see a filter returning rows it should have excluded — `?status=Done` returning the whole table satisfies `BodyContains '"status":"Done"'` perfectly, which is what `BodyExcludes` exists for. And the alphabetical priority ordering above *also* puts `Critical` first, so "the top row is Critical" passes against it; only the Medium-before-Low pair discriminates. Where a probe guards something a test structurally cannot reach, break the implementation once and watch the probe go red before trusting it.

   TM-009 added a third shape, and it is the purest yet: **a status-code probe is green when every asset answers with `index.html`.** Move `UseStaticFiles` below `UseRouting` and each `/assets/*.js` request returns `200` carrying the HTML page — the bundle never executes, the screen is blank, and all sixty-odd status-code rows in `verify.ps1` stay green. Only a body assertion can see it, which is what `Test-SpaAssets` is. A missing favicon fails the same way: `200`, wrong content.

Also rejected: **EF's InMemory provider**. It has no foreign-key enforcement, no transactions, and different LINQ translation, so tests that pass against it can fail in the app. Microsoft advises against it for exactly this. If a database tier is ever added, it uses real Postgres, never InMemory.

## Integration test patterns

`CustomWebApplicationFactory<TProgram>` exposes `Mock<T>` properties and swaps them in via `ConfigureTestServices`. Exposing the mocks as properties — rather than configuring them inside the factory — is what lets each test state its own expectations without a factory subclass per scenario:

```csharp
public class CustomWebApplicationFactory<TProgram> : WebApplicationFactory<TProgram>
    where TProgram : class
{
    public Mock<IIssueRepository> IssueRepositoryMock { get; } = new();
    public Mock<IUserRepository> UserRepositoryMock { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("IntegrationTest");
        builder.ConfigureTestServices(services =>
        {
            Replace<IUserRepository>(services, UserRepositoryMock.Object);
            // …
        });
    }

    // Remove-then-add, not a plain Add. Database:Enabled=false means AddPersistence never runs and
    // there is usually nothing to remove — but a registration appearing later would otherwise win
    // over the mock, silently, and the tests would start talking to a real repository.
    private static void Replace<TService>(IServiceCollection services, TService instance)
        where TService : class
    {
        foreach (var d in services.Where(d => d.ServiceType == typeof(TService)).ToList())
            services.Remove(d);

        services.AddSingleton(instance);
    }
}
```

`IntegrationTestBase` exposes `AuthorizedClient` and `UnauthorizedClient`. Tokens are minted by resolving the application's own `IAccessTokenIssuer` from the factory, against the signing key in `appsettings.IntegrationTest.json` — so `[Authorize]`, the fallback policy, and the claim names are genuinely exercised rather than bypassed by a test-only authentication handler. That matters because `ReporterId` and `ActorId` are read from the principal, and because JwtBearer silently remaps `sub` unless `MapInboundClaims` is off.

**Spell out the type argument when swapping in a mock.** `Replace<IUserRepository>(services, mock.Object)`, not `Replace(services, mock.Object)`. Inference takes the type from the argument, so passing a concrete implementation would register it under that type instead of the interface the app resolves — and every test would still compile while quietly talking to the wrong object.

### One thing lives here that is not an integration test

`PasswordHasherTests` boots no host and touches no database. It sits in this project because it is the only one that already references `Infrastructure`, and a fifth test tier holding a single class is not worth the row in the table above. `PasswordHasher` is `public` partly so this works without DI.

It earns its place: `Verify` parses a value read back from the database, and its contract is to **deny the login rather than throw** on a malformed one — so one corrupt row cannot become a 500 on a path that has a correct answer. Nothing else in the suite reaches that branch, because the service tier mocks `IPasswordHasher` out entirely and the login integration test only ever round-trips a hash the class produced itself.

`appsettings.IntegrationTest.json` plus `ASPNETCORE_ENVIRONMENT=IntegrationTest` supplies configuration. `Program.cs` reads configuration before `WebApplicationFactory`'s hooks run, so the variable has to be set before the host is built — do it in a **static** constructor and never unset it. An instance constructor that sets it and a `Dispose` that clears it race under xUnit's parallel execution: one factory's teardown blanks the variable while another is still booting.

**Each test gets its own factory**, constructed in `IntegrationTestBase`. xUnit builds the test class once per test method, so this is what makes the mocks per-test. A shared collection fixture leaks `Setup` calls between tests and produces failures that depend on execution order — the "no shared mutable state" rule below is not negotiable just because booting a host looks expensive. It is in-process with no database; the cost is milliseconds.

**This application registers no hosted service**, so there is nothing here to remove — the recipe below is recorded for the day one appears, on the same footing as the WireMock section further down. A background service that starts during a test run does work nobody asked for and produces confusing failures:

```csharp
private static void RemoveHostedService<T>(IServiceCollection services) where T : class, IHostedService
{
    foreach (var d in services.Where(d =>
        d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(T)).ToList())
        services.Remove(d);
}
```

### "Critical paths only" is a real constraint

Per endpoint: the happy path, plus the one or two failure modes that actually matter. Exhaustive endpoint coverage belongs in `WebApi.Tests`, which is cheaper and does not boot a host.

For issues, the critical paths are: create, transition (legal *and* illegal), assign, search with filters, and the board query. Not every `PATCH` field permutation.

### Over-posting is on the list, and it is the exception to "don't test framework behaviour"

Two more earn a place: **a body field the server owns is ignored**, and **the actor comes from the token**. Send `reporterId` on a create and assert the stored reporter is the token's `sub`; send `status` on a `PATCH` and assert the status did not move and no `Status` activity was written.

These look like they belong under *Framework behaviour* in the don't-test table below, and the distinction is worth being explicit about, because the two rules otherwise contradict each other. What is not worth testing is that `System.Text.Json` discards unknown properties — that is Microsoft's test. What **is** worth testing is that **this endpoint's contract omits the field**, which is a decision about our code that the framework's behaviour then makes invisible. Nothing in the DTO, the response, or the status code distinguishes "the field is not on the contract" from "the field is on the contract and was honoured". A silent success is exactly the failure a test exists to catch, and this one is a security boundary — [coding-standards.md](coding-standards.md) § Security explains what the omission is protecting.

### The OpenAPI document is on the list for the same reason

`OpenApiDocumentTests` reads the generated document and asserts every operation has a `summary` and a `description`, every query parameter has a description, and the `PATCH` body publishes as optional and typed. That is not testing the OpenAPI generator; it is testing that **this repository's build settings are still in place** — two `GenerateDocumentationFile` switches, `internal` rather than `private` handlers, two transformers. Remove any one and the API keeps working perfectly while the page Scalar renders goes blank. Nothing else in the suite looks at the document, no log line appears, and the whole surface degrades at once.

It reads the document through `IOpenApiDocumentProvider` from the factory's services rather than over HTTP, because `MapOpenApi` sits inside the `IsDevelopment()` block and this tier boots as `IntegrationTest` — a `GET /openapi/v1.json` here would `404`. `AddOpenApi` is unconditional, so the document itself is reachable.

**One test in that file exists only to stop the other three passing vacuously.** Three of them iterate whatever the document happens to hold, so an empty document satisfies all three; `Document_DescribesEveryRoutedEndpoint` asserts the path set, and fails if the document stopped describing the API rather than merely stopped describing it well.

## WireMock — documented, not referenced

WireMock.Net is the usual way to stub outbound HTTP in .NET integration tests. **This application makes no outbound HTTP calls**, so the package is deliberately absent — adding it would boot a mock server that nothing dials.

The recipe is recorded here for the day an outbound call appears, because the catch-all below is the part people leave out and then lose an hour to. It makes a missing stub name itself instead of failing as an opaque connection error:

```csharp
_mockServer = WireMockServer.Start();

_mockServer
    .Given(Request.Create().WithPath("/api/v2/things/123").UsingGet())
    .RespondWith(Response.Create().WithStatusCode(200)
        .WithBodyAsJson(new { id = "123", name = "Test" }));

// Catch-all — surfaces unmocked calls as a 404 that names the missing stub,
// instead of an opaque connection failure.
_mockServer
    .Given(Request.Create().WithPath("/*"))
    .AtPriority(1000)
    .RespondWith(Response.Create()
        .WithTransformer(true)
        .WithStatusCode(404)
        .WithBody("No mock configured for: {{request.method}} {{request.path}}")
        .WithHeader("X-Mock-Request-Path", "{{request.path}}"));
```

Inject the server's URL through configuration after start — it binds a random free port, so it cannot be known ahead of time.

## Conventions

**Naming:** `Method_Condition_ExpectedResult`.

```csharp
[Fact]
public void Transition_FromDoneToInProgress_Throws() { … }

[Fact]
public async Task GetIssue_WhenMissing_Returns404() { … }
```

**Shouldly, not Assert** — `result.Status.ShouldBe(IssueStatus.InProgress)`. The failure message names the value.

**Arrange / Act / Assert**, with blank lines between. Comment the sections only when a test is long enough that the boundaries are unclear.

**One behaviour per test.** A test asserting five unrelated things reports one failure and hides four.

**No shared mutable state between tests.** Build fixtures per test, or use a collection fixture for genuinely read-only setup.

## What not to test

Coverage is not the goal; catching real defects is. These waste effort and calcify the code:

| Don't test | Because |
|---|---|
| Auto-properties and constructors | Testing the compiler |
| EF configuration in isolation | Meaningless without a database; proven at Validate |
| The seeder | Every path through it writes to a database. Its evidence is the `Seed complete` boot line and `/health`'s `seed` detail |
| The three health checks | Each one *is* a database query. `/health`'s body at Validate is the proof |
| Framework behaviour | Model binding, routing, and JSON serialisation are Microsoft's tests |
| Private methods | Test them through the public behaviour that uses them, or make them their own type |
| Log message text | Brittle, and the message will change for good reasons |
| Mock call counts, by default | `Verify` on every interaction couples the test to the implementation. Verify only when the *fact of the call* is the behaviour — e.g. an `Activity` row must be written |

**Over-mocking is the failure mode to watch for.** A test that mocks four collaborators, asserts on three of them, and never exercises real logic tests the wiring, not the behaviour — and it passes when the behaviour breaks. If a test needs that much scaffolding, the unit under test is probably doing too much.

## Coverage

There is no enforced gate. This is a POC and a percentage is easy to game with tests that assert nothing.

The bar instead: **every domain invariant has a test, and every critical path has an integration test.** If a rule from [architecture.md](architecture.md) — a status transition, a hierarchy constraint, issue-key generation — has no test naming it, that is the gap worth filling. `scripts/test.ps1 -Coverage` produces a report when you want to look.
