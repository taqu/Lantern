namespace Lantern.Core.DocumentAccess;

public enum DocumentAccessError
{
    Disabled,
    NotFound,
    Forbidden,
    Unavailable,
    ServerError
}

public sealed class DocumentAccessOutcome
{
    private DocumentAccessOutcome() { }

    public bool IsSuccess { get; private init; }
    public DocumentAccessError? Error { get; private init; }
    public string? FilePath { get; private init; }
    public string? ContentType { get; private init; }
    public string? FileName { get; private init; }

    /// <summary>True when the file may be delivered with an inline disposition.</summary>
    public bool IsInline { get; private init; }

    public static DocumentAccessOutcome Success(string filePath, string contentType, string fileName, bool isInline = false) =>
        new() { IsSuccess = true, FilePath = filePath, ContentType = contentType, FileName = fileName, IsInline = isInline };

    public static DocumentAccessOutcome Fail(DocumentAccessError error) =>
        new() { IsSuccess = false, Error = error };
}
