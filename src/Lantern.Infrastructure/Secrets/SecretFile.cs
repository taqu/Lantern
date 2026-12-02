using System.Security.Cryptography;
using System.Text;

namespace Lantern.Infrastructure.Secrets;

/// <summary>Reads and writes Lantern's platform-specific on-disk secret format.</summary>
public static class SecretFile
{
    private const string WindowsPrefix = "dpapi:";

    public static async Task<string?> TryReadAsync(string path, CancellationToken ct)
    {
        try
        {
            string content = (await File.ReadAllTextAsync(path, ct)).Trim();
            if (OperatingSystem.IsWindows())
            {
                if (!content.StartsWith(WindowsPrefix, StringComparison.Ordinal))
                    throw new CryptographicException("Expected a Windows DPAPI secret file.");

                byte[] protectedBytes;
                try { protectedBytes = Convert.FromBase64String(content[WindowsPrefix.Length..]); }
                catch (FormatException) { throw new CryptographicException("Malformed Windows DPAPI secret file."); }

                byte[] bytes = ProtectedData.Unprotect(protectedBytes, null, DataProtectionScope.CurrentUser);
                try { content = Encoding.UTF8.GetString(bytes).Trim(); }
                finally { CryptographicOperations.ZeroMemory(bytes); }
            }

            if (content.Contains('\uFFFD'))
                throw new DecoderFallbackException("The secret file contains invalid text.");
            return content;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    public static async Task WriteAsync(string path, string value, CancellationToken ct)
    {
        if (OperatingSystem.IsWindows())
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value);
            try
            {
                value = WindowsPrefix + Convert.ToBase64String(
                    ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser));
            }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }

        string temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            await using (var writer = new StreamWriter(temporary, new UTF8Encoding(false), options))
                await writer.WriteAsync(value.AsMemory(), ct);
            ct.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>Converts a legacy text file during an explicit Windows setup operation.</summary>
    public static async Task MigrateWindowsSecretAsync(string path, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(path))
            return;

        string content = (await File.ReadAllTextAsync(path, ct)).Trim();
        if (content.StartsWith(WindowsPrefix, StringComparison.Ordinal))
            return;
        if (content.Length < 16 || content.Any(character => character is < ' ' or > '~'))
            throw new CryptographicException("The legacy Windows secret file does not contain a valid key.");

        await WriteAsync(path, content, ct);
    }
}
