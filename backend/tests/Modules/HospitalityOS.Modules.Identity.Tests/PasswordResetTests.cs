using System.Net;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.IntegrationTests;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HospitalityOS.Modules.Identity.Tests;

/// <summary>
/// Task 3.8, forgot password (ADR-0024): the link by e-mail, a new password that ends every session and the lockout,
/// and the owner's break attempts — a reused or expired link, an earlier link after a newer one, a link only ever
/// resetting its own user (another tenant's user stays untouched), the same answer for known and unknown e-mails, and
/// the rate limits per IP and per account.
/// </summary>
public sealed class PasswordResetTests(PostgresFixture database)
{
    private const string NewPassword = "Night-Audit-2027";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Reset_link_sets_a_new_password_ends_every_session_and_the_lockout()
    {
        var tenant = await database.CreateTenantAsync(Token);
        var user = await database.CreateStaffAsync(tenant, "REC", Token);
        using var client = SessionApi.Client(database.Api);
        var before = await SessionApi.LoginAsync(client, user, Token);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await SessionApi.LoginAsync(client, user.Email, "wrong-password", Token);
        }

        var secret = await RequestAsync(user.Email);
        var reset = await ConfirmAsync(secret, NewPassword);

        Assert.Equal(HttpStatusCode.NoContent, reset.Status);
        Assert.Equal(HttpStatusCode.OK, (await SessionApi.LoginAsync(client, user.Email, NewPassword, Token)).Status);
        Assert.Equal("auth.invalid_credentials", (await SessionApi.LoginAsync(client, user, Token)).Code);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SessionApi.RefreshAsync(client, before.RefreshToken, Token)).Status);
        Assert.Equal(GuestSecret.Hash(secret), await SqlHelpers.ScalarAsync<byte[]>(database.SuperuserConnectionString, "SELECT token_hash FROM identity.password_reset_tokens WHERE user_id = @u", Token, ("u", user.UserId)));
    }

    [Fact]
    public async Task Break_a_used_expired_or_superseded_link_is_refused()
    {
        var tenant = await database.CreateTenantAsync(Token);
        var used = await database.CreateStaffAsync(tenant, "HK", Token);
        var expired = await database.CreateStaffAsync(tenant, "HK", Token);
        var superseded = await database.CreateStaffAsync(tenant, "HK", Token);

        var usedLink = await RequestAsync(used.Email);
        Assert.Equal(HttpStatusCode.NoContent, (await ConfirmAsync(usedLink, NewPassword)).Status);
        Assert.Equal("identity.reset_link_invalid", (await ConfirmAsync(usedLink, "Another-Pass-2027")).Code);

        var expiredLink = await RequestAsync(expired.Email);
        await database.ExecuteAsSuperuserAsync("UPDATE identity.password_reset_tokens SET expires_at = created_at - interval '1 second' WHERE user_id = @u", Token, ("u", expired.UserId));
        Assert.Equal("identity.reset_link_invalid", (await ConfirmAsync(expiredLink, NewPassword)).Code);

        // A newer link invalidates the earlier unused one (owner, 2026-12-24).
        var first = await RequestAsync(superseded.Email);
        var second = await RequestAsync(superseded.Email, count: 2);
        Assert.Equal("identity.reset_link_invalid", (await ConfirmAsync(first, NewPassword)).Code);
        Assert.Equal(HttpStatusCode.NoContent, (await ConfirmAsync(second, NewPassword)).Status);

        Assert.Equal("identity.reset_link_invalid", (await ConfirmAsync(GuestSecret.New(32), NewPassword)).Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await ConfirmAsync(second, "short")).Status);
    }

    [Fact]
    public async Task Break_a_link_resets_only_its_own_user_never_another_tenants()
    {
        var tenantA = await database.CreateTenantAsync(Token);
        var tenantB = await database.CreateTenantAsync(Token);
        var userA = await database.CreateStaffAsync(tenantA, "REC", Token);
        var userB = await database.CreateStaffAsync(tenantB, "GM", Token);
        using var client = SessionApi.Client(database.Api);
        var linkA = await RequestAsync(userA.Email);

        // The body carries no user and no e-mail: there is nothing to point A's link at B. Extra fields are ignored.
        using var anonymous = AnonymousClient();
        var reset = await anonymous.PostJsonAsync("/api/password-resets/confirmations", new { token = linkA, newPassword = NewPassword, email = userB.Email, userId = userB.UserId }, Token);

        Assert.Equal(HttpStatusCode.NoContent, reset.Status);
        Assert.Equal(HttpStatusCode.OK, (await SessionApi.LoginAsync(client, userB, Token)).Status);
        Assert.Equal("auth.invalid_credentials", (await SessionApi.LoginAsync(client, userB.Email, NewPassword, Token)).Code);
        Assert.Equal(HttpStatusCode.OK, (await SessionApi.LoginAsync(client, userA.Email, NewPassword, Token)).Status);

        // An invitation link is not a reset link (different tables), and B's tenant invitation does not reset anyone.
        using var managerB = await database.SignInAsync(tenantB, "GM", Token);
        var invitee = $"invitee-{Guid.NewGuid():N}@example.test";
        await managerB.PostJsonAsync("/api/invitations", new { email = invitee, roleCode = "HK", propertyId = tenantB.PropertyId.Value }, Token);
        var invitation = CapturingEmailSender.SecretOf(await database.Api.Emails.LatestToAsync(invitee, Token));
        Assert.Equal("identity.reset_link_invalid", (await ConfirmAsync(invitation, NewPassword)).Code);
    }

    [Fact]
    public async Task Break_the_reset_form_answers_the_same_for_known_unknown_and_disabled_emails()
    {
        var tenant = await database.CreateTenantAsync(Token);
        var known = await database.CreateStaffAsync(tenant, "REC", Token);
        var disabled = await database.CreateUserAsync(Token, active: false);
        var unknown = $"nobody-{Guid.NewGuid():N}@example.test";

        var answers = new List<HttpResponseMessage>();
        foreach (var email in new[] { known.Email, unknown, disabled.Email })
        {
            using var client = AnonymousClient();
            answers.Add(await client.PostAsync("/api/password-resets", JsonContent(new { email }), Token));
        }

        var shapes = new List<string>();
        foreach (var answer in answers)
        {
            shapes.Add($"{(int)answer.StatusCode} {answer.Content.Headers.ContentType} {answer.Content.Headers.ContentLength} [{await answer.Content.ReadAsStringAsync(Token)}] {answer.Headers.CacheControl}");
            answer.Dispose();
        }

        Assert.Equal(HttpStatusCode.Accepted, (HttpStatusCode)int.Parse(shapes[0][..3], System.Globalization.CultureInfo.InvariantCulture));
        Assert.All(shapes, shape => Assert.Equal(shapes[0], shape));
        await database.Api.Emails.LatestToAsync(known.Email, Token);
        Assert.Empty(database.Api.Emails.To(unknown));
        Assert.Empty(database.Api.Emails.To(disabled.Email));
    }

    [Fact]
    public async Task Break_reset_requests_are_limited_per_ip_and_per_account()
    {
        // Per account: the fourth request within the hour answers the same 202 but sends nothing.
        var tenant = await database.CreateTenantAsync(Token);
        var user = await database.CreateStaffAsync(tenant, "HK", Token);
        for (var request = 0; request < 4; request++)
        {
            using var client = AnonymousClient();
            Assert.Equal(HttpStatusCode.Accepted, (await client.PostJsonAsync("/api/password-resets", new { email = user.Email }, Token)).Status);
        }

        await database.Api.Emails.LatestToAsync(user.Email, Token, count: 3);
        await Task.Delay(300, Token); // the queue is fast; a fourth message would be there by now
        Assert.Equal(3, database.Api.Emails.To(user.Email).Count);

        // Per IP: the configured limit, then 429 with Retry-After.
        await using var limited = new ApiFactory(database, settings: new Dictionary<string, string>
        {
            ["RateLimiting:Enabled"] = "true",
            ["RateLimiting:PasswordResetsPerMinute"] = "3",
        });
        await limited.StartAsync();
        using var fromOneIp = limited.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = TestTokens.BaseAddress });
        var statuses = new List<HttpStatusCode>();
        for (var request = 0; request < 4; request++)
        {
            statuses.Add((await fromOneIp.PostJsonAsync("/api/password-resets", new { email = $"x{request}@example.test" }, Token)).Status);
        }

        Assert.Equal([HttpStatusCode.Accepted, HttpStatusCode.Accepted, HttpStatusCode.Accepted, HttpStatusCode.TooManyRequests], statuses);
    }

    // ---------- Helpers ----------

    private HttpClient AnonymousClient() =>
        database.Api.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = TestTokens.BaseAddress, HandleCookies = false });

    private static StringContent JsonContent(object body) =>
        new(System.Text.Json.JsonSerializer.Serialize(body), System.Text.Encoding.UTF8, "application/json");

    private async Task<string> RequestAsync(string email, int count = 1)
    {
        using var client = AnonymousClient();
        Assert.Equal(HttpStatusCode.Accepted, (await client.PostJsonAsync("/api/password-resets", new { email }, Token)).Status);
        return CapturingEmailSender.SecretOf(await database.Api.Emails.LatestToAsync(email, Token, count));
    }

    private async Task<ApiResponse> ConfirmAsync(string token, string newPassword)
    {
        using var client = AnonymousClient();
        return await client.PostJsonAsync("/api/password-resets/confirmations", new { token, newPassword }, Token);
    }
}
