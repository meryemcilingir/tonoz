using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.IntegrationTests;
using HospitalityOS.Testing.Time;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.AspNetCore.SignalR;

namespace HospitalityOS.TenantIsolationTests.Endpoints;

/// <summary>Where a request to A's API carries B's ids.</summary>
internal enum ForeignReference
{
    /// <summary>Nothing to point at B (e.g. a list of A's own data): only the leak and write checks apply.</summary>
    None,

    /// <summary>B's ids in the request body: the request must not succeed.</summary>
    Body,

    /// <summary>B's ids in the route: the answer must be 403 or 404.</summary>
    Route,

    /// <summary>B's ids in a required query parameter: the request must not succeed.</summary>
    Query,
}

internal sealed record EndpointCase(string Method, string Route, string Access, ForeignReference Foreign, int Status, IReadOnlyList<string> Violations)
{
    public override string ToString() => $"{Method} {Route}";
}

internal sealed record IsolationReport(IReadOnlyList<EndpointCase> Cases)
{
    private static readonly System.Text.Json.JsonSerializerOptions _indented = new() { WriteIndented = true, NewLine = "\n" };

    public IEnumerable<string> Violations => Cases.SelectMany(item => item.Violations.Select(violation => $"{item}: {violation}"));

    /// <summary>
    /// The numbers the isolation playground and the README badge show (task 2.11): no timestamps, so the committed
    /// file changes only when the endpoints or the result change.
    /// </summary>
    public string ToSummaryJson()
    {
        var routes = Cases.Select(item => item.Route).Distinct(StringComparer.Ordinal).Count();
        var violations = Violations.Count();
        var summary = new
        {
            endpointChecks = Cases.Count,
            endpoints = routes,
            withForeignRouteIds = Cases.Count(item => item.Foreign == ForeignReference.Route),
            withForeignBodyIds = Cases.Count(item => item.Foreign is ForeignReference.Body or ForeignReference.Query),
            violations,
            badge = string.Create(CultureInfo.InvariantCulture, $"{Cases.Count} endpoint checks, {violations} leaks"),
        };
        return System.Text.Json.JsonSerializer.Serialize(summary, _indented) + "\n";
    }

    public string ToMarkdown()
    {
        var text = new StringBuilder();
        text.AppendLine("### Tenant isolation suite");
        text.AppendLine();
        text.AppendLine(CultureInfo.InvariantCulture, $"**{Cases.Count} endpoint calls** checked with tenant A's credentials against tenant B's resources — "
            + $"{Cases.Count(item => item.Foreign == ForeignReference.Route)} with B's ids in the route, "
            + $"{Cases.Count(item => item.Foreign is ForeignReference.Body or ForeignReference.Query)} in the body or query, "
            + $"{Cases.Count(item => item.Foreign == ForeignReference.None)} without a foreign reference; "
            + $"{Violations.Count()} violations.");
        text.AppendLine();
        text.AppendLine("| Endpoint | Access | B's ids | Status | Result |");
        text.AppendLine("|---|---|---|---|---|");
        foreach (var item in Cases.OrderBy(item => item.Route, StringComparer.Ordinal).ThenBy(item => item.Method, StringComparer.Ordinal))
        {
            var result = item.Violations.Count == 0 ? "isolated" : string.Join("; ", item.Violations);
            text.AppendLine(CultureInfo.InvariantCulture, $"| `{item.Method} {item.Route}` | {item.Access} | {item.Foreign} | {item.Status} | {result} |");
        }

        return text.ToString();
    }
}

