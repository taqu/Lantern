namespace Lantern.Core.DocumentAccess;

public sealed record DocumentAccessInfo(
    bool CanOpen,
    bool CanDownload,
    string? OpenUrl,
    string? DownloadUrl);
