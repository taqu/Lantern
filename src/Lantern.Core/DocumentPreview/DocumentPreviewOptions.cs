namespace Lantern.Core.DocumentPreview;

/// <summary>
/// Configuration for the search result document preview panel (UX-5).
/// Preview never grants access on its own: native previews additionally require
/// <c>DocumentAccess</c> and every preview requires the source crawler to be approved.
/// Changes require an application restart.
/// </summary>
public sealed class DocumentPreviewOptions
{
    public const string SectionName = "DocumentPreview";

    public const int MaxSectionsPerRequestLimit = 50;
    public const int MaxCharactersPerResponseLimit = 1_000_000;

    /// <summary>Master switch. When false every preview request is rejected.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Allow browser-native PDF and image previews delivered through the Document Access API.</summary>
    public bool AllowNativePreview { get; set; } = true;

    /// <summary>Allow extended extracted text (indexed passages beyond the search snippet).</summary>
    public bool AllowExtractedTextPreview { get; set; } = true;

    /// <summary>
    /// Allow extended indexed text for web crawler documents. Web sources have no per-crawler
    /// disclosure approval, so this is an explicit, separate administrator opt-in. Default false.
    /// </summary>
    public bool AllowWebContentPreview { get; set; } = false;

    /// <summary>Number of passages returned when a preview is first opened.</summary>
    public int InitialSectionCount { get; set; } = 3;

    /// <summary>Upper bound for passages returned by one request.</summary>
    public int MaxSectionsPerRequest { get; set; } = 10;

    /// <summary>Upper bound for passage characters returned by one request.</summary>
    public int MaxCharactersPerResponse { get; set; } = 50_000;

    public string? GetValidationError()
    {
        if (MaxSectionsPerRequest is < 1 or > MaxSectionsPerRequestLimit)
            return $"DocumentPreview:MaxSectionsPerRequest must be between 1 and {MaxSectionsPerRequestLimit} (got {MaxSectionsPerRequest}).";
        if (InitialSectionCount < 1 || InitialSectionCount > MaxSectionsPerRequest)
            return $"DocumentPreview:InitialSectionCount must be between 1 and MaxSectionsPerRequest (got {InitialSectionCount}).";
        if (MaxCharactersPerResponse is < 1_000 or > MaxCharactersPerResponseLimit)
            return $"DocumentPreview:MaxCharactersPerResponse must be between 1000 and {MaxCharactersPerResponseLimit} (got {MaxCharactersPerResponse}).";
        return null;
    }
}
