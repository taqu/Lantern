using System.Globalization;
using System.Text;

namespace Lantern.Core.Search;

/// <summary>
/// Produces localized display text for a <see cref="DocumentSourceLocation"/> at the presentation
/// boundary. English and Japanese are supported; any other culture falls back to English.
/// Original source text (headings, slide titles, worksheet names) is never translated.
/// </summary>
public static class SourceLocationFormatter
{
    public static readonly CultureInfo English = CultureInfo.GetCultureInfo("en");
    public static readonly CultureInfo Japanese = CultureInfo.GetCultureInfo("ja");

    private const string Dash = "–";
    private const string Dot = " · ";
    private const string PathSeparator = " / ";

    /// <summary>Returns a short label such as "Pages 9–10", "Lighting · B12:D18" or "Rendering / Lighting · Lines 72–94", or null when there is nothing to show.</summary>
    public static string? Format(DocumentSourceLocation? location, CultureInfo? culture = null)
    {
        if (location?.Validate() is not { } loc) return null;
        bool ja = IsJapanese(culture);
        StringBuilder text = new();

        switch (loc.Kind)
        {
            case SourceLocationKind.PdfPage:
                text.Append(Pages(loc.StartPage!.Value, loc.EndPage!.Value, ja));
                if (loc.PageLabel != null)
                    text.Append(Dot).Append(ja ? "印刷ページ " : "Printed page ").Append(loc.PageLabel);
                AppendHeadings(text, loc, Dot);
                break;
            case SourceLocationKind.PresentationSlide:
                text.Append(Range(loc.StartSlide!.Value, loc.EndSlide!.Value, ja ? "スライド " : "Slide ", ja ? "スライド " : "Slides ", ""));
                if (loc.SpeakerNotes == true) text.Append(Dot).Append(ja ? "発表者ノート" : "Speaker notes");
                else if (loc.SlideTitle != null) text.Append(Dot).Append(loc.SlideTitle);
                break;
            case SourceLocationKind.SpreadsheetRange:
                string? cells = CellRange(loc, ja);
                if (cells == null) text.Append(ja ? "シート: " : "Sheet: ").Append(loc.SheetName);
                else text.Append(loc.SheetName).Append(Dot).Append(cells);
                break;
            case SourceLocationKind.TextLineRange:
                if (loc.HeadingPath is { Count: > 0 })
                    text.Append(string.Join(PathSeparator, loc.HeadingPath)).Append(Dot);
                text.Append(Lines(loc.StartLine!.Value, loc.EndLine!.Value, ja));
                break;
            case SourceLocationKind.DocumentSection:
            case SourceLocationKind.WebSection:
                if (loc.HeadingPath is { Count: > 0 }) text.Append(string.Join(PathSeparator, loc.HeadingPath));
                else return null;
                break;
            default:
                return null;
        }
        return text.Length == 0 ? null : text.ToString();
    }

    /// <summary>The generic word for the location type, used in accessible names ("Page", "Slide", "Sheet", "Lines", "Section").</summary>
    public static string KindName(SourceLocationKind kind, CultureInfo? culture = null)
    {
        bool ja = IsJapanese(culture);
        return kind switch
        {
            SourceLocationKind.PdfPage => ja ? "ページ" : "Page",
            SourceLocationKind.PresentationSlide => ja ? "スライド" : "Slide",
            SourceLocationKind.SpreadsheetRange => ja ? "シート" : "Sheet",
            SourceLocationKind.TextLineRange => ja ? "行" : "Lines",
            SourceLocationKind.DocumentSection or SourceLocationKind.WebSection => ja ? "セクション" : "Section",
            _ => ja ? "位置情報を利用できません" : "Location unavailable",
        };
    }

