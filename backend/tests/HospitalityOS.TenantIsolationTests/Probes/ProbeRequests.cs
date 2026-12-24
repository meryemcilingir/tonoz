using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.IntegrationTests;
using Npgsql;

namespace HospitalityOS.TenantIsolationTests.Probes;

/// <summary>What a handler sees of its database session. Test-only requests; the product has no such endpoint.</summary>
public sealed record SessionSnapshot(
    string CurrentUser,
    string? TenantSetting,
    bool ReadOnly,
    int BackendPid,
    Guid[] VisiblePropertyIds,
    Guid? ContextPropertyId,
    string? UserSetting = null);

/// <summary>Reads the session as a query (read-only unit of work).</summary>
public sealed record GetSessionSnapshot : IQuery<Result<SessionSnapshot>>;

/// <summary>Reads the session as a command (read-write unit of work).</summary>
public sealed record CaptureSessionSnapshot : ICommand<Result<SessionSnapshot>>;

public enum ProbeOutcome
{
    Succeed,
    Fail,
    Throw,
}

/// <summary>Inserts a property for the scope's tenant, then ends as told.</summary>
public sealed record InsertProbeProperty(Guid PropertyId, ProbeOutcome Outcome) : ICommand<Result>;

/// <summary>A tenant-less query (ADR-0013): its unit of work must not carry the scope's tenant.</summary>
public sealed record GetTenantlessSnapshot : IQuery<Result<SessionSnapshot>>, ITenantlessRequest;

/// <summary>A tenant-less command that acts as the given user (optionally twice) and returns the visible membership users.</summary>
public sealed record ActAsUserProbe(Guid UserId, bool Twice = false) : ICommand<Result<Guid[]>>, ITenantlessRequest;

/// <summary>A tenant command that (wrongly) tries to act as a user.</summary>
public sealed record ActAsUserInTenantCommand(Guid UserId) : ICommand<Result>;

/// <summary>A query that tries to write; the read-only transaction must reject it.</summary>
public sealed record WriteFromQuery(Guid PropertyId) : IQuery<Result>;

/// <summary>Counts handler invocations, to prove fail-closed paths never reach a handler.</summary>
public sealed class ProbeCalls
{
    private int _count;

    public int Count => _count;

    public void Record() => Interlocked.Increment(ref _count);
}

internal sealed class GetSessionSnapshotHandler(DbSession session, ITenantContext tenantContext, ProbeCalls calls)
    : IQueryHandler<GetSessionSnapshot, Result<SessionSnapshot>>
{
    public Task<Result<SessionSnapshot>> HandleAsync(GetSessionSnapshot request, CancellationToken cancellationToken)
    {
        calls.Record();
        return SessionProbe.SnapshotAsync(session, tenantContext, cancellationToken);
    }
}

internal sealed class CaptureSessionSnapshotHandler(DbSession session, ITenantContext tenantContext, ProbeCalls calls)
    : ICommandHandler<CaptureSessionSnapshot, Result<SessionSnapshot>>
{
    public Task<Result<SessionSnapshot>> HandleAsync(CaptureSessionSnapshot request, CancellationToken cancellationToken)
    {
        calls.Record();
        return SessionProbe.SnapshotAsync(session, tenantContext, cancellationToken);
    }
}

internal sealed class InsertProbePropertyHandler(DbSession session, ITenantContext tenantContext, ProbeCalls calls)
    : ICommandHandler<InsertProbeProperty, Result>
{
    public async Task<Result> HandleAsync(InsertProbeProperty request, CancellationToken cancellationToken)
    {
        calls.Record();
        await SessionProbe.InsertPropertyAsync(session, tenantContext.RequireTenantId(), request.PropertyId, cancellationToken);

        return request.Outcome switch
        {
            ProbeOutcome.Succeed => Result.Success(),
            ProbeOutcome.Fail => Error.BusinessRule("testing.probe_failed", "The probe was told to fail."),
            _ => throw new InvalidOperationException("The probe was told to throw."),
        };
    }
}

internal sealed class GetTenantlessSnapshotHandler(DbSession session, ITenantContext tenantContext)
    : IQueryHandler<GetTenantlessSnapshot, Result<SessionSnapshot>>
{
    public Task<Result<SessionSnapshot>> HandleAsync(GetTenantlessSnapshot request, CancellationToken cancellationToken) =>
        SessionProbe.SnapshotAsync(session, tenantContext, cancellationToken);
}

internal sealed class ActAsUserProbeHandler(DbSession session) : ICommandHandler<ActAsUserProbe, Result<Guid[]>>
{
    public async Task<Result<Guid[]>> HandleAsync(ActAsUserProbe request, CancellationToken cancellationToken)
    {
        await session.ActAsUserAsync(new UserId(request.UserId), cancellationToken);
        if (request.Twice)
        {
            await session.ActAsUserAsync(new UserId(request.UserId), cancellationToken);
        }

        await using var command = new NpgsqlCommand(
            "SELECT coalesce(array_agg(DISTINCT user_id), '{}') FROM identity.memberships",
            session.Connection,
            session.CurrentTransaction);
        return (Guid[])(await command.ExecuteScalarAsync(cancellationToken))!;
    }
}

internal sealed class ActAsUserInTenantCommandHandler(DbSession session) : ICommandHandler<ActAsUserInTenantCommand, Result>
{
    public async Task<Result> HandleAsync(ActAsUserInTenantCommand request, CancellationToken cancellationToken)
    {
        await session.ActAsUserAsync(new UserId(request.UserId), cancellationToken);
        return Result.Success();
    }
}

internal sealed class WriteFromQueryHandler(DbSession session, ITenantContext tenantContext) : IQueryHandler<WriteFromQuery, Result>
{
    public async Task<Result> HandleAsync(WriteFromQuery request, CancellationToken cancellationToken)
    {
        await SessionProbe.InsertPropertyAsync(session, tenantContext.RequireTenantId(), request.PropertyId, cancellationToken);
        return Result.Success();
    }
}

internal static class SessionProbe
{
    public static async Task<Result<SessionSnapshot>> SnapshotAsync(DbSession session, ITenantContext tenantContext, CancellationToken cancellationToken)
    {
        const string Sql = """
            SELECT current_user,
                   current_setting('app.tenant_id', true),
                   current_setting('transaction_read_only') = 'on',
                   pg_backend_pid(),
                   coalesce((SELECT array_agg(id ORDER BY id) FROM platform.properties), '{}'),
                   current_setting('app.user_id', true)
            """;

        await using var command = new NpgsqlCommand(Sql, session.Connection, session.CurrentTransaction);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);

        return new SessionSnapshot(
            reader.GetString(0),
            reader.IsDBNull(1) ? null : reader.GetString(1),
            reader.GetBoolean(2),
            reader.GetInt32(3),
            reader.GetFieldValue<Guid[]>(4),
            tenantContext.PropertyId?.Value,
            reader.IsDBNull(5) ? null : reader.GetString(5));
    }

    public static Task InsertPropertyAsync(DbSession session, TenantId tenantId, Guid propertyId, CancellationToken cancellationToken)
    {
        var sql = $"""
            INSERT INTO platform.properties (id, tenant_id, name, status, created_at)
            VALUES ('{propertyId}', '{tenantId}', 'Probe hotel', 'Active', @now)
            """;
        return session.Connection.ExecuteAsync(sql, session.CurrentTransaction, cancellationToken);
    }
}
