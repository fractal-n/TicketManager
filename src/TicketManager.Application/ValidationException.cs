namespace TicketManager.Application;

/// <summary>
/// Thrown when a request is malformed rather than merely unsatisfiable — a missing field, a value out
/// of range, an enum member that does not exist. Middleware translates it to <c>400 Bad Request</c>.
/// </summary>
/// <remarks>
/// <para>
/// Services validate their own input and throw this, rather than endpoints checking and returning
/// <c>TypedResults.Problem</c>. Two reasons, both concrete:
/// </para>
/// <para>
/// <c>TypedResults.Problem</c> serialises the body itself instead of going through
/// <c>IProblemDetailsService</c>, so <c>CustomizeProblemDetails</c> never runs on it and the response
/// would carry no <c>traceId</c> — breaking the one diagnostic loop docs/ops-runbook.md is built on,
/// silently, for the status code clients see most.
/// </para>
/// <para>
/// And every request property has to be nullable, because System.Text.Json enforces no non-nullable
/// reference type and binds an omitted enum to ordinal zero. Checking the value where it is used lets
/// the compiler narrow the null away; checking it a layer earlier leaves a suppression or a fallback
/// branch that cannot be reached, both of which docs/coding-standards.md bans.
/// </para>
/// </remarks>
public sealed class ValidationException(string message) : Exception(message);
