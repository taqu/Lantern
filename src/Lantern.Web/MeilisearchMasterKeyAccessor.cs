using System.Text;
using Lantern.Infrastructure.Search;
using Microsoft.Extensions.Options;

namespace Lantern.Web;

/// <summary>
/// <see cref="IMasterKeyAccessor"/> implementation that reads the master key
/// from the file configured on <see cref="MeilisearchProcessOptions.MasterKeyFile"/>.
/// Returns <c>null</c> when the path is not configured or the file is absent so
/// the credential manager can decide whether to fall back to its cached store.
/// </summary>
public sealed class MeilisearchMasterKeyAccessor(
    IOptions<MeilisearchProcessOptions> options) : IMasterKeyAccessor
{
    private readonly MeilisearchProcessOptions _options = options.Value;

    public async Task<string?> TryReadAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(_options.MasterKeyFile)) return null;
        string path = Path.GetFullPath(_options.MasterKeyFile, AppContext.BaseDirectory);
        try
        {
            string key = (await File.ReadAllTextAsync(path, cancellationToken)).Trim();
            if (key.Contains('\uFFFD'))
                throw new DecoderFallbackException("The master key file contains invalid text.");
            return key;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }
}
