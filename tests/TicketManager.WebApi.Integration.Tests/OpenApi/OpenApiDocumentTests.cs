using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;

namespace TicketManager.WebApi.Integration.Tests.OpenApi;

// This is the one place the published document is asserted, and it exists because everything that
// makes it carry prose is invisible at the call site: GenerateDocumentationFile in two .csproj files,
// `internal` rather than `private` handlers, and two transformers registered in Program.cs. Remove any
// of them and the API keeps working perfectly while the page Scalar renders goes blank - no test
// fails, no log line appears, and nothing else in the suite looks at the document at all.
//
// Not the "framework behaviour" testing-guide.md's don't-test table bans. Model binding and
// serialisation are Microsoft's tests; what is asserted here is that THIS repository's build settings
// and transformers are still in place, which is a decision about our code that the framework then
// makes invisible - the same carve-out over-posting gets.
//
// Read through DI rather than over HTTP because the integration tier boots as IntegrationTest, where
// MapOpenApi is not registered - it sits inside the IsDevelopment() block in Program.cs, so a GET of
// /openapi/v1.json here would 404. AddOpenApi is unconditional, so the document itself is reachable.
// scripts/verify.ps1 covers the served endpoint, against the published container.
public class OpenApiDocumentTests : IntegrationTestBase
{
    // The name AddOpenApi() registers when called with no explicit document name, which is how
    // Program.cs calls it. It is also the v1 in the /openapi/v1.json route.
    private const string DocumentName = "v1";

    // The three coverage tests below iterate whatever the document holds, so an empty one would
    // satisfy all three. This is what stops that: it fails if the document stopped describing the API
    // rather than merely stopped describing it well. /auth/dev-token is absent on purpose - it is
    // registered inside the IsDevelopment() block and this tier boots as IntegrationTest.
    [Fact]
    public async Task Document_DescribesEveryRoutedEndpoint()
    {
        var document = await GetDocumentAsync();

        document.Paths.Keys.ShouldBe(
            [
                "/api/v1/auth/login",
                "/api/v1/auth/me",
                "/api/v1/users",
                "/api/v1/issues",
                "/api/v1/issues/{key}",
                "/api/v1/issues/{key}/transition",
                "/api/v1/issues/{key}/assign",
                "/api/v1/issues/{key}/activity",
                "/api/v1/boards/{projectKey}",
            ],
            ignoreOrder: true
        );
    }

    [Fact]
    public async Task Document_EveryOperation_HasASummary()
    {
        var document = await GetDocumentAsync();

        Undescribed(document, operation => operation.Summary).ShouldBeEmpty();
    }

    [Fact]
    public async Task Document_EveryOperation_HasADescription()
    {
        var document = await GetDocumentAsync();

        Undescribed(document, operation => operation.Description).ShouldBeEmpty();
    }

    [Fact]
    public async Task Document_EveryQueryParameter_HasADescription()
    {
        var document = await GetDocumentAsync();

        var undescribed =
            from entry in document.Paths
            from operation in entry.Value.Operations!
            from parameter in operation.Value.Parameters ?? []
            where parameter.In == ParameterLocation.Query
            where string.IsNullOrWhiteSpace(parameter.Description)
            select $"{operation.Key} {entry.Key}?{parameter.Name}";

        undescribed.ShouldBeEmpty();
    }

    // The document names each [AsParameters] value after its C# property, so without
    // QueryParameterCasingTransformer these publish as Q, Type, AssigneeId while every document and
    // example writes ?q=&type=&assigneeId=. Asserted on the whole set rather than one name: the
    // transformer is a blanket rule and a partial application of it would be the surprising failure.
    [Fact]
    public async Task Document_TheSearchFilters_ArePublishedInTheCasingTheDocsUse()
    {
        var document = await GetDocumentAsync();

        var names = document
            .Paths["/api/v1/issues"]
            .Operations![HttpMethod.Get]
            .Parameters!.Select(parameter => parameter.Name);

        names.ShouldBe([
            "q",
            "type",
            "status",
            "assigneeId",
            "epicId",
            "priority",
            "sort",
            "page",
            "pageSize",
        ]);
    }

    // PATCH is partial, so nothing on this body is required. Patched<T> is a struct and its properties
    // are non-nullable, which lands all four in `required` unless PatchedSchemaTransformer clears
    // them - publishing the exact opposite of what the endpoint does.
    [Fact]
    public async Task Document_TheUpdateRequest_MarksNoPropertyRequired()
    {
        var document = await GetDocumentAsync();

        // Empty rather than null: the transformer removes the names it put there, and serialisation
        // omits an empty set. Both spellings mean the same thing to a reader of the document.
        var required = Schema(document, "UpdateIssueRequest").Required;

        (required ?? new HashSet<string>()).ShouldBeEmpty();
    }

    // The other half, and it does not follow from the first: a custom JsonConverter leaves the schema
    // exporter nothing to introspect, so every Patched<T> publishes as an empty schema - a field with
    // no type at all - until the transformer substitutes the inner type. Null is asserted alongside
    // because sending it is how a field is cleared, and for a string it is the one instantiation the
    // transformer has to add itself: the nullable reference annotation is erased at runtime.
    [Fact]
    public async Task Document_APatchedField_PublishesTheTypeItIsSentAs()
    {
        var document = await GetDocumentAsync();

        Schema(document, "PatchedOfstring")
            .Type.ShouldBe(JsonSchemaType.String | JsonSchemaType.Null);
    }

    // Separate from the string case because nullability arrives by a different route and a change that
    // fixed only one would look correct. A nullable enum carries no `type` at all - JSON Schema says
    // it with a null at the end of the member list - so this asserts the members rather than the type.
    [Fact]
    public async Task Document_APatchedEnumField_PublishesItsMembersAndNull()
    {
        var document = await GetDocumentAsync();

        var members = Schema(document, "PatchedOfIssuePriority")
            .Enum!.Select(member => member?.GetValue<string>());

        members.ShouldBe(["Low", "Medium", "High", "Critical", null]);
    }

    private static IEnumerable<string> Undescribed(
        OpenApiDocument document,
        Func<OpenApiOperation, string?> prose
    ) =>
        from entry in document.Paths
        from operation in entry.Value.Operations!
        where string.IsNullOrWhiteSpace(prose(operation.Value))
        select $"{operation.Key} {entry.Key}";

    private static OpenApiSchema Schema(OpenApiDocument document, string name)
    {
        var schemas = document.Components!.Schemas!;

        // Asserted rather than indexed, so a renamed or vanished component reports itself instead of
        // arriving as a KeyNotFoundException with no indication of what the document does hold.
        schemas.ShouldContainKey(name);

        return (OpenApiSchema)schemas[name];
    }

    private Task<OpenApiDocument> GetDocumentAsync() =>
        Factory
            .Services.GetRequiredKeyedService<IOpenApiDocumentProvider>(DocumentName)
            .GetOpenApiDocumentAsync(CancellationToken.None);
}
