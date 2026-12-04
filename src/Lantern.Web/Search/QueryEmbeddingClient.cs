using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Lantern.Embedding;
using Lantern.Infrastructure.Search;
using Microsoft.Extensions.Options;

namespace Lantern.Web.Search;

/// <summary>
/// Embeds a search query with Lantern's local embedding server — the same endpoint, request shape
/// (<c>{"text": …}</c>) and model that Meilisearch's REST embedder uses — so a vector computed once
/// per search context can be supplied to document-scoped hybrid searches instead of having the
/// search engine embed the same query again for every expansion.
/// </summary>
public sealed class QueryEmbeddingClient(IOptions<EmbeddingOptions> options) : IQueryEmbeddingProvider, IDisposable
{
    private const int ExpectedDimensions = 384;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(Math.Clamp(options.Value.RequestTimeoutSeconds, 5, 120)) };

    public async Task<float[]?> EmbedQueryAsync(string text, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await _http.PostAsJsonAsync(options.Value.Endpoint, new { text }, cancellationToken);
        if (!response.IsSuccessStatusCode) return null;
        EmbedResponse? body = await response.Content.ReadFromJsonAsync<EmbedResponse>(cancellationToken);
        // Only a vector of the configured embedder's dimensions is compatible with the index.
        return body?.Embedding is { Length: ExpectedDimensions } vector && vector.All(float.IsFinite) ? vector : null;
    }

    public void Dispose() => _http.Dispose();

    private sealed class EmbedResponse
    {
        [JsonPropertyName("embedding")] public float[]? Embedding { get; set; }
    }
}
