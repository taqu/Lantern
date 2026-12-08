namespace Lantern.Core.DocumentAccess;

public sealed class DocumentAccessOptions
{
    public const string SectionName = "DocumentAccess";
    public bool Enabled { get; set; } = false;
    public bool AllowInlinePreview { get; set; } = true;
    public bool AllowDownload { get; set; } = true;
}
