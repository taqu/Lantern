using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Tokens;

namespace Lantern.Infrastructure.Extraction;

/// <summary>
/// Reads printed page labels from a PDF's /PageLabels number tree (ISO 32000-1, 12.4.2).
/// Labels are kept separate from physical page numbers; physical numbers are always used for
/// navigation. Any malformed or oversized structure yields no labels rather than a guess.
/// </summary>
internal static class PdfPageLabels
{
    private const int MaxRanges = 10_000;
    private const int MaxDepth = 16;
    private const int MaxLabelLength = 40;

    private sealed record LabelRange(int StartIndex, string? Style, string Prefix, int Start);

    /// <summary>Returns a label for each zero-based page index, or null when the document has no usable labels.</summary>
    public static string?[]? Read(PdfDocument pdf, int pageCount)
    {
        try
        {
            DictionaryToken catalog = pdf.Structure.Catalog.CatalogDictionary;
            if (!catalog.TryGet(NameToken.PageLabels, out IToken? labelsToken)) return null;
            if (Resolve(pdf, labelsToken) is not DictionaryToken tree) return null;

            List<LabelRange> ranges = [];
            if (!Collect(pdf, tree, ranges, 0)) return null;
            ranges.Sort((a, b) => a.StartIndex.CompareTo(b.StartIndex));
            if (ranges.Count == 0 || ranges[0].StartIndex != 0) return null;

            string?[] labels = new string?[pageCount];
            for (int r = 0; r < ranges.Count; r++)
            {
                LabelRange range = ranges[r];
                int end = r + 1 < ranges.Count ? Math.Min(ranges[r + 1].StartIndex, pageCount) : pageCount;
                for (int page = Math.Max(range.StartIndex, 0); page < end; page++)
                {
                    long value = (long)range.Start + (page - range.StartIndex);
                    string label = range.Prefix + Format(range.Style, value);
                    labels[page] = label.Length == 0 ? null : label.Length > MaxLabelLength ? label[..MaxLabelLength] : label;
                }
            }
            return labels;
        }
        catch (Exception)
        {
            // Page labels are optional metadata; extraction continues without them.
            return null;
        }
    }

    private static bool Collect(PdfDocument pdf, DictionaryToken node, List<LabelRange> ranges, int depth)
    {
        if (depth > MaxDepth) return false;
        if (node.TryGet(NameToken.Nums, out IToken? numsToken) && Resolve(pdf, numsToken) is ArrayToken nums)
        {
            for (int i = 0; i + 1 < nums.Length; i += 2)
            {
                if (ranges.Count >= MaxRanges) return false;
                if (Resolve(pdf, nums[i]) is not NumericToken index || Resolve(pdf, nums[i + 1]) is not DictionaryToken dict) return false;
                string? style = dict.TryGet(NameToken.S, out IToken? s) && Resolve(pdf, s) is NameToken name ? name.Data : null;
                string prefix = dict.TryGet(NameToken.P, out IToken? p) && Resolve(pdf, p) is StringToken str ? str.Data : "";
                int start = dict.TryGet(NameToken.St, out IToken? st) && Resolve(pdf, st) is NumericToken n && n.Int >= 1 ? n.Int : 1;
                ranges.Add(new LabelRange(index.Int, style, prefix, start));
            }
        }
        if (node.TryGet(NameToken.Kids, out IToken? kidsToken) && Resolve(pdf, kidsToken) is ArrayToken kids)
        {
            foreach (IToken kid in kids.Data)
                if (Resolve(pdf, kid) is DictionaryToken child && !Collect(pdf, child, ranges, depth + 1)) return false;
        }
        return true;
    }

    private static IToken? Resolve(PdfDocument pdf, IToken? token)
    {
        for (int i = 0; i < 8 && token is IndirectReferenceToken reference; i++)
            token = pdf.Structure.GetObject(reference.Data).Data;
        return token;
    }

    private static string Format(string? style, long value) => style switch
    {
        "D" => value.ToString(System.Globalization.CultureInfo.InvariantCulture),
        "R" => Roman(value),
        "r" => Roman(value).ToLowerInvariant(),
        "A" => Letters(value),
        "a" => Letters(value).ToLowerInvariant(),
        _ => "", // No numbering style: the label is the prefix only.
    };

    private static string Roman(long value)
    {
        if (value is < 1 or > 4999) return value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        (int, string)[] table = [(1000, "M"), (900, "CM"), (500, "D"), (400, "CD"), (100, "C"), (90, "XC"), (50, "L"), (40, "XL"), (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I")];
        StringBuilder sb = new();
        long remaining = value;
        foreach ((int n, string s) in table)
            while (remaining >= n) { sb.Append(s); remaining -= n; }
        return sb.ToString();
    }

    // PDF letter style: A..Z, then AA..ZZ, then AAA.. (the letter repeated).
    private static string Letters(long value)
    {
        if (value is < 1 or > 26 * 10) return value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        char letter = (char)('A' + (value - 1) % 26);
        return new string(letter, (int)((value - 1) / 26) + 1);
    }
}
