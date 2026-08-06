using System.Text.Json;
using System.Text.Json.Serialization;
using TicketManager.Application.Common;
using TicketManager.Application.Issues;
using TicketManager.Domain.Issues;
using TicketManager.WebApi.Common;

namespace TicketManager.WebApi.Tests.Common;

// The one place the absent-versus-explicit-null distinction is asserted directly. docs/architecture.md
// promises it as a PATCH contract, and everything above this file relies on it silently: a converter
// that collapsed the two cases would make every clearing PATCH a no-op, with no error anywhere.
public class PatchedTests
{
    // Built the way Program.cs configures ConfigureHttpJsonOptions, so these bind through the same
    // converters the API does. A test against a bare JsonSerializerOptions would pass while the
    // running app failed, because JsonSerializerDefaults.Web is what supplies the camelCase matching.
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(), new PatchedJsonConverterFactory() },
    };

    [Fact]
    public void Deserialize_WhenAPropertyIsAbsent_LeavesItUnset()
    {
        var request = Deserialize("{}");

        request.Title.IsSet.ShouldBeFalse();
        request.Description.IsSet.ShouldBeFalse();
        request.Priority.IsSet.ShouldBeFalse();
        request.StoryPoints.IsSet.ShouldBeFalse();
    }

    [Fact]
    public void Deserialize_WhenAPropertyIsExplicitlyNull_MarksItSetCarryingNull()
    {
        var request = Deserialize("""{"description":null,"storyPoints":null}""");

        // IsSet true is what separates "clear this" from "leave it alone", and it only happens because
        // the converter overrides HandleNull. Without that override System.Text.Json resolves the null
        // itself and both of these read false.
        request.Description.IsSet.ShouldBeTrue();
        request.Description.Value.ShouldBeNull();
        request.StoryPoints.IsSet.ShouldBeTrue();
        request.StoryPoints.Value.ShouldBeNull();
    }

    [Fact]
    public void Deserialize_WhenAPropertyCarriesAValue_MarksItSetCarryingThatValue()
    {
        var request = Deserialize("""{"title":"Renamed","priority":"Critical","storyPoints":5}""");

        request.Title.Value.ShouldBe("Renamed");
        request.Priority.Value.ShouldBe(IssuePriority.Critical);
        request.StoryPoints.Value.ShouldBe(5);
    }

    [Fact]
    public void Deserialize_WithAZeroStoryPoints_IsDistinguishableFromAnAbsentOne()
    {
        var sent = Deserialize("""{"storyPoints":0}""");
        var absent = Deserialize("{}");

        // The case that would break if Patched<T> were instantiated with a non-nullable type argument:
        // default(int) is 0, so a sent zero and an unsent field would look identical.
        sent.StoryPoints.IsSet.ShouldBeTrue();
        sent.StoryPoints.Value.ShouldBe(0);
        absent.StoryPoints.IsSet.ShouldBeFalse();
    }

    [Fact]
    public void Or_WhenUnset_ReturnsTheCurrentValue()
    {
        default(Patched<string?>).Or("current").ShouldBe("current");
    }

    [Fact]
    public void Or_WhenSetToNull_ReturnsNullRatherThanTheCurrentValue()
    {
        // This is the method the service leans on to clear a field, so the null has to win over the
        // fallback. Returning "current" here would make an explicit null silently untouched.
        Patched<string?>.Sent(null).Or("current").ShouldBeNull();
    }

    private static UpdateIssueRequest Deserialize(string json) =>
        JsonSerializer.Deserialize<UpdateIssueRequest>(json, Options)!;
}
