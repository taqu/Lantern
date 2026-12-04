namespace Lantern.DesktopHelper;

/// <summary>Result of asking the operating system to start something. "Started" means the request was accepted, not that a window is visible.</summary>
public sealed record LaunchAttempt(bool Started, string Detail);

/// <summary>
/// Application-owned native operations. Implementations take only validated absolute paths (and,
/// for the editor, a locally configured executable and a fixed argument vector) and never build
/// command strings or start a shell.
/// </summary>
public interface INativeLauncher
{
    LaunchAttempt OpenWithDefaultApplication(string file);
    /// <summary>Shows the file selected in the file manager, falling back to its folder where selection is unsupported.</summary>
    LaunchAttempt RevealFile(string file);
    LaunchAttempt OpenDirectory(string directory);
    LaunchAttempt StartEditor(string executable, IReadOnlyList<string> arguments);
}

public enum ConfirmationResult { Confirmed, Cancelled, Unavailable }

public sealed record ConfirmationRequest(
    string Title,
    string Question,
    IReadOnlyList<(string Label, string Value)> Details,
    IReadOnlyList<string> Warnings,
    string ConfirmLabel,
    string CancelLabel);

/// <summary>Local confirmation. Must return <see cref="ConfirmationResult.Unavailable"/> when no interactive dialog can be shown, so callers fail closed.</summary>
public interface IUserConfirmation
{
    ConfirmationResult Confirm(ConfirmationRequest request);
    void ShowError(string title, string message);
}
