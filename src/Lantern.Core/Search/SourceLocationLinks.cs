namespace Lantern.Core.Search;

/// <summary>Builds navigation targets for source locations.</summary>
public static class SourceLocationLinks
{
    /// <summary>
    /// Returns the original page URL with the indexed section anchor as its fragment, for example
    /// https://example.org/docs#light-probes. Only absolute http/https URLs that pass
    /// <see cref="UrlValidator.IsSafeDisplayUrl"/> are accepted; the query string is preserved, any
    /// existing fragment is replaced, and the anchor (taken verbatim from the page at crawl time and
    /// validated) is percent-encoded. Returns null when no safe link can be built. The anchor may no
    /// longer exist on the live page, in which case the browser simply opens the page.
    /// </summary>
    public static string? WebFragmentUrl(string? url, DocumentSourceLocation? location)
    {
        if (location?.Validate()?.Anchor is not { } anchor) return null;
        if (!UrlValidator.IsSafeDisplayUrl(url) || !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)) return null;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return null;
        UriBuilder builder = new(uri) { Fragment = Uri.EscapeDataString(anchor) };
        return builder.Uri.AbsoluteUri;
    }
}
