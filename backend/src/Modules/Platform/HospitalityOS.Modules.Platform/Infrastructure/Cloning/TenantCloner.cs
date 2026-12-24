using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Npgsql;
using NpgsqlTypes;

namespace HospitalityOS.Modules.Platform.Infrastructure.Cloning;

/// <summary>
/// What to clone: a source tenant into the tenant <see cref="TenantCloner.TargetId"/> gives for <paramref name="Prefix"/>,
/// with its dates moved by <paramref name="Days"/>.
/// </summary>
/// <param name="SourceTenantId">The tenant to copy.</param>
/// <param name="Prefix">The clone's 8-hex id prefix.</param>
/// <param name="Days">How far every date moves.</param>
/// <param name="DemoExpiresAt">When the new demo tenant expires (none for a template).</param>
/// <param name="Name">A new tenant name, or the source's.</param>
/// <param name="StagedTemplate">The key of a demo template whose rows are already staged (<c>platform.demo_template_rows</c>,
/// for the current catalog): the clone reads them instead of staging the source tenant again.</param>
internal sealed record TenantCloneRequest(Guid SourceTenantId, string Prefix, int Days, DateTimeOffset? DemoExpiresAt, string? Name = null, string? StagedTemplate = null)
{
    public Guid TargetTenantId => TenantCloner.TargetId(SourceTenantId, Prefix);
}

/// <summary>The new tenant as it was written.</summary>
internal sealed record ClonedTenant(Guid Id, string Name, string? AccentLight, string? AccentDark, long Rows, TimeSpan Elapsed);

/// <summary>
/// Copies every row of one tenant into a new demo tenant with set-based SQL (ADR-0006, ADR-0018): no entity is loaded.
/// <list type="number">
/// <item>In the <b>source</b> tenant's RLS context, every table of <see cref="CloneCatalog"/> is staged in its row-type
/// text form (<c>platform.tenant_clone_rows</c>).</item>
/// <item>In the <b>target</b> tenant's RLS context, every table is filled from the staged rows in foreign-key order.</item>
/// <item>The staging rows are deleted before the transaction ends, so no other session ever sees them.</item>
/// </list>
/// <b>Ids</b>: every uuid — keys, references, ids inside text and JSON — gets the clone's random 8-hex prefix in place of
/// its first 8 hex digits. The mapping needs no lookup table (the same id maps the same way in every table and inside
/// every text), keeps ids unique within the clone (the other 96 bits are unchanged) and gives each clone its own ids
/// (prefixes are random). <b>Dates</b>: dates and instants move by the day shift, ISO dates inside text and JSON too
/// (<c>platform.clone_dates</c>). A few columns are rewritten (<see cref="Rewrites"/>).
/// <para>Runs as the application role <c>hos_app</c> on the caller's transaction: RLS reads only the source tenant, and
/// its WITH CHECK refuses any row the clone would write into a tenant other than the target.</para>
/// </summary>
internal sealed class TenantCloner
{
    /// <summary>The first 8 hex digits of a uuid at the start of a word (<c>\m</c>: not inside a longer word).</summary>
    private const string IdPrefixPattern = @"\m[0-9a-f]{8}(-[0-9a-f]{4}-[0-9a-f]{4}-)";

    private const string DatePattern = "[0-9]{4}-[0-9]{2}-[0-9]{2}";

    /// <summary>
    /// Columns that are not copied as they are: the tenant becomes a demo tenant; users become new users (their e-mail
    /// gets a tag of the clone, they have no password — the demo signs them in through the role switch); room QR codes
    /// are globally unique.
    /// </summary>
    public static readonly IReadOnlyDictionary<(string Table, string Column), string> Rewrites = new Dictionary<(string, string), string>
    {
        [(CloneCatalog.TenantsTable, "is_demo")] = "true",
        [(CloneCatalog.TenantsTable, "demo_expires_at")] = "@expires",
        [(CloneCatalog.TenantsTable, "name")] = "coalesce(@name, x.name)",
        [(CloneCatalog.TenantsTable, "status")] = "'Active'",
        [(CloneCatalog.UsersTable, "email")] = "regexp_replace(x.email, '(\\+[^@]*)?@', '+demo' || @prefix || '@')",
        [(CloneCatalog.UsersTable, "normalized_email")] = "upper(regexp_replace(x.normalized_email, '(\\+[^@]*)?@', '+demo' || @prefix || '@'))",
        [(CloneCatalog.UsersTable, "password_hash")] = "NULL",
        [(CloneCatalog.UsersTable, "failed_login_count")] = "0",
        [(CloneCatalog.UsersTable, "lockout_ends_at")] = "NULL",
        [(CloneCatalog.UsersTable, "last_login_at")] = "NULL",
        [(CloneCatalog.UsersTable, "is_platform_admin")] = "false",
        [("property.rooms", "static_qr_code_hash")] = "sha256(convert_to(@prefix::text, 'UTF8') || x.static_qr_code_hash)",
    };

