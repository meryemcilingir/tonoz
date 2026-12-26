using HospitalityOS.BuildingBlocks.Storage;
using HospitalityOS.BuildingBlocks.Tenancy;
using Microsoft.Extensions.Options;

namespace HospitalityOS.BuildingBlocks.Infrastructure.Storage;

/// <summary>
/// <see cref="IFileStorage"/> on a directory (the Docker volume, Q13). A key maps 1:1 to a path below the root; the key's
/// shape (<see cref="FileKey"/>) already excludes <c>..</c>, and the resolved path is checked to stay under the root. Writes
/// go to a temporary file first and are moved into place, so a reader never sees half a photo. Writes and reads need the
/// key's tenant to be the current tenant (fails closed, T5); the signed-URL endpoint reads without one, the signature
/// being its authority.
/// </summary>
internal sealed class LocalFileStorage(IOptions<StorageOptions> options, ITenantContext tenant) : IFileStorage
{
    private readonly string _root = Path.GetFullPath(options.Value.Root);

    public async Task SaveAsync(FileKey key, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (tenant.TenantId != key.TenantId)
        {
            throw new InvalidOperationException("A file is written only under the current tenant's prefix (T5).");
        }

        var path = PathOf(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        await File.WriteAllBytesAsync(temporary, content.ToArray(), cancellationToken);
        File.Move(temporary, path, overwrite: true);
    }

    public Task<Stream?> OpenAsync(FileKey key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (tenant.TenantId is { } current && current != key.TenantId)
        {
            return Task.FromResult<Stream?>(null); // another tenant's file does not exist for this caller (T5)
        }

        var path = PathOf(key);
        return Task.FromResult<Stream?>(File.Exists(path) ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true) : null);
    }

    public Task DeleteAsync(FileKey key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (tenant.TenantId != key.TenantId)
        {
            throw new InvalidOperationException("A file is deleted only under the current tenant's prefix (T5).");
        }

        var path = PathOf(key);
        if (File.Exists(path))
        {
            File.Delete(path); // a file already gone is no error: the delete may run again
        }

        return Task.CompletedTask;
    }

    /// <summary>The file's path; for tests that read the stored bytes.</summary>
    internal string PathOf(FileKey key)
    {
        var path = Path.GetFullPath(Path.Combine(_root, key.Value.Replace('/', Path.DirectorySeparatorChar)));
        if (!path.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("A storage key resolved outside the storage root.");
        }

        return path;
    }
}
