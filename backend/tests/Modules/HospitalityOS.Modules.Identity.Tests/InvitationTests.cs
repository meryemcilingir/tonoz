using System.Net;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.IntegrationTests;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HospitalityOS.Modules.Identity.Tests;

/// <summary>
/// Task 3.8, invitations (ADR-0024) against the real API and PostgreSQL: the e-mail through the mail queue, acceptance
/// for a new e-mail (name + password) and for an existing account (sign in first, the e-mail must match), the link
/// stored only as a hash, and the owner's break attempts — a reused, expired, revoked or replaced link, a role or
/// property the inviter does not hold, another account accepting, and a failed SMTP send shown as failed.
/// </summary>
public sealed class InvitationTests(PostgresFixture database)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task New_email_accepts_with_name_and_password_and_signs_in_to_the_invited_hotel_and_role()
    {
        var tenant = await database.CreateTenantAsync(Token);
        using var manager = await database.SignInAsync(tenant, "GM", Token);
        var email = NewEmail();

        var invited = await manager.PostJsonAsync("/api/invitations", new { email, roleCode = "REC", propertyId = tenant.PropertyId.Value, language = "tr" }, Token);
        var secret = CapturingEmailSender.SecretOf(await database.Api.Emails.LatestToAsync(email, Token));
        var preview = await AnonymousAsync("/api/invitations/lookup", new { token = secret });
        var accepted = await AnonymousAsync("/api/invitations/acceptances", new { token = secret, displayName = "Defne Kaya", password = "Lobby-Bell-2026" });
        using var client = SessionApi.Client(database.Api);
        var login = await SessionApi.LoginAsync(client, email, "Lobby-Bell-2026", Token);

        Assert.Equal(HttpStatusCode.Created, invited.Status);
        Assert.Equal("Pending", invited.Body.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.OK, preview.Status);
        Assert.False(preview.Body.GetProperty("accountExists").GetBoolean());
        Assert.Equal("REC", preview.Body.GetProperty("roleCode").GetString());
        Assert.Equal(HttpStatusCode.OK, accepted.Status);
        Assert.Equal(tenant.PropertyId.Value, accepted.Body.GetProperty("propertyId").GetGuid());
        Assert.Equal(HttpStatusCode.OK, login.Status);
        Assert.Equal(tenant.TenantId.Value.ToString(), login.Claim("tid"));
        Assert.Equal(tenant.PropertyId.Value.ToString(), login.Claim("pid"));

        // The e-mail speaks the chosen language and carries the link only in the fragment.
        var mail = database.Api.Emails.To(email)[^1];
        Assert.Contains("davet", mail.Subject, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("/accept-invitation#t=", mail.TextBody, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, mail.ToString(), StringComparison.Ordinal);

        // Stored as a hash only; the invitation is accepted and lists as such (e-mail sent).
        Assert.Equal(GuestSecret.Hash(secret), await SqlHelpers.ScalarAsync<byte[]>(database.SuperuserConnectionString, "SELECT token_hash FROM identity.invitations WHERE normalized_email = upper(@e)", Token, ("e", email)));
        Assert.Equal(0L, await SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM identity.invitations i WHERE i::text LIKE '%' || @s || '%'", Token, ("s", secret)));
        var listed = (await manager.GetJsonAsync("/api/invitations", Token)).Body.EnumerateArray().Single(item => item.GetProperty("email").GetString() == email);
        Assert.Equal("Accepted", listed.GetProperty("status").GetString());
        Assert.Equal("Sent", listed.GetProperty("emailStatus").GetString());
    }

    [Fact]
    public async Task Break_a_used_expired_revoked_or_replaced_link_is_not_valid()
    {
        var tenant = await database.CreateTenantAsync(Token);
        using var manager = await database.SignInAsync(tenant, "GM", Token);

        // Used: the second acceptance (and its preview) find nothing.
        var used = await InviteAsync(manager, tenant, NewEmail(), "HK");
        Assert.Equal(HttpStatusCode.OK, (await AcceptNewAsync(used)).Status);
        Assert.Equal("identity.invitation_invalid", (await AcceptNewAsync(used)).Code);
        Assert.Equal("identity.invitation_invalid", (await AnonymousAsync("/api/invitations/lookup", new { token = used })).Code);

        // Expired (7 days): moved into the past in the database.
        var expiredEmail = NewEmail();
        var expired = await InviteAsync(manager, tenant, expiredEmail, "HK");
        await database.ExecuteAsSuperuserAsync("UPDATE identity.invitations SET expires_at = created_at - interval '1 second' WHERE normalized_email = upper(@e)", Token, ("e", expiredEmail));
        Assert.Equal("identity.invitation_invalid", (await AcceptNewAsync(expired)).Code);
        Assert.Contains((await manager.GetJsonAsync("/api/invitations", Token)).Body.EnumerateArray(), item => item.GetProperty("email").GetString() == expiredEmail && item.GetProperty("status").GetString() == "Expired");

        // Revoked by the hotel.
        var revokedEmail = NewEmail();
        var revoked = await InviteAsync(manager, tenant, revokedEmail, "HK");
        var id = await InvitationIdAsync(manager, revokedEmail);
        Assert.Equal(HttpStatusCode.NoContent, (await manager.DeleteJsonAsync($"/api/invitations/{id}", Token)).Status);
        Assert.Equal("identity.invitation_invalid", (await AcceptNewAsync(revoked)).Code);

        // Replaced: inviting the same e-mail again ends the earlier link; the new one works.
        var replacedEmail = NewEmail();
        var first = await InviteAsync(manager, tenant, replacedEmail, "HK");
        var second = await InviteAsync(manager, tenant, replacedEmail, "HK", count: 2);
        Assert.Equal("identity.invitation_invalid", (await AcceptNewAsync(first)).Code);
        Assert.Equal(HttpStatusCode.OK, (await AcceptNewAsync(second)).Status);

        // Garbage and oversized links locate no tenant.
        Assert.Equal("identity.invitation_invalid", (await AcceptNewAsync(GuestSecret.New(32))).Code);
        Assert.Equal("identity.invitation_invalid", (await AcceptNewAsync(new string('a', 5000))).Code);
    }

    [Fact]
    public async Task Existing_account_signs_in_then_accepts_and_another_account_is_refused()
    {
        var tenant = await database.CreateTenantAsync(Token);
        var otherTenant = await database.CreateTenantAsync(Token);
        using var manager = await database.SignInAsync(tenant, "GM", Token);
        var existing = await database.CreateStaffAsync(otherTenant, "HK", Token);
        var stranger = await database.CreateStaffAsync(otherTenant, "HK", Token);
        var secret = await InviteAsync(manager, tenant, existing.Email, "REC");

        // The page learns that an account exists; the anonymous acceptance refuses to set a password for it.
        Assert.True((await AnonymousAsync("/api/invitations/lookup", new { token = secret })).Body.GetProperty("accountExists").GetBoolean());
        Assert.Equal("identity.invitation_sign_in_required", (await AcceptNewAsync(secret)).Code);

        // Signed in as somebody else (whatever tenant their token is for): "this invitation is for another account".
        using var asStranger = await SignedInAsync(stranger);
        var refused = await asStranger.PostJsonAsync("/api/invitations/acceptances/current-user", new { token = secret }, Token);
        Assert.Equal(HttpStatusCode.Forbidden, refused.Status);
        Assert.Equal("identity.invitation_other_account", refused.Code);

        // The invited account: its token names the other tenant, the membership still lands in the invitation's tenant.
        using var asInvited = await SignedInAsync(existing);
        var accepted = await asInvited.PostJsonAsync("/api/invitations/acceptances/current-user", new { token = secret }, Token);
        Assert.Equal(HttpStatusCode.OK, accepted.Status);
        Assert.Equal(tenant.TenantId.Value, accepted.Body.GetProperty("tenantId").GetGuid());
        var selected = await asInvited.PostJsonAsync("/api/sessions/current/select-property", new { tenantId = tenant.TenantId.Value, propertyId = tenant.PropertyId.Value }, Token);
        Assert.Equal(HttpStatusCode.OK, selected.Status);
        Assert.Equal(0L, await SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM identity.memberships WHERE user_id = @u AND tenant_id = @t", Token, ("u", stranger.UserId), ("t", tenant.TenantId.Value)));
        Assert.Equal("REC", await SqlHelpers.ScalarAsync<string>(database.SuperuserConnectionString, "SELECT role_code FROM identity.role_assignments WHERE user_id = @u AND tenant_id = @t", Token, ("u", existing.UserId), ("t", tenant.TenantId.Value)));
        Assert.Equal("identity.invitation_invalid", (await asInvited.PostJsonAsync("/api/invitations/acceptances/current-user", new { token = secret }, Token)).Code);
    }

    [Fact]
    public async Task Break_an_inviter_never_grants_a_role_or_property_they_do_not_hold()
    {
        var tenant = await database.CreateTenantAsync(Token);
        var otherProperty = await database.CreatePropertyAsync(tenant.TenantId, Token);
        using var housekeeping = await database.SignInAsync(tenant, "HKS", Token);
        using var frontOffice = await database.SignInAsync(tenant, "FDM", Token);
        using var manager = await database.SignInAsync(tenant, "GM", Token);
        using var receptionist = await database.SignInAsync(tenant, "REC", Token);

        // HKS: only housekeepers; a GM (or a receptionist) is above or outside their department.
        Assert.Equal("identity.role_not_grantable", (await InviteRawAsync(housekeeping, tenant.PropertyId.Value, "GM")).Code);
        Assert.Equal("identity.role_not_grantable", (await InviteRawAsync(housekeeping, tenant.PropertyId.Value, "REC")).Code);
        Assert.Equal(HttpStatusCode.Created, (await InviteRawAsync(housekeeping, tenant.PropertyId.Value, "HK")).Status);

        // FDM: receptionists of this hotel only — never for another property, never organisation-wide.
        Assert.Equal("identity.invite_other_property", (await InviteRawAsync(frontOffice, otherProperty.Value, "REC")).Code);
        Assert.Equal("identity.role_not_grantable", (await InviteRawAsync(frontOffice, null, "REC")).Code);
        Assert.Equal("identity.role_not_grantable", (await InviteRawAsync(frontOffice, tenant.PropertyId.Value, "FDM")).Code);
        Assert.Equal(HttpStatusCode.Created, (await InviteRawAsync(frontOffice, tenant.PropertyId.Value, "REC")).Status);

        // GM: never an owner, never organisation scope; a receptionist has no staff.invite at all.
        Assert.Equal("identity.role_not_grantable", (await InviteRawAsync(manager, tenant.PropertyId.Value, "OW")).Code);
        Assert.Equal("identity.role_not_grantable", (await InviteRawAsync(manager, null, "HK")).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await InviteRawAsync(receptionist, tenant.PropertyId.Value, "REC")).Status);

        // What the form offers is exactly what the server accepts.
        var roles = (await frontOffice.GetJsonAsync("/api/invitations/grantable-roles", Token)).Body;
        Assert.Equal(["REC"], roles.GetProperty("roles").EnumerateArray().Select(role => role.GetString()));
        Assert.False(roles.GetProperty("organization").GetBoolean());

        // Nothing was written for the refused attempts.
        Assert.Equal(2L, await SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM identity.invitations WHERE tenant_id = @t", Token, ("t", tenant.TenantId.Value)));
    }

    [Fact]
    public async Task Owner_invites_organisation_wide_and_the_invitee_covers_every_property()
    {
        var tenant = await database.CreateTenantAsync(Token);
        using var owner = await database.SignInAsync(tenant, "OW", Token, propertyScoped: false);
        var email = NewEmail();

        var invited = await owner.PostJsonAsync("/api/invitations", new { email, roleCode = "GM", propertyId = (Guid?)null }, Token);
        Assert.Equal(HttpStatusCode.Created, invited.Status);
        Assert.Equal("Organization", invited.Body.GetProperty("scope").GetString());
        Assert.Equal(HttpStatusCode.OK, (await AcceptNewAsync(CapturingEmailSender.SecretOf(await database.Api.Emails.LatestToAsync(email, Token)))).Status);
        Assert.Equal("Organization", await SqlHelpers.ScalarAsync<string>(database.SuperuserConnectionString, "SELECT a.scope_type FROM identity.role_assignments a JOIN identity.users u ON u.id = a.user_id WHERE u.normalized_email = upper(@e)", Token, ("e", email)));
    }

    [Fact]
    public async Task Owner_grants_sensitive_permissions_they_do_not_hold_and_each_such_invite_is_a_security_event()
    {
        var tenant = await database.CreateTenantAsync(Token);
        using var owner = await database.SignInAsync(tenant, "OW", Token, propertyScoped: false);
        using var manager = await database.SignInAsync(tenant, "GM", Token);

        // OW lacks guests.view-sensitive, REC carries it: allowed (OW is the accountable top) and logged.
        Assert.Equal(HttpStatusCode.Created, (await InviteRawAsync(owner, tenant.PropertyId.Value, "REC")).Status);
        // Nothing sensitive in HK; GM holds every sensitive permission of REC: no such event for either.
        Assert.Equal(HttpStatusCode.Created, (await InviteRawAsync(owner, tenant.PropertyId.Value, "HK")).Status);
        Assert.Equal(HttpStatusCode.Created, (await InviteRawAsync(manager, tenant.PropertyId.Value, "REC")).Status);

        var events = await SqlHelpers.ScalarAsync<string>(
            database.SuperuserConnectionString,
            "SELECT string_agg(outcome, ',') FROM audit.security_events WHERE tenant_id = @t AND kind = 'invitation.sensitive_permission_granted_via_owner_invite'",
            Token,
            ("t", tenant.TenantId.Value));
        Assert.Equal("REC", events);
    }

    [Fact]
    public async Task Break_invitations_of_another_tenant_cannot_be_listed_resent_or_revoked()
    {
        var tenantA = await database.CreateTenantAsync(Token);
        var tenantB = await database.CreateTenantAsync(Token);
        using var managerA = await database.SignInAsync(tenantA, "GM", Token);
        using var managerB = await database.SignInAsync(tenantB, "GM", Token);
        var email = NewEmail();
        await InviteAsync(managerA, tenantA, email, "HK");
        var id = await InvitationIdAsync(managerA, email);

        Assert.DoesNotContain((await managerB.GetJsonAsync("/api/invitations", Token)).Body.EnumerateArray(), item => item.GetProperty("email").GetString() == email);
        Assert.Equal(HttpStatusCode.NotFound, (await managerB.DeleteJsonAsync($"/api/invitations/{id}", Token)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await managerB.PostJsonAsync($"/api/invitations/{id}/resend", new { }, Token)).Status);
        Assert.Equal("Pending", (await managerA.GetJsonAsync("/api/invitations", Token)).Body.EnumerateArray().Single(item => item.GetProperty("id").GetGuid() == id).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Failed_smtp_send_shows_as_failed_and_a_resend_delivers_a_new_link()
    {
        // Its own API: the sender fails for this host only.
        await using var api = new ApiFactory(database);
        await api.StartAsync();
        var tenant = await database.CreateTenantAsync(Token);
        using var manager = await database.SignInAsync(tenant, "GM", Token, api: api);
        var email = NewEmail();
        api.Emails.Failing = true;

        var invited = await manager.PostJsonAsync("/api/invitations", new { email, roleCode = "HK", propertyId = tenant.PropertyId.Value }, Token);
        var id = invited.Body.GetProperty("id").GetGuid();
        var failed = await Eventually.UntilAsync(
            async () => (await manager.GetJsonAsync("/api/invitations", Token)).Body.EnumerateArray().Single(item => item.GetProperty("id").GetGuid() == id).GetProperty("emailStatus").GetString(),
            status => status == "Failed",
            Token);
        Assert.Equal("Failed", failed);
        Assert.Empty(api.Emails.To(email));

        api.Emails.Failing = false;
        var resent = await manager.PostJsonAsync($"/api/invitations/{id}/resend", new { }, Token);
        Assert.Equal(HttpStatusCode.OK, resent.Status);
        var newId = resent.Body.GetProperty("id").GetGuid();
        var secret = CapturingEmailSender.SecretOf(await api.Emails.LatestToAsync(email, Token));
        var sent = await Eventually.UntilAsync(
            async () => (await manager.GetJsonAsync("/api/invitations", Token)).Body.EnumerateArray().Single(item => item.GetProperty("id").GetGuid() == newId).GetProperty("emailStatus").GetString(),
            status => status == "Sent",
            Token);
        Assert.Equal("Sent", sent);
        using var anonymous = api.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = TestTokens.BaseAddress });
        Assert.Equal(HttpStatusCode.OK, (await anonymous.PostJsonAsync("/api/invitations/lookup", new { token = secret }, Token)).Status);
        Assert.DoesNotContain((await manager.GetJsonAsync("/api/invitations", Token)).Body.EnumerateArray(), item => item.GetProperty("id").GetGuid() == id);
    }

    // ---------- Helpers ----------

    private static string NewEmail() => $"invitee-{Guid.NewGuid():N}@example.test";

    private async Task<string> InviteAsync(HttpClient inviter, SeededTenant tenant, string email, string role, int count = 1)
    {
        var response = await inviter.PostJsonAsync("/api/invitations", new { email, roleCode = role, propertyId = tenant.PropertyId.Value }, Token);
        Assert.Equal(HttpStatusCode.Created, response.Status);
        return CapturingEmailSender.SecretOf(await database.Api.Emails.LatestToAsync(email, Token, count));
    }

    private static Task<ApiResponse> InviteRawAsync(HttpClient inviter, Guid? propertyId, string role) =>
        inviter.PostJsonAsync("/api/invitations", new { email = NewEmail(), roleCode = role, propertyId }, Token);

    private static async Task<Guid> InvitationIdAsync(HttpClient inviter, string email) =>
        (await inviter.GetJsonAsync("/api/invitations", Token)).Body.EnumerateArray().First(item => item.GetProperty("email").GetString() == email).GetProperty("id").GetGuid();

    private Task<ApiResponse> AcceptNewAsync(string secret) =>
        AnonymousAsync("/api/invitations/acceptances", new { token = secret, displayName = "New Colleague", password = "Lobby-Bell-2026" });

    private async Task<ApiResponse> AnonymousAsync(string uri, object body)
    {
        using var client = database.Api.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = TestTokens.BaseAddress, HandleCookies = false });
        return await client.PostJsonAsync(uri, body, Token);
    }

    private async Task<HttpClient> SignedInAsync(SeededUser user)
    {
        var client = SessionApi.Client(database.Api);
        var login = await SessionApi.LoginAsync(client, user, Token);
        Assert.Equal(HttpStatusCode.OK, login.Status);
        return client.WithBearer(login.AccessToken);
    }
}
