namespace CleanXWIN.Core.Safety;

using System.Security.Cryptography;
using CleanXWIN.Domain.Abstractions;

/// <summary>Streaming SHA-256 hashing used for quarantine integrity and duplicate detection.</summary>
public sealed class Sha256Hasher
{
    private readonly IFileSystem _fileSystem;
    private const int BufferSize = 128 * 1024;

    public Sha256Hasher(IFileSystem fileSystem)
    {
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
    }

    /// <summary>Computes the lower-case hexadecimal SHA-256 hash of a file.</summary>
    public async Task<string> HashFileAsync(string path, CancellationToken cancellationToken = default)
    {
        using var stream = _fileSystem.OpenRead(path);
        return await HashStreamAsync(stream, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Computes the hash of an already opened stream.</summary>
    public static async Task<string> HashStreamAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);

        using var sha = SHA256.Create();
        var buffer = new byte[BufferSize];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            sha.TransformBlock(buffer, 0, read, null, 0);
        }

        sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        return Convert.ToHexString(sha.Hash ?? Array.Empty<byte>()).ToLowerInvariant();
    }

    /// <summary>Verifies a file against an expected hash.</summary>
    public async Task<bool> VerifyAsync(string path, string expectedHash, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(expectedHash) || !_fileSystem.FileExists(path))
        {
            return false;
        }

        var actual = await HashFileAsync(path, cancellationToken).ConfigureAwait(false);
        return string.Equals(actual, expectedHash, StringComparison.OrdinalIgnoreCase);
    }
}
