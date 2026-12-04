using Lantern.Core.Search;

namespace Lantern.Web.DocumentPreview;

/// <summary>Splits highlighted passage text into original lines ('\n'; a preceding '\r' is dropped) for line-numbered display.</summary>
public static class PreviewLines
{
    public static IReadOnlyList<IReadOnlyList<SnippetSegment>> Split(IReadOnlyList<SnippetSegment> segments)
    {
        List<IReadOnlyList<SnippetSegment>> lines = [];
        List<SnippetSegment> current = [];
        foreach (SnippetSegment segment in segments)
        {
            string[] parts = segment.Text.Split('\n');
            for (int i = 0; i < parts.Length; i++)
            {
                if (i > 0)
                {
                    lines.Add(current);
                    current = [];
                }
                string part = i < parts.Length - 1 ? parts[i].TrimEnd('\r') : parts[i];
                if (part.Length > 0) current.Add(segment with { Text = part });
            }
        }
        lines.Add(current);
        return lines;
    }
}