    /// <summary>Localized UI strings used around source locations.</summary>
    public static string Text(string key, CultureInfo? culture = null)
    {
        bool ja = IsJapanese(culture);
        return key switch
        {
            "JumpToLocation" => ja ? "該当箇所へ移動" : "Jump to location",
            "ReturnToMatchingLocation" => ja ? "一致箇所に戻る" : "Return to matching location",
            "LocationUnavailable" => ja ? "位置情報を利用できません" : "Location unavailable",
            "IndexedLocation" => ja ? "インデックス時の位置" : "Indexed location",
            "OpenSectionOnSite" => ja ? "元のページの該当セクションを開く" : "Open section on original page",
            // UX-7 matching passages
            "MatchingPassages" => ja ? "関連する箇所" : "Matching passages",
            "ShowMatchingPassages" => ja ? "関連箇所を表示" : "Show matching passages",
            "HideMatchingPassages" => ja ? "関連箇所を閉じる" : "Hide matching passages",
            "AdditionalMatchingPassages" => ja ? "その他の関連箇所" : "Additional matching passages",
            "BestMatch" => ja ? "最も関連する箇所" : "Best match",
            "RelatedPassage" => ja ? "関連する文章" : "Related passage",
            "Relevance" => ja ? "関連度順" : "Relevance",
            "SourceOrder" => ja ? "文書内の出現順" : "Source order",
            "ShowMore" => ja ? "さらに表示" : "Show more",
            "PreviewThisPassage" => ja ? "この箇所をプレビュー" : "Preview this passage",
            "NoAdditionalMatchingPassages" => ja ? "その他の関連箇所はありません" : "No additional matching passages.",
            "LoadingPassages" => ja ? "関連箇所を読み込んでいます…" : "Loading matching passages…",
            "PassagesForbidden" => ja ? "この文書の関連箇所は表示できません。" : "Matching passages are not available for this document.",
            "PassagesStale" => ja ? "検索後に文書が更新されました。再検索すると最新の関連箇所を表示できます。" : "This document changed after you searched. Search again to see its current passages.",
            "PassagesNotFound" => ja ? "この文書は利用できなくなりました。" : "This document is no longer available.",
            "PassagesUnavailable" => ja ? "関連箇所を一時的に取得できません。" : "Matching passages are temporarily unavailable.",
            "PassagesLimited" => ja ? "上位の関連箇所のみ表示しています。" : "Showing the best matches found; the list is limited.",
            "Retry" => ja ? "再試行" : "Retry",
            // UX-10 similar documents
            "SimilarDocuments" => ja ? "類似文書" : "Similar documents",
            "ShowSimilarDocuments" => ja ? "類似文書を表示" : "Show similar documents",
            "HideSimilarDocuments" => ja ? "類似文書を閉じる" : "Hide similar documents",
            "LoadingSimilarDocs" => ja ? "類似文書を読み込んでいます…" : "Loading similar documents…",
            "NoSimilarDocs" => ja ? "類似文書は見つかりませんでした" : "No similar documents found.",
            "SimilarDocsForbidden" => ja ? "この文書の類似文書は表示できません。" : "Similar documents are not available for this document.",
            "SimilarDocsNotFound" => ja ? "この文書は利用できなくなりました。" : "This document is no longer available.",
            "SimilarDocsUnavailable" => ja ? "類似文書を一時的に取得できません。" : "Similar documents are temporarily unavailable.",
            "SimilarDocsLimited" => ja ? "上位の類似文書のみ表示しています。" : "Showing the best matches found; the list is limited.",
            "ScopeThisPassage" => ja ? "この箇所" : "This passage",
            "ScopeEntireDocument" => ja ? "文書全体" : "Entire document",
            "FindRelatedDocuments" => ja ? "関連文書を探す" : "Find related documents",
            // UX-8 desktop actions
            "DesktopActions" => ja ? "デスクトップで開く" : "Desktop",
            "DesktopActionsLabel" => ja ? "Lantern Desktop Helper の操作" : "Lantern Desktop Helper actions",
            "OpenOriginal" => ja ? "元のファイルを開く" : "Open Original",
            "RevealFile" => ja ? "フォルダーで表示" : "Reveal in Folder",
            "OpenDirectory" => ja ? "格納フォルダーを開く" : "Open Folder",
            "OpenInEditor" => ja ? "エディターで開く" : "Open in Editor",
            "OpenPassageInEditor" => ja ? "この箇所をエディターで開く" : "Open this passage in editor",
            "DesktopRequesting" => ja ? "Desktop Helper の起動を準備しています…" : "Preparing the Desktop Helper…",
            "DesktopRequested" => ja ? "Lantern Desktop Helper の起動を要求しました。ブラウザーの確認と Helper の確認画面に従ってください。何も起きない場合は Helper をインストールするか、パスをコピーしてください。" : "Lantern Desktop Helper requested. Follow your browser's prompt and the Helper's confirmation. If nothing happens, install the Helper or use Copy Path.",
            "DesktopLaunchAgain" => ja ? "もう一度起動" : "Launch again",
            "DesktopHelperRequired" => ja ? "この操作には Lantern Desktop Helper が必要です。" : "Lantern Desktop Helper is required for this operation.",
            "DesktopFailed" => ja ? "デスクトップ操作を開始できませんでした。" : "The desktop action could not be started.",
            _ => key,
        };
    }

