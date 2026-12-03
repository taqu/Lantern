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

    public static DocumentAccessOutcome Success(string filePath, string contentType, string fileName) =>
        new() { IsSuccess = true, FilePath = filePath, ContentType = contentType, FileName = fileName };

    public static DocumentAccessOutcome Fail(DocumentAccessError error) =>
        new() { IsSuccess = false, Error = error };
}
