namespace Lantern.Web.DocumentPreview;

/// <summary>Clipboard request raised by the preview panel and handled by the search page.</summary>
public sealed record PreviewCopyRequest(string Text, string SuccessMessage);
