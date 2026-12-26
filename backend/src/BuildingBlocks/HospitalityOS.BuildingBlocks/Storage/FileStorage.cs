using System.Text.RegularExpressions;
using HospitalityOS.BuildingBlocks.Tenancy;

namespace HospitalityOS.BuildingBlocks.Storage;

/// <summary>
/// Stored files (Q13, rule T5, multi-tenancy.md): every key starts with the tenant and property it belongs to, so a file of
/// one hotel group can never be read through another's key. v0.2 stores them on a Docker volume; the interface leaves room
/// for S3/MinIO. Files are never served directly — only through short-lived signed URLs (<see cref="IFileUrlSigner"/>).
/// </summary>
public interface IFileStorage
{
    /// <summary>Writes the file; a second write to the same key replaces it.</summary>
    Task SaveAsync(FileKey key, ReadOnlyMemory<byte> content, CancellationToken cancellationToken);

    /// <summary>The file, or <see langword="null"/> when it does not exist.</summary>
    Task<Stream?> OpenAsync(FileKey key, CancellationToken cancellationToken);

    /// <summary>
    /// Removes the file (erasure, retention; owner 2026-12-26). Only under the current tenant's prefix; a file that does not
    /// exist is not an error, so a repeated delete succeeds. Callers delete before their unit of work commits: if the
    /// commit then fails, the row still points at a missing file and the delete can simply run again — erring towards
    /// erasure, never leaving a file the database no longer knows.
    /// </summary>
    Task DeleteAsync(FileKey key, CancellationToken cancellationToken);
}

/// <summary>Short-lived signed download URLs (T5). Verification is part of the file endpoint, not of callers.</summary>
public interface IFileUrlSigner
{
    /// <summary>A relative URL (<c>/api/files?…</c>) that serves <paramref name="key"/> until it expires.</summary>
    string SignedUrl(FileKey key);
}

/// <summary>
/// A storage key: <c>tenants/{tenantId}/properties/{propertyId}/{area}/{name}</c>, lower case, no <c>..</c>, nothing a
/// path could escape with. Built only from typed ids, so callers cannot forget the tenant prefix (T5).
/// </summary>
public sealed partial record FileKey
{
    private FileKey(string value) => Value = value;

    public string Value { get; }

    /// <summary>The tenant the key belongs to (its first segment).</summary>
    public TenantId TenantId => new(Guid.Parse(Value.Split('/')[1]));

    /// <summary>
    /// A key under the tenant and property; <paramref name="area"/> and <paramref name="name"/> are lower-case segments
    /// of letters, digits, <c>-</c> and <c>.</c> (e.g. <c>maintenance/work-orders/{id}</c>, <c>{photoId}.jpg</c>).
    /// </summary>
    public static FileKey For(TenantId tenantId, PropertyId propertyId, string area, string name)
    {
        var value = $"tenants/{tenantId.Value:D}/properties/{propertyId.Value:D}/{area}/{name}";
        return TryParse(value) ?? throw new ArgumentException($"'{area}/{name}' is not a valid storage key path.", nameof(area));
    }

    /// <summary>The key, or <see langword="null"/> for anything that does not have exactly the key shape.</summary>
    public static FileKey? TryParse(string? value) =>
        value is not null && value.Length <= 300 && KeyPattern().IsMatch(value) && !value.Contains("..", StringComparison.Ordinal) ? new FileKey(value) : null;

    public override string ToString() => Value;

    [GeneratedRegex(@"^tenants/[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/properties/[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}(/[a-z0-9][a-z0-9.-]{0,80})+$")]
    private static partial Regex KeyPattern();
}
