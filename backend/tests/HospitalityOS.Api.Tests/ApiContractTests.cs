using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using HospitalityOS.IntegrationTests;

namespace HospitalityOS.Api.Tests;

/// <summary>
/// The OpenAPI document is the contract of the generated frontend client (conventions.md §3, Q5). The committed copy in
/// <c>frontend/libs/shared/api-client/openapi.json</c> must equal what the endpoints describe; otherwise the client
/// would drift from the API. Regenerate with <c>HOS_UPDATE_OPENAPI=1 dotnet test</c> (then <c>npm run api:generate</c>
/// in <c>frontend/</c>).
/// </summary>
public sealed class ApiContractTests(PostgresFixture database)
{
    public const string UpdateVariable = "HOS_UPDATE_OPENAPI";

    private static readonly JsonSerializerOptions _indented = new()
    {
        WriteIndented = true,
        // Readable diffs: keep `+`, backticks and non-ASCII as they are (the file is data, never embedded in HTML).
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Written next to the test assembly when the committed document is stale.</summary>
    public const string ServedDocumentFileName = "openapi.served.json";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Committed_openapi_document_matches_the_endpoints()
    {
        await using var api = new ApiFactory(database, settings: new Dictionary<string, string> { ["OpenApi:Enabled"] = "true" });
        using var client = api.CreateClient();

        var served = await client.GetStringAsync(new Uri("/openapi/v1.json", UriKind.Relative), Token);
        var actual = Normalize(served);
        var path = CommittedDocumentPath();

        if (Environment.GetEnvironmentVariable(UpdateVariable) == "1")
        {
            await File.WriteAllTextAsync(path, actual, Token);
        }

        Assert.True(File.Exists(path), $"Missing {path}. Run the backend tests with {UpdateVariable}=1 to create it.");
        var committed = (await File.ReadAllTextAsync(path, Token)).ReplaceLineEndings("\n");
        if (committed != actual)
        {
            // CI uploads it as the artifact "openapi-served", so a machine without Docker can still update the contract.
            await File.WriteAllTextAsync(Path.Combine(AppContext.BaseDirectory, ServedDocumentFileName), actual, Token);
        }

        Assert.True(
            committed == actual,
            $"{path} is out of date. Run the backend tests with {UpdateVariable}=1, then `npm run api:generate` in frontend/, and commit both. "
            + FirstDifference(committed, actual));
    }

    /// <summary>The first differing line, so a mismatch that only happens on another machine (CI) can be diagnosed.</summary>
    private static string FirstDifference(string committed, string actual)
    {
        const char LineFeed = (char)10;
        var expected = committed.Split(LineFeed);
        var served = actual.Split(LineFeed);
        for (var line = 0; line < Math.Max(expected.Length, served.Length); line++)
        {
            var left = line < expected.Length ? expected[line] : "(end of file)";
            var right = line < served.Length ? served[line] : "(end of file)";
            if (left != right)
            {
                return $"First difference at line {line + 1}: committed `{left.Trim()}`, served `{right.Trim()}`.";
            }
        }

        return string.Empty;
    }

    [Fact]
    public async Task Document_is_not_served_unless_enabled()
    {
        using var client = database.Api.CreateClient();

        using var response = await client.GetAsync(new Uri("/openapi/v1.json", UriKind.Relative), Token);

        Assert.False(response.IsSuccessStatusCode);
    }

    /// <summary>Indented JSON with LF line endings and a final newline, so the committed file diffs cleanly (and passes Prettier).</summary>
    private static string Normalize(string json) =>
        JsonNode.Parse(json)!.ToJsonString(_indented).ReplaceLineEndings("\n") + "\n";

    private static string CommittedDocumentPath()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var frontend = Path.Combine(directory.FullName, "frontend");
            if (Directory.Exists(frontend) && Directory.Exists(Path.Combine(directory.FullName, "backend")))
            {
                return Path.Combine(frontend, "libs", "shared", "api-client", "openapi.json");
            }
        }

        throw new InvalidOperationException("Repository root (with backend/ and frontend/) not found above " + AppContext.BaseDirectory);
    }
}