    private IReadOnlyList<CloneTable>? _tables;

    /// <summary>
    /// A fingerprint of the cloned tables and their columns: staged template rows (row-type text) fit the tables only
    /// while it is unchanged, i.e. until a migration changes one of them.
    /// </summary>
    public static string Signature(IReadOnlyList<CloneTable> tables) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join(
            '|', tables.Select(table => table.QualifiedName + ":" + string.Join(',', table.Columns.Select(column => column.Name + " " + column.Type)))))));

    /// <summary>The current catalog's <see cref="Signature(IReadOnlyList{CloneTable})"/>.</summary>
    public async Task<string> SignatureAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction, CancellationToken cancellationToken) =>
        Signature(_tables ??= await CloneCatalog.LoadAsync(connection, transaction, cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// Stages the rows of a template tenant once, under its key, in <c>platform.demo_template_rows</c> (replacing what was
    /// there); clones of the template then skip their first phase. Returns the catalog signature the rows fit.
    /// </summary>
    public async Task<string> StageTemplateAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string key, Guid templateTenant, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var tables = _tables ??= await CloneCatalog.LoadAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        var request = new TenantCloneRequest(templateTenant, "00000000", 0, null);
        await using var batch = new NpgsqlBatch(connection, transaction);
        batch.BatchCommands.Add(Command("SELECT set_config('app.tenant_id', @source::text, true)", request, Guid.Empty));
        var delete = Command("DELETE FROM platform.demo_template_rows WHERE template_key = @key", request, Guid.Empty);
        delete.Parameters.AddWithValue("key", key);
        batch.BatchCommands.Add(delete);
        foreach (var table in tables)
        {
            var stage = Command(
                $"INSERT INTO platform.demo_template_rows (template_key, table_name, data) SELECT @key, '{table.QualifiedName}', x::text FROM {table.Sql} x WHERE {SourceFilter(table)}",
                request,
                Guid.Empty);
            stage.Parameters.AddWithValue("key", key);
            batch.BatchCommands.Add(stage);
        }

        batch.BatchCommands.Add(Command("SELECT set_config('app.tenant_id', '', true)", request, Guid.Empty));
        await batch.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return Signature(tables);
    }

    /// <summary>The cloned tables (every tenant table, <c>platform.tenants</c>, the users), also for the RLS diagnostic.</summary>
    public async Task<IReadOnlyList<CloneTable>> TablesAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction, CancellationToken cancellationToken) =>
        _tables ??= await CloneCatalog.LoadAsync(connection, transaction, cancellationToken).ConfigureAwait(false);

    /// <summary>Reads the catalog ahead of the first clone (demo mode start-up), so the first visitor does not wait for it.</summary>
    public async Task WarmUpAsync(NpgsqlDataSource dataSource, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        _tables ??= await CloneCatalog.LoadAsync(connection, null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A new random clone prefix (8 lower-case hex digits).</summary>
    public static string NewPrefix() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4));

    /// <summary>The id a source id gets in the clone with <paramref name="prefix"/>.</summary>
    public static Guid TargetId(Guid source, string prefix) =>
        Guid.Parse(prefix + source.ToString("D", CultureInfo.InvariantCulture)[8..], CultureInfo.InvariantCulture);

    /// <summary>Clones <paramref name="request"/> on <paramref name="transaction"/>; the caller commits.</summary>
    public async Task<ClonedTenant> CloneAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, TenantCloneRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(request);
        if (request.Prefix.Length != 8 || !request.Prefix.All(character => char.IsAsciiDigit(character) || character is >= 'a' and <= 'f'))
        {
            throw new ArgumentException("The clone prefix must be 8 lower-case hex digits.", nameof(request));
        }

        var watch = Stopwatch.StartNew();

        // The catalog changes only with migrations, which run before the API serves requests.
        var tables = _tables ??= await CloneCatalog.LoadAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        var clone = Guid.CreateVersion7();

        var batch = new NpgsqlBatch(connection, transaction);

        // A demo tenant is disposable: its commit need not wait for the WAL flush (a crash loses at most this clone).
        batch.BatchCommands.Add(new NpgsqlBatchCommand("SET LOCAL synchronous_commit = off"));

        // 1. Source context: stage the rows — unless they are staged already (a demo template).
        if (request.StagedTemplate is null)
        {
            batch.BatchCommands.Add(Command("SELECT set_config('app.tenant_id', @source::text, true)", request, clone));
            foreach (var table in tables)
            {
                batch.BatchCommands.Add(Command(
                    $"INSERT INTO platform.tenant_clone_rows (clone_id, table_name, data) SELECT @clone, '{table.QualifiedName}', x::text FROM {table.Sql} x WHERE {SourceFilter(table)}",
                    request,
                    clone));
            }
        }

        // 2. Target context: write every table from the staged rows, parents first; then drop the staging rows.
        batch.BatchCommands.Add(Command("SELECT set_config('app.tenant_id', @target::text, true)", request, clone));
        var firstInsert = batch.BatchCommands.Count;
        foreach (var table in tables)
        {
            var insert = Command(InsertSql(table, request.StagedTemplate is not null), request, clone);
            insert.Parameters.AddWithValue("key", (object?)request.StagedTemplate ?? DBNull.Value);
            batch.BatchCommands.Add(insert);
        }

        if (request.StagedTemplate is null)
        {
            batch.BatchCommands.Add(Command("DELETE FROM platform.tenant_clone_rows WHERE clone_id = @clone", request, clone));
        }

        long rows = 0;
        await using (batch)
        {
            await batch.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            for (var index = firstInsert; index < firstInsert + tables.Count; index++)
            {
                rows += batch.BatchCommands[index].RecordsAffected;
            }
        }

        // The new tenant row, read back in its own context.
        await using var read = new NpgsqlCommand("SELECT name, accent_light, accent_dark FROM platform.tenants WHERE id = @target", connection, transaction);
        read.Parameters.AddWithValue("target", request.TargetTenantId);
        await using var tenant = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await tenant.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"The source tenant {request.SourceTenantId} was not found; nothing was cloned.");
        }

        return new ClonedTenant(
            request.TargetTenantId,
            tenant.GetString(0),
            tenant.IsDBNull(1) ? null : tenant.GetString(1),
            tenant.IsDBNull(2) ? null : tenant.GetString(2),
            rows,
            watch.Elapsed);
    }

    private static string SourceFilter(CloneTable table) => table.QualifiedName switch
    {
        CloneCatalog.TenantsTable => "x.id = @source",
        CloneCatalog.UsersTable => "x.id IN (SELECT m.user_id FROM identity.memberships m WHERE m.tenant_id = @source)",
        _ => "x.tenant_id = @source",
    };

    private static string InsertSql(CloneTable table, bool fromStagedTemplate)
    {
        var columns = new StringBuilder();
        var values = new StringBuilder();
        foreach (var column in table.Columns)
        {
            if (columns.Length > 0)
            {
                columns.Append(", ");
                values.Append(", ");
            }

            var name = $"\"{column.Name}\"";
            columns.Append(name);
            values.Append(Rewrites.TryGetValue((table.QualifiedName, column.Name), out var rewrite) ? rewrite : column.Kind switch
            {
                CloneColumnKind.Id => $"(@prefix || substr(x.{name}::text, 9))::uuid",
                CloneColumnKind.Date => $"x.{name} + @days",
                CloneColumnKind.Timestamp => $"x.{name} + make_interval(days => @days)",
                CloneColumnKind.Text or CloneColumnKind.Json => TextExpression($"x.{name}", column),
                _ => $"x.{name}",
            });
        }

        var source = fromStagedTemplate
            ? $"platform.demo_template_rows r CROSS JOIN LATERAL (SELECT (r.data::{table.Sql}).*) x WHERE r.template_key = @key AND r.table_name = '{table.QualifiedName}'"
            : $"platform.tenant_clone_rows r CROSS JOIN LATERAL (SELECT (r.data::{table.Sql}).*) x WHERE r.clone_id = @clone AND r.table_name = '{table.QualifiedName}'";
        return $"""
            INSERT INTO {table.Sql} ({columns})
            SELECT {values}
            FROM {source}
            """;
    }

    /// <summary>Ids inside the text get the clone's prefix; dates inside it move (only when it has one and the shift is not zero).</summary>
    private static string TextExpression(string value, CloneColumn column)
    {
        var text = column.Kind == CloneColumnKind.Json ? $"{value}::text" : value;
        var ids = $"regexp_replace({text}, '{IdPrefixPattern}', @prefix || '\\1', 'g')";
        return $"(CASE WHEN @days <> 0 AND {text} ~ '{DatePattern}' THEN platform.clone_dates({ids}, @days) ELSE {ids} END)::{column.Type}";
    }

    private static NpgsqlBatchCommand Command(string sql, TenantCloneRequest request, Guid clone)
    {
        var command = new NpgsqlBatchCommand(sql);
        command.Parameters.AddWithValue("clone", clone);
        command.Parameters.AddWithValue("source", request.SourceTenantId);
        command.Parameters.AddWithValue("target", request.TargetTenantId);
        command.Parameters.AddWithValue("prefix", request.Prefix);
        command.Parameters.AddWithValue("days", request.Days);
        command.Parameters.Add(new NpgsqlParameter("expires", NpgsqlDbType.TimestampTz) { Value = (object?)request.DemoExpiresAt ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter("name", NpgsqlDbType.Varchar) { Value = (object?)request.Name ?? DBNull.Value });
        return command;
    }
}
