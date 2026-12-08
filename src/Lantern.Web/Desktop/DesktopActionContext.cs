using Lantern.Core.Search;
using Lantern.DesktopProtocol;

namespace Lantern.Web.Desktop;

/// <summary>
/// Which desktop actions to show on a search page. Computed once per search from configuration and
/// crawler policy; no filesystem access per result. A presentation hint only — the server checks
/// again at issuance and redemption, and the Helper validates everything locally.
/// </summary>
public sealed record DesktopActionContext(IReadOnlyList<DesktopLaunchOperation> Operations, IReadOnlySet<Guid> CrawlerIds)
{
    public static readonly DesktopActionContext None = new([], new HashSet<Guid>());

    public bool IsEmpty => Operations.Count == 0 || CrawlerIds.Count == 0;

    public IReadOnlyList<DesktopLaunchOperation> For(SearchPageItem item)
    {
        if (IsEmpty || SourcePathHelper.IsWebResult(item) || !Guid.TryParse(item.SourceId, out Guid crawlerId) || !CrawlerIds.Contains(crawlerId))
            return [];
        string? extension = item.Extension ?? (item.Path != null ? Path.GetExtension(item.Path) : null);
        return Operations.Where(op => op switch
        {
            DesktopLaunchOperation.OpenOriginal => DesktopFileTypes.CanOpenOriginal(extension),
            DesktopLaunchOperation.OpenInEditor => DesktopFileTypes.CanOpenInEditor(extension),
            _ => true,
        }).ToList();
    }

    public bool CanOpenInEditor(SearchPageItem item) => For(item).Contains(DesktopLaunchOperation.OpenInEditor);
}
