using Lantern.Core.Search;
using Lantern.Web.Components.Search;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lantern.IntegrationTests.SourceLocations;

[Trait("Category", "Component")]
public sealed class SourceLocationLabelRenderingTests
{
    private static async Task<string> RenderAsync(DocumentSourceLocation? location, string? url = null, bool canJump = false, string title = "Report")
    {
        await using ServiceProvider provider = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using HtmlRenderer renderer = new(provider, NullLoggerFactory.Instance);
        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<SourceLocationLabel>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(SourceLocationLabel.Location)] = location,
                [nameof(SourceLocationLabel.Url)] = url,
                [nameof(SourceLocationLabel.Title)] = title,
                [nameof(SourceLocationLabel.CanJump)] = canJump,
            }));
            return System.Text.RegularExpressions.Regex.Replace(output.ToHtmlString(), "&#x([0-9A-Fa-f]+);", m =>
            {
                int code = Convert.ToInt32(m.Groups[1].Value, 16);
                return code is '<' or '>' or '&' or '"' or '\'' ? m.Value : char.ConvertFromUtf32(code);
            });
        });
    }

    [Fact]
    public async Task PreviewableResultsGetAKeyboardAccessibleJumpButton()
    {
        string html = await RenderAsync(new DocumentSourceLocation { StartPage = 9 }, canJump: true);
        Assert.Contains("<button type=\"button\" class=\"result-location result-location--action\"", html);
        Assert.Contains("aria-label=\"Jump to location: Page 9 — Report\"", html);
        Assert.Contains(">Page 9</span>", html);
        Assert.Contains("aria-hidden=\"true\"", html); // the icon is decorative; text carries the meaning
    }

    [Fact]
    public async Task WithoutANavigationCapabilityTheLocationIsPlainText()
    {
        string html = await RenderAsync(new DocumentSourceLocation { StartSlide = 79, SlideTitle = "間接光の概要" });
        Assert.DoesNotContain("<button", html);
        Assert.DoesNotContain("<a ", html);
        Assert.Contains("Slide 79 · 間接光の概要", html);
        Assert.Contains("Indexed location", html);
    }

    [Fact]
    public async Task WebSectionsWithRealAnchorsLinkToTheOriginalSection()
    {
        string html = await RenderAsync(new DocumentSourceLocation { HeadingPath = ["Lighting", "Light Probes"], Anchor = "light-probes" },
            url: "https://docs.example/lighting");
        Assert.Contains("href=\"https://docs.example/lighting#light-probes\"", html);
        Assert.Contains("target=\"_blank\" rel=\"noopener noreferrer\"", html);
        Assert.Contains("Lighting / Light Probes", html);
    }

    [Fact]
    public async Task UnsafeUrlsAndMetadataAreNeverRenderedAsMarkup()
    {
        string html = await RenderAsync(new DocumentSourceLocation { HeadingPath = ["<img src=x onerror=alert(1)>"], Anchor = "ok" },
            url: "javascript:alert(1)", title: "<script>x</script>");
        Assert.DoesNotContain("href=", html);
        Assert.DoesNotContain("<img", html);
        Assert.Contains("&lt;img src=x onerror=alert(1)&gt;", html);
    }

    [Fact]
    public async Task MissingLocationRendersNothing() => Assert.Equal("", (await RenderAsync(null)).Trim());

    [Fact]
    public async Task LongJapaneseHeadingsAndWorksheetNamesAreRenderedInFull()
    {
        string heading = string.Concat(Enumerable.Repeat("間接光とライトプローブの配置に関する詳細な検討", 4));
        string html = await RenderAsync(new DocumentSourceLocation { HeadingPath = ["レンダリング", heading] });
        Assert.Contains(heading, html);
        string sheet = await RenderAsync(new DocumentSourceLocation { SheetName = "非常に長いワークシート名 Lighting Probe Settings 2026", StartRow = 1, StartColumn = 1 });
        Assert.Contains("非常に長いワークシート名 Lighting Probe Settings 2026 · A1", sheet);
    }
}