    public static bool IsJapanese(CultureInfo? culture) =>
        culture != null && culture.TwoLetterISOLanguageName.Equals("ja", StringComparison.OrdinalIgnoreCase);

    private static string Pages(int start, int end, bool ja) =>
        ja ? (start == end ? $"{start} ページ" : $"{start}{Dash}{end} ページ")
           : (start == end ? $"Page {start}" : $"Pages {start}{Dash}{end}");

    private static string Lines(int start, int end, bool ja) =>
        ja ? (start == end ? $"{start} 行目" : $"{start}{Dash}{end} 行")
           : (start == end ? $"Line {start}" : $"Lines {start}{Dash}{end}");

    private static string Range(int start, int end, string single, string plural, string suffix) =>
        start == end ? $"{single}{start}{suffix}" : $"{plural}{start}{Dash}{end}{suffix}";

    private static string? CellRange(DocumentSourceLocation loc, bool ja)
    {
        if (loc.StartRow is not int startRow || loc.EndRow is not int endRow) return null;
        if (loc.StartColumn is int startColumn && loc.EndColumn is int endColumn)
        {
            string first = SpreadsheetColumn.ToName(startColumn) + startRow;
            string last = SpreadsheetColumn.ToName(endColumn) + endRow;
            return first == last ? first : $"{first}:{last}";
        }
        return ja ? (startRow == endRow ? $"{startRow} 行目" : $"{startRow}{Dash}{endRow} 行")
                  : (startRow == endRow ? $"Row {startRow}" : $"Rows {startRow}{Dash}{endRow}");
    }

    private static void AppendHeadings(StringBuilder text, DocumentSourceLocation loc, string separator)
    {
        if (loc.HeadingPath is { Count: > 0 })
            text.Append(separator).Append(string.Join(PathSeparator, loc.HeadingPath));
    }
}

/// <summary>Converts between one-based column numbers and spreadsheet column names (1 = A, 27 = AA, 16384 = XFD).</summary>
public static class SpreadsheetColumn
{
    public static string ToName(int column)
    {
        if (column < 1 || column > DocumentSourceLocation.MaxColumn)
            throw new ArgumentOutOfRangeException(nameof(column), column, $"Column must be between 1 and {DocumentSourceLocation.MaxColumn}.");
        Span<char> buffer = stackalloc char[4];
        int position = buffer.Length;
        int value = column;
        while (value > 0)
        {
            value--;
            buffer[--position] = (char)('A' + value % 26);
            value /= 26;
        }
        return new string(buffer[position..]);
    }

    public static bool TryParse(string? name, out int column)
    {
        column = 0;
        if (string.IsNullOrEmpty(name) || name.Length > 3) return false;
        int value = 0;
        foreach (char c in name)
        {
            char upper = char.ToUpperInvariant(c);
            if (upper is < 'A' or > 'Z') return false;
            value = value * 26 + (upper - 'A' + 1);
        }
        if (value > DocumentSourceLocation.MaxColumn) return false;
        column = value;
        return true;
    }
}
