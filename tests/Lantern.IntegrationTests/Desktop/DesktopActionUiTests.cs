using System.Text.RegularExpressions;
using Lantern.Core.Search;
using Lantern.DesktopProtocol;
using Lantern.Web.Components.Search;
using Lantern.Web.Desktop;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lantern.IntegrationTests.Desktop;

[Trait("Category", "Component")]
public sealed class DesktopActionUiTests
{
    private static readonly Guid Crawler = Guid.NewGuid();
    private static readonly DesktopLaunchOperation[] All = Enum.GetValues<DesktopLaunchOperation>();

    private static SearchPageItem Item(string extension, string sourceType = "file", Guid? crawler = null) =>
        new("doc123", "Lighting <b>shader</b>", null, @"D:\Projects\Lighting" + extension, "snippet", extension.TrimStart('.').ToUpperInvariant(),
            SourceId: (crawler ?? Crawler).ToString(), SourceType: sourceType, Extension: extension, RepresentativeChunkId: "chunk-rep");

    private static async Task<string> RenderAsync(Dictionary<string, object?> parameters)
    {
        ServiceCollection services = new();
        services.AddLogging();
        await using ServiceProvider provider = services.BuildServiceProvider();
        await using HtmlRenderer renderer = new(provider, NullLoggerFactory.Instance);
        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<DesktopDocumentActions>(ParameterView.FromDictionary(parameters));
            return Regex.Replace(output.ToHtmlString(), " b-[a-z0-9]{10}", "");
        });
    }

    [Fact]
    public void AvailabilityFollowsCrawlerPolicyAndFileType()
    {
        DesktopActionContext context = new(All, new HashSet<Guid> { Crawler });
        Assert.Equal(All.Except([DesktopLaunchOperation.OpenInEditor]), context.For(Item(".pdf")));
        Assert.Equal(All.Except([DesktopLaunchOperation.OpenOriginal]), context.For(Item(".hlsl")));
        Assert.Equal([DesktopLaunchOperation.RevealFile, DesktopLaunchOperation.OpenDirectory], context.For(Item(".exe")));
        Assert.Empty(context.For(Item(".pdf", sourceType: "web")));
        Assert.Empty(context.For(Item(".pdf", crawler: Guid.NewGuid())));
        Assert.Empty(DesktopActionContext.None.For(Item(".pdf")));
    }

    [Fact]
    public void DisabledOperationsAreNotOffered()
    {
        DesktopActionContext context = new([DesktopLaunchOperation.RevealFile], new HashSet<Guid> { Crawler });
        Assert.Equal([DesktopLaunchOperation.RevealFile], context.For(Item(".pdf")));
    }

    [Fact]
    public async Task CompactMenuCarriesOnlyIdentifiers()
    {
        string html = await RenderAsync(new()
        {
            [nameof(DesktopDocumentActions.DocumentId)] = "doc123",
            [nameof(DesktopDocumentActions.Title)] = "Lighting <b>shader</b>",
            [nameof(DesktopDocumentActions.ChunkId)] = "chunk-rep",
            [nameof(DesktopDocumentActions.Operations)] = new[] { DesktopLaunchOperation.OpenOriginal, DesktopLaunchOperation.RevealFile },
        });
        Assert.Contains("<details class=\"desktop-menu\">", html);
        Assert.Contains("data-desktop-op=\"OpenOriginal\" data-desktop-doc=\"doc123\" data-desktop-chunk=\"chunk-rep\"", html);
        Assert.Contains("data-desktop-op=\"RevealFile\"", html);
        Assert.DoesNotContain("OpenInEditor", html);
        Assert.DoesNotContain("D:\\", html);        // no paths in the markup
        Assert.DoesNotContain("lantern://", html);   // no tickets before the user's click
        Assert.DoesNotContain("<b>shader</b>", html);
        Assert.Matches("aria-label=\"[^\"]+: Lighting &lt;b&gt;shader&lt;/b&gt;\"", html);
    }

    [Fact]
    public async Task NothingIsRenderedWithoutOperations()
    {
        string html = await RenderAsync(new()
        {
            [nameof(DesktopDocumentActions.DocumentId)] = "doc123",
            [nameof(DesktopDocumentActions.Operations)] = Array.Empty<DesktopLaunchOperation>(),
        });
        Assert.Equal("", html.Trim());
    }

    [Fact]
    public async Task PassageButtonUsesThePassageItself()
    {
        string html = await RenderAsync(new()
        {
            [nameof(DesktopDocumentActions.DocumentId)] = "doc123",
            [nameof(DesktopDocumentActions.ChunkId)] = "chunk-420",
            [nameof(DesktopDocumentActions.Operations)] = new[] { DesktopLaunchOperation.OpenInEditor },
            [nameof(DesktopDocumentActions.Inline)] = true,
        });
        Assert.DoesNotContain("<details", html);
        Assert.Contains("data-desktop-op=\"OpenInEditor\" data-desktop-doc=\"doc123\" data-desktop-chunk=\"chunk-420\"", html);
    }

    [Fact]
    public async Task LabelsAreLocalized()
    {
        // The search page renders English labels (as for UX-6/UX-7); Japanese text is available per culture.
        System.Globalization.CultureInfo ja = new("ja-JP");
        Assert.Equal("元のファイルを開く", SourceLocationFormatter.Text("OpenOriginal", ja));
        Assert.Equal("フォルダーで表示", SourceLocationFormatter.Text("RevealFile", ja));
        Assert.Equal("エディターで開く", SourceLocationFormatter.Text("OpenInEditor", ja));
        string en = await RenderAsync(new()
        {
            [nameof(DesktopDocumentActions.DocumentId)] = "doc123",
            [nameof(DesktopDocumentActions.Operations)] = new[] { DesktopLaunchOperation.OpenOriginal },
        });
        Assert.Contains("Open Original", en);
    }
}