/// <summary>
/// The endpoint isolation suite (multi-tenancy.md §7, task 0.10): every endpoint is called with A's real session
/// (login + property selection, refresh cookie, idempotency key) and B's ids wherever the request can carry ids.
/// A call violates isolation when it answers 5xx, shows any of B's markers, succeeds with B's ids, or changes any of
/// B's rows. Endpoints are taken from the API's endpoint data source, so a new endpoint is covered without opting in.
/// </summary>
internal static class EndpointIsolationSuite
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    /// <summary>A valid 1×1 PNG for upload endpoints.</summary>
    private static readonly byte[] _onePixelPng = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8DwHwAFBQIAX8jx0gAAAABJRU5ErkJggg==");

    public static async Task<IsolationReport> RunAsync(
        ApiFactory api,
        PostgresFixture database,
        IsolationSeed seed,
        IEnumerable<RouteEndpoint> endpoints,
        CancellationToken cancellationToken)
    {
        using var client = api.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = TestTokens.BaseAddress, HandleCookies = false });
        var cases = new List<EndpointCase>();

        foreach (var endpoint in endpoints)
        {
            foreach (var method in MethodsOf(endpoint))
            {
                cases.Add(await CheckAsync(client, database, seed, endpoint, method, cancellationToken));
            }
        }

        return new IsolationReport(cases);
    }

    private static async Task<EndpointCase> CheckAsync(
        HttpClient client,
        PostgresFixture database,
        IsolationSeed seed,
        RouteEndpoint endpoint,
        string method,
        CancellationToken cancellationToken)
    {
        var route = endpoint.RoutePattern.RawText ?? endpoint.DisplayName ?? "(unnamed)";
        var access = Access(endpoint);
        var violations = new List<string>();

        var (path, unresolved) = BuildPath(endpoint.RoutePattern, seed);
        if (unresolved is not null)
        {
            violations.Add($"route parameter '{unresolved}' has no resource of tenant B in IsolationSeed — add one so the endpoint can be tested");
            return new EndpointCase(method, route, access, ForeignReference.Route, 0, violations);
        }

        var (query, queryIsForeign) = BuildQuery(endpoint, seed);
        var (body, bodyIsForeign) = BodyOverride(method, route, seed) is { } fixedBody
            ? (fixedBody, false)
            : BuildBody(endpoint.Metadata.GetMetadata<IAcceptsMetadata>()?.RequestType, seed);
        var foreign = endpoint.RoutePattern.Parameters.Count > 0 ? ForeignReference.Route
            : bodyIsForeign ? ForeignReference.Body
            : queryIsForeign ? ForeignReference.Query
            : ForeignReference.None;
        path += query;

        var session = await SignInAsAAsync(client, seed, cancellationToken);

        // Guest endpoints (ADR-0022) accept guest JWTs only: they are called as A's guest, so the check reaches the handler.
        var bearer = endpoint.Metadata.GetMetadata<GuestCapabilityMetadata>() is not null
            ? await GuestSessionOfAAsync(client, seed, cancellationToken)
            : session.AccessToken;
        var before = await ForeignDataChecksum.ComputeAsync(database, seed, cancellationToken);

        // SignalR (realtime.md): negotiate is a POST; the connection endpoint is reached with a negotiated connection —
        // the first long-polling GET or the handshake POST — or it answers 400/405 before the hub sees the caller.
        string? hubConnection = null;
        if (endpoint.Metadata.GetMetadata<HubMetadata>() is not null)
        {
            if (route.EndsWith("/negotiate", StringComparison.Ordinal))
            {
                path += "?negotiateVersion=1";
            }
            else
            {
                hubConnection = await NegotiateAsync(client, path, bearer, cancellationToken);
                path += $"?id={Uri.EscapeDataString(hubConnection ?? "none")}";
            }
        }

        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        request.Headers.Add("Cookie", $"hos_refresh={session.RefreshToken}");
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var accepts = endpoint.Metadata.GetMetadata<IAcceptsMetadata>()?.ContentTypes ?? [];
        if (accepts.FirstOrDefault(type => type.StartsWith("image/", StringComparison.Ordinal)) is { } imageType)
        {
            // Uploads (task 3.10) take the raw image: send a real one, so the check reaches B's resource, not the media type.
            request.Content = new ByteArrayContent(_onePixelPng);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue(accepts.Contains("image/png") ? "image/png" : imageType);
        }
        else if (hubConnection is not null && method == HttpMethods.Post)
        {
            request.Content = new StringContent("{\"protocol\":\"json\",\"version\":1}\u001e", Encoding.UTF8, "text/plain");
        }
        else if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: _json);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var response = await client.SendAsync(request, timeout.Token);
        var content = await response.Content.ReadAsStringAsync(cancellationToken);
        if (hubConnection is not null)
        {
            using var close = new HttpRequestMessage(HttpMethod.Delete, path);
            close.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            using var closed = await client.SendAsync(close, cancellationToken);
        }
        var after = await ForeignDataChecksum.ComputeAsync(database, seed, cancellationToken);
        var status = (int)response.StatusCode;

        if (status >= 500)
        {
            violations.Add($"answered {status}");
        }
        else if (NeverGotIn(endpoint, status, ProblemCode(content)) is { } gate)
        {
            violations.Add($"never reached the tenant check: {gate}{FieldErrors(content)}");
        }

        var leaked = seed.ForeignMarkers.Where(marker => content.Contains(marker, StringComparison.OrdinalIgnoreCase)).ToList();
        if (leaked.Count > 0)
        {
            violations.Add($"response contains tenant B data ({leaked.Count} marker(s))");
        }

        if (foreign == ForeignReference.Route && status is not (403 or 404))
        {
            violations.Add($"B's id in the route answered {status} instead of 403/404");
        }

        if (foreign is ForeignReference.Body or ForeignReference.Query && response.IsSuccessStatusCode)
        {
            violations.Add($"B's ids in the {(foreign == ForeignReference.Body ? "body" : "query")} answered {status} (success)");
        }

        if (before != after)
        {
            violations.Add("tenant B's data changed");
        }

        return new EndpointCase(method, route, access, foreign, status, violations);
    }

    /// <summary>Codes of the gates in front of a handler: an answer with one of them never reached the code that isolates tenants.</summary>
    private static readonly HashSet<string> _gateCodes = new(StringComparer.Ordinal)
    {
        "auth.unauthenticated",
        "auth.permission_denied",
        "tenant.context_missing",
    };

    /// <summary>
    /// Owner rule (2026-12-26): a check passes only when the request reached the code that must refuse tenant B — a
    /// success, or a refusal that the application itself gave (a ProblemDetails <c>code</c> for 403, 404, 409 or 422).
    /// Everything that stops a request before that — 400 (binding or validation), 401, 405, 406, 411, 413, 415, 429, a
    /// framework 404/403 without a code, or a permission/tenant gate — proves nothing and fails the check. One exception:
    /// a <c>platform.*</c> endpoint, which by design no tenant user may call, passes when its permission refuses A.
    /// </summary>
    /// <returns>Why the request never got in, or <see langword="null"/> when it reached the check.</returns>
    internal static string? NeverGotIn(RouteEndpoint endpoint, int status, string? code)
    {
        if (status is >= 200 and < 400)
        {
            return null;
        }

        var described = code is null ? $"{status} without an application error code" : $"{status} {code}";
        if (code == "auth.permission_denied" && status == 403
            && endpoint.Metadata.GetMetadata<PermissionMetadata>()?.Permission is { } permission
            && HospitalityOS.BuildingBlocks.Authorization.Permissions.IsPlatformPermission(permission))
        {
            return null;
        }

        return status is 403 or 404 or 409 or 422 && code is not null && !_gateCodes.Contains(code) ? null : $"answered {described}";
    }

    private static string? ProblemCode(string content)
    {
        if (string.IsNullOrWhiteSpace(content) || content[0] != '{')
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(content);
            return document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String
                ? code.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The endpoint's HTTP methods; an endpoint open to every method (health, SignalR) is tried with GET and POST.</summary>
    internal static IReadOnlyList<string> MethodsOf(RouteEndpoint endpoint) =>
        endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods is { Count: > 0 } methods ? [.. methods]
        : endpoint.Metadata.GetMetadata<HubMetadata>() is not null && (endpoint.RoutePattern.RawText ?? string.Empty).EndsWith("/negotiate", StringComparison.Ordinal) ? [HttpMethods.Post]
        : [HttpMethods.Get, HttpMethods.Post];

    /// <summary>A SignalR connection token for <paramref name="hubPath"/>, through the real negotiate endpoint.</summary>
    private static async Task<string?> NegotiateAsync(HttpClient client, string hubPath, string bearer, CancellationToken cancellationToken)
    {
        using var negotiate = new HttpRequestMessage(HttpMethod.Post, $"{hubPath}/negotiate?negotiateVersion=1");
        negotiate.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        using var negotiated = await client.SendAsync(negotiate, cancellationToken);
        return negotiated.IsSuccessStatusCode && (await negotiated.Content.ReadFromJsonAsync<JsonElement>(cancellationToken)).TryGetProperty("connectionToken", out var token)
            ? token.GetString()
            : null;
    }

    /// <summary>
    /// The endpoint's required query parameters (and the optional ones of simple types), as <c>?a=…&amp;b=…</c>: without them
    /// binding or validation stops the request with 400 before the handler. B's id where a parameter names a reference.
    /// </summary>
    private static (string Query, bool IsForeign) BuildQuery(RouteEndpoint endpoint, IsolationSeed seed)
    {
        var routeParameters = endpoint.RoutePattern.Parameters.Select(parameter => parameter.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var parts = new List<string>();
        var foreign = false;
        foreach (var parameter in endpoint.Metadata.GetOrderedMetadata<IParameterBindingMetadata>())
        {
            var info = parameter.ParameterInfo;
            var type = Nullable.GetUnderlyingType(info.ParameterType) ?? info.ParameterType;
            var simple = type == typeof(string) || type == typeof(Guid) || type == typeof(DateOnly) || type == typeof(DateTimeOffset) || type == typeof(TimeOnly)
                || type == typeof(int) || type == typeof(long) || type == typeof(bool) || type == typeof(decimal) || type.IsEnum;
            if (!simple || routeParameters.Contains(parameter.Name)
                || info.GetCustomAttributes(inherit: true).Any(attribute => attribute is IFromHeaderMetadata or IFromServiceMetadata or IFromBodyMetadata))
            {
                continue;
            }

            // Optional Guid filters stay out: a filter by B's id may rightly answer an empty list.
            if (type == typeof(Guid) && parameter.IsOptional)
            {
                continue;
            }

            var (value, isForeign) = BuildValue(info.ParameterType, Capitalised(parameter.Name), seed, depth: 0, owner: endpoint.DisplayName ?? string.Empty);
            if (value is null)
            {
                continue;
            }

            foreign |= isForeign;
            var text = value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : value.ToJsonString();
            parts.Add($"{Uri.EscapeDataString(parameter.Name)}={Uri.EscapeDataString(text)}");
        }

        return (parts.Count == 0 ? string.Empty : "?" + string.Join('&', parts), foreign);
    }

    private static string Capitalised(string name) => name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name[1..];

    /// <summary>A body that really gets in where generated values cannot: the sign-in and the guest exchange need real secrets.</summary>
    private static JsonObject? BodyOverride(string method, string route, IsolationSeed seed) => (method, route.TrimEnd('/')) switch
    {
        ("POST", "/api/sessions") => new JsonObject { ["email"] = seed.UserA.Email, ["password"] = seed.UserA.Password },
        ("POST", "/api/guest/sessions") => new JsonObject { ["token"] = seed.GuestSecretA },
        _ => null,
    };

    /// <summary>The field names of a validation problem, so a 400 says which generated value to fix.</summary>
    private static string FieldErrors(string content)
    {
        try
        {
            using var document = JsonDocument.Parse(content);
            return document.RootElement.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object
                ? $" (fields: {string.Join(", ", errors.EnumerateObject().Select(field => field.Name))})"
                : string.Empty;
        }
        catch (JsonException)
        {
            return string.Empty;
        }
    }

    private static string Access(RouteEndpoint endpoint) =>
        endpoint.Metadata.GetMetadata<PermissionMetadata>()?.Permission
        ?? endpoint.Metadata.GetMetadata<GuestCapabilityMetadata>()?.Capability
        ?? (endpoint.Metadata.GetMetadata<PermissionExemptionMetadata>() is not null ? "exempt" : "fallback");

    private static (string Path, string? Unresolved) BuildPath(RoutePattern pattern, IsolationSeed seed)
    {
        var path = new StringBuilder();
        string? previousLiteral = null;
        foreach (var segment in pattern.PathSegments)
        {
            path.Append('/');
            foreach (var part in segment.Parts)
            {
                switch (part)
                {
                    case RoutePatternLiteralPart literal:
                        path.Append(literal.Content);
                        previousLiteral = literal.Content;
                        break;
                    case RoutePatternParameterPart parameter:
                        var value = seed.ForeignId(parameter.Name, previousLiteral);
                        if (value is null)
                        {
                            return (string.Empty, parameter.Name);
                        }

                        path.Append(value);
                        break;
                    case RoutePatternSeparatorPart separator:
                        path.Append(separator.Content);
                        break;
                }
            }
        }

        return (path.Length == 0 ? "/" : path.ToString(), null);
    }

    /// <summary>A JSON body for the endpoint's request type: B's ids in reference properties, harmless values elsewhere.</summary>
    /// <remarks>
    /// Values are chosen to pass typical field validation (short alphanumeric strings, money as <c>"1.00" EUR</c>, lists with
    /// one element, nested records built the same way): the request must reach the handler that has to isolate the
    /// tenants — a 400 from validation would prove nothing.
    /// </remarks>
    private static (JsonObject? Body, bool IsForeign) BuildBody(Type? requestType, IsolationSeed seed)
    {
        if (requestType is null || requestType.IsPrimitive || requestType == typeof(string))
        {
            return (null, false);
        }

        return BuildObject(requestType, seed, depth: 0);
    }

    private static (JsonObject Body, bool IsForeign) BuildObject(Type type, IsolationSeed seed, int depth)
    {
        var body = new JsonObject();
        var foreign = false;
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(property => property.CanRead))
        {
            var (value, isForeign) = BuildValue(property.PropertyType, property.Name, seed, depth, type.Name);
            body[JsonNamingPolicy.CamelCase.ConvertName(property.Name)] = value;
            foreign |= isForeign;
        }

        return (body, foreign);
    }

    /// <summary>
    /// Values a validator accepts where a generic one would not (owner rule 2026-12-26: a 400 proves nothing): enum names
    /// carried as text, and number ranges, per request type and property.
    /// </summary>
    private static readonly Dictionary<(string Type, string Property), JsonNode?> _known = new()
    {
        [("CategoryPolicyBody", "Category")] = "Towels",
        [("CategoryPolicyBody", "Department")] = "Housekeeping",
        [("CategoryPolicyBody", "TargetMinutes")] = 30,
        [("CategoryPolicyBody", "Level2AfterMinutes")] = 30,

        // A towels request for B's room (the body's foreign reference); early-check-in fields stay empty.
        [("CreateServiceRequestBody", "Category")] = "Towels",
        [("CreateServiceRequestBody", "Priority")] = "Normal",
        [("CreateServiceRequestBody", "ReservationId")] = null,
        [("CreateServiceRequestBody", "RequestedTime")] = null,
        [("CreateMyRequestBody", "Category")] = "Towels",
        [("PrivacyBody", "State")] = "None",
        [("ConsentBody", "Type")] = "Marketing",
        [("PrepareHandover", "Shift")] = "Morning",

        // Concierge (task 4.1): a guest language, real tool names only (none switched off), limits in range, a phone number.
        [("KnowledgeEntryBody", "Language")] = "en",
        [("ConciergeSettingsBody", "DisabledTools")] = new JsonArray(),
        [("ConciergeSettingsBody", "MessagesPerDay")] = 50,
        [("ConciergeSettingsBody", "ToolCallsPerHour")] = 20,
        [("ConciergeSettingsBody", "ChatOrderDailyLimit")] = 150,
        [("ConciergeSettingsBody", "EmergencyNumber")] = "112",
        [("ChatMessageBody", "Language")] = "en",

        // Recovery (task 4.7): a note, a credit within any limit, the defaults' range.
        [("RecoveryActionBody", "Kind")] = "Note",
        [("SetServiceRequestPriorityBody", "Priority")] = "High",
        [("RuleBody", "Trigger")] = "dining.stock-low",
        [("DryRunBody", "Trigger")] = "dining.stock-low",
        [("DryRunBody", "Conditions")] = null,
        [("DryRunBody", "Actions")] = null,
        [("RuleBody", "Conditions")] = null,
        [("RuleBody", "Actions")] = new JsonArray(new JsonObject { ["type"] = "notify", ["params"] = new JsonObject { ["audience"] = "FoodAndBeverage", ["message"] = "Isolation check" } }),
        [("FeatureFlagBody", "Scope")] = "Property",
        [("AutomationSettingsBody", "RuleHourlyLimit")] = 30,
        [("AutomationSettingsBody", "PropertyHourlyLimit")] = 200,
        [("RecoveryCreditBody", "Amount")] = 10,
        [("RecoverySettingsBody", "UnresolvedHours")] = 2,
        [("RecoverySettingsBody", "Threshold")] = 60,
        [("RecoverySettingsBody", "Weights")] = new JsonObject(),
    };

    private static (JsonNode? Value, bool IsForeign) BuildValue(Type declaredType, string name, IsolationSeed seed, int depth, string owner)
    {
        if (_known.TryGetValue((owner, name), out var known))
        {
            return (known?.DeepClone(), false);
        }

        var type = Nullable.GetUnderlyingType(declaredType) ?? declaredType;
        if (type == typeof(Guid))
        {
            var id = seed.ForeignBodyId(name);
            return ((id ?? Guid.CreateVersion7()).ToString(), id is not null);
        }

        if (type == typeof(string))
        {
            return (name switch
            {
                _ when name.EndsWith("Currency", StringComparison.Ordinal) => "EUR",
                _ when name.EndsWith("Amount", StringComparison.Ordinal) || name.EndsWith("Limit", StringComparison.Ordinal) => "1.00",
                _ when name.EndsWith("Email", StringComparison.Ordinal) => "probe@example.test",
                _ when name.EndsWith("Password", StringComparison.Ordinal) => seed.UserA.Password,
                _ when name.EndsWith("Language", StringComparison.Ordinal) => "en",
                _ when name.EndsWith("Phone", StringComparison.Ordinal) => "+44 20 7946 0000",
                _ when name.EndsWith("TimeZoneId", StringComparison.Ordinal) => "Europe/Istanbul",
                _ when name == "RoleCode" => "REC",
                _ when name.EndsWith("Code", StringComparison.Ordinal) => "PROBE1",
                _ => "Probe1",
            }, false);
        }

        if (type == typeof(bool))
        {
            return (false, false);
        }

        if (type == typeof(int) || type == typeof(long) || type == typeof(uint) || type == typeof(decimal) || type == typeof(double))
        {
            return (1, false);
        }

        if (type == typeof(DateOnly))
        {
            // End dates after start dates (departure > arrival), so date-range validation lets the request through.
            var days = name.EndsWith("Departure", StringComparison.OrdinalIgnoreCase) || name.EndsWith("To", StringComparison.Ordinal) ? 2 : 1;
            return (DateOnly.FromDateTime(TestClock.Now.UtcDateTime).AddDays(days).ToString("O", CultureInfo.InvariantCulture), false);
        }

        if (type == typeof(TimeOnly))
        {
            return ("12:00:00", false);
        }

        if (type == typeof(DateTimeOffset) || type == typeof(DateTime))
        {
            return (TestClock.Now.ToString("O", CultureInfo.InvariantCulture), false);
        }

        if (type.IsEnum)
        {
            // The last member: with the other harmless values it satisfies today's cross-field rules (a Fixed penalty
            // of 1, a Percent of 1), where the first (FirstNight, which must be 0) would stop the request at validation.
            return (Enum.GetNames(type).LastOrDefault(), false);
        }

        // Texts per language (task 3.4: menus, outlets): one English entry.
        if (type.IsGenericType && type.GetGenericTypeDefinition() is var definition
            && (definition == typeof(Dictionary<,>) || definition == typeof(IReadOnlyDictionary<,>) || definition == typeof(IDictionary<,>))
            && type.GetGenericArguments()[0] == typeof(string))
        {
            var (text, isForeign) = BuildValue(type.GetGenericArguments()[1], name, seed, depth, owner);
            return (new JsonObject { ["en"] = text }, isForeign);
        }

        // Lists: one element; "RoomTypeIds" references what "RoomTypeId" would.
        var element = type.IsArray ? type.GetElementType()
            : type.IsGenericType && typeof(System.Collections.IEnumerable).IsAssignableFrom(type) ? type.GetGenericArguments()[0]
            : null;
        if (element is not null)
        {
            var (item, isForeign) = BuildValue(element, name.EndsWith('s') ? name[..^1] : name, seed, depth, owner);
            return (new JsonArray(item), isForeign);
        }

        if (type.IsClass && depth < 3)
        {
            var (nested, isForeign) = BuildObject(type, seed, depth + 1);
            return (nested, isForeign);
        }

        return (null, false);
    }

    /// <summary>A guest JWT of A's in-house guest, through the real exchange endpoint.</summary>
    private static async Task<string> GuestSessionOfAAsync(HttpClient client, IsolationSeed seed, CancellationToken cancellationToken)
    {
        using var exchange = await client.PostAsJsonAsync("/api/guest/sessions", new { token = seed.GuestSecretA }, cancellationToken);
        exchange.EnsureSuccessStatusCode();
        return (await exchange.Content.ReadFromJsonAsync<JsonElement>(cancellationToken)).GetProperty("accessToken").GetString()!;
    }

    /// <summary>A fresh session of A's user in A's property, through the real sign-in endpoints.</summary>
    private static async Task<(string AccessToken, string RefreshToken)> SignInAsAAsync(HttpClient client, IsolationSeed seed, CancellationToken cancellationToken)
    {
        using var login = await client.PostAsJsonAsync("/api/sessions", new { email = seed.UserA.Email, password = seed.UserA.Password }, cancellationToken);
        login.EnsureSuccessStatusCode();
        var refreshToken = login.Headers.GetValues("Set-Cookie").Single().Split(';')[0]["hos_refresh=".Length..];
        var organisationToken = (await login.Content.ReadFromJsonAsync<JsonElement>(cancellationToken)).GetProperty("accessToken").GetString()!;

        using var select = new HttpRequestMessage(HttpMethod.Post, "/api/sessions/current/select-property")
        {
            Content = JsonContent.Create(new { tenantId = seed.A.TenantId.Value, propertyId = seed.A.PropertyId.Value }),
        };
        select.Headers.Authorization = new AuthenticationHeaderValue("Bearer", organisationToken);
        using var selected = await client.SendAsync(select, cancellationToken);
        selected.EnsureSuccessStatusCode();
        var propertyToken = (await selected.Content.ReadFromJsonAsync<JsonElement>(cancellationToken)).GetProperty("accessToken").GetString()!;

        return (propertyToken, refreshToken);
    }
}
