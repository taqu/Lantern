using Lantern.DesktopProtocol;

namespace Lantern.DesktopHelper.Tests;

internal sealed class FakeRedeemClient(Func<string, (LaunchDescriptor?, string?)> respond) : IRedeemClient
{
    public List<(string ServerId, string Ticket)> Calls { get; } = [];

    public Task<(LaunchDescriptor? Descriptor, string? Error)> RedeemAsync(TrustedServer server, string ticket, CancellationToken cancellationToken)
    {
        Calls.Add((server.Id, ticket));
        return Task.FromResult(respond(ticket));
    }
}

internal sealed class FakeFileSystem : IFileSystemProbe
{
    public HashSet<string> Files { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, byte[]> Headers { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> Errors { get; } = new(StringComparer.OrdinalIgnoreCase);
    public (DateTimeOffset, long)? CurrentRevision { get; set; }

    public string? ValidateTarget(string root, string target) =>
        Errors.TryGetValue(target, out string? error) ? error : Files.Contains(target) ? null : "The file does not exist on this computer.";

    public (DateTimeOffset LastWriteTimeUtc, long Size)? Revision(string target) => CurrentRevision;

    public byte[] ReadHeader(string target, int count) => Headers.TryGetValue(target, out byte[]? h) ? h : "%PDF-1.7"u8.ToArray();
}

internal sealed class FakeConfirmation(ConfirmationResult answer) : IUserConfirmation
{
    public List<ConfirmationRequest> Requests { get; } = [];
    public List<string> Errors { get; } = [];

    public ConfirmationResult Confirm(ConfirmationRequest request)
    {
        Requests.Add(request);
        return answer;
    }

    public void ShowError(string title, string message) => Errors.Add(message);
}

/// <summary>Records launch requests; never starts a process.</summary>
internal sealed class FakeLauncher : INativeLauncher
{
    public List<(string Operation, string Target, IReadOnlyList<string>? Arguments)> Calls { get; } = [];

    public LaunchAttempt OpenWithDefaultApplication(string file) { Calls.Add(("open", file, null)); return new(true, "opened"); }
    public LaunchAttempt RevealFile(string file) { Calls.Add(("reveal", file, null)); return new(true, "revealed"); }
    public LaunchAttempt OpenDirectory(string directory) { Calls.Add(("directory", directory, null)); return new(true, "directory"); }
    public LaunchAttempt StartEditor(string executable, IReadOnlyList<string> arguments) { Calls.Add(("editor", executable, arguments)); return new(true, "editor"); }
}

/// <summary>Sets the UI culture for the duration of a test (dialog text is localized).</summary>
internal sealed class CultureScope : IDisposable
{
    private readonly System.Globalization.CultureInfo _previous = System.Globalization.CultureInfo.CurrentUICulture;
    public CultureScope(string name) => System.Globalization.CultureInfo.CurrentUICulture = new System.Globalization.CultureInfo(name);
    public void Dispose() => System.Globalization.CultureInfo.CurrentUICulture = _previous;
}

internal static class TestCultureDefaults
{
    // Assertions use the English texts. Tests that cover Japanese set the culture explicitly.
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void UseEnglishByDefault()
    {
        System.Globalization.CultureInfo english = new("en-US");
        System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = english;
        System.Globalization.CultureInfo.CurrentUICulture = english;
    }
}
