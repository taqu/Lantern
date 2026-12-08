using System.Text;
using Lantern.IntegrationTests.SourceLocations;

namespace Lantern.IntegrationTests.MatchingPassages;

/// <summary>Deterministic UX-7 fixture documents.</summary>
public static class PassageFixtures
{
    public const string Unrelated = "Shadow map cascade tuning and texture streaming budgets.";

    /// <summary>Fixture A: 50 pages; Light Probe passages on pages 12, 28 and 46 only.</summary>
    public static string PdfPage(int page) => page switch
    {
        12 => "Light Probe placement strategy for static scenes.|Light Probe interpolation algorithm uses tetrahedral blending.",
        28 => "Light Probe density versus interpolation accuracy.",
        46 => "Spherical harmonics encode Light Probe irradiance per probe.",
        _ => $"Page {page}. {Unrelated}",
    };

    /// <summary>Fixture C: slide 3 holds two separate explanations far apart, so it is split into several passages.</summary>
    public static string SlideBody(int slide)
    {
        if (slide != 3) return $"Slide {slide} discusses {Unrelated}";
        StringBuilder text = new("Light Probe placement strategy: place probes where lighting changes. ");
        for (int i = 0; i < 70; i++) text.Append($"Filler sentence {i} about texture streaming budgets and memory pools. ");
        text.Append("Light Probe interpolation algorithm: blend the four nearest probes.");
        return text.ToString();
    }
}

/// <summary>Writes the UX-7 fixture files (used by tests and by manual Production verification).</summary>
public static class PassageFixtureFiles
{
    public static void WriteAll(string directory)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllBytes(Path.Combine(directory, "Rendering Architecture.pdf"), SourceLocationFixtures.BuildPdf(50, PassageFixtures.PdfPage, pageLabels: false));
        File.WriteAllBytes(Path.Combine(directory, "lighting-deck.pptx"), SourceLocationFixtures.BuildPptx(5, s => $"Slide {s}", PassageFixtures.SlideBody, original: false));
        File.WriteAllText(Path.Combine(directory, "gi-notes.md"), string.Join("\n\n", new[]
        {
            "# Global Illumination Notes",
            "Light Probe placement.",
            "動的オブジェクトの間接照明には空間内のサンプル点を利用する。",
            "Spherical Harmonicsによる照明情報の補間。",
            "最後に 御清聴ありがとうございました",
        }) + "\n", new UTF8Encoding(false));
    }
}
