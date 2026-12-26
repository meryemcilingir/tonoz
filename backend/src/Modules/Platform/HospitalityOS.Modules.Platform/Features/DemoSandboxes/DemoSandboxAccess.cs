using System.Security.Cryptography;
using System.Text;
using HospitalityOS.BuildingBlocks.Infrastructure.Messaging;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Platform.Contracts;
using Microsoft.Extensions.Options;
using Npgsql;

namespace HospitalityOS.Modules.Platform.Features.DemoSandboxes;

/// <summary>
/// <see cref="IDemoSandboxAccess"/>: the registry row (<c>hos_platform</c>) by id, the token's SHA-256 compared in
/// constant time, the expiry, and — read in each tenant's own RLS context — that both tenants are demo tenants (T6).
/// </summary>
internal sealed class DemoSandboxAccess(NpgsqlDataSource app, PlatformDataSource platform, PlatformClock clock, IOptions<DemoOptions> options) : IDemoSandboxAccess
{
    public bool Enabled => options.Value.Enabled;

    public async Task<DemoSandboxGrant?> VerifyAsync(Guid sandboxId, string? token, CancellationToken cancellationToken)
    {
        if (!Enabled || string.IsNullOrEmpty(token) || token.Length > 128)
        {
            return null;
        }

        await using var command = platform.DataSource.CreateCommand(
            "SELECT primary_tenant_id, sibling_tenant_id, token_hash, expires_at FROM platform.demo_sandboxes WHERE id = @id");
        command.Parameters.AddWithValue("id", sandboxId);
        Guid hotel;
        Guid sibling;
        byte[] hash;
        DateTimeOffset expiresAt;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            (hotel, sibling, hash, expiresAt) = (reader.GetGuid(0), reader.GetGuid(1), reader.GetFieldValue<byte[]>(2), reader.GetFieldValue<DateTimeOffset>(3));
        }

        var presented = SHA256.HashData(DecodeToken(token));
        if (!CryptographicOperations.FixedTimeEquals(presented, hash) || expiresAt <= clock.UtcNow)
        {
            return null;
        }

        return await IsDemoAsync(hotel, cancellationToken).ConfigureAwait(false) && await IsDemoAsync(sibling, cancellationToken).ConfigureAwait(false)
            ? new DemoSandboxGrant(sandboxId, new TenantId(hotel), new TenantId(sibling), expiresAt)
            : null;
    }

    public async Task<bool> IsLiveDemoTenantAsync(TenantId tenantId, CancellationToken cancellationToken)
    {
        if (!Enabled)
        {
            return false;
        }

        await using var command = platform.DataSource.CreateCommand(
            "SELECT EXISTS (SELECT 1 FROM platform.demo_sandboxes WHERE (primary_tenant_id = @t OR sibling_tenant_id = @t) AND expires_at > @now)");
        command.Parameters.AddWithValue("t", tenantId.Value);
        command.Parameters.AddWithValue("now", clock.UtcNow);
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true
            && await IsDemoAsync(tenantId.Value, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The token is base64url (as answered at creation); anything else hashes to a value that matches nothing.</summary>
    private static byte[] DecodeToken(string token)
    {
        var base64 = token.Replace('-', '+').Replace('_', '/');
        base64 = base64.PadRight(base64.Length + ((4 - (base64.Length % 4)) % 4), '=');
        var buffer = new byte[base64.Length];
        return Convert.TryFromBase64String(base64, buffer, out var written) ? buffer[..written] : Encoding.UTF8.GetBytes(token);
    }

    private async Task<bool> IsDemoAsync(Guid tenant, CancellationToken cancellationToken)
    {
        await using var connection = await app.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(
            "SELECT set_config('app.tenant_id', @t::text, true); SELECT coalesce((SELECT is_demo FROM platform.tenants WHERE id = @t), false);",
            connection,
            transaction);
        command.Parameters.AddWithValue("t", tenant);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await reader.NextResultAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) && reader.GetBoolean(0);
    }
}
