using Lantern.Infrastructure.Search;
using Meilisearch;

namespace Lantern.IntegrationTests;

/// <summary>
/// Test-only <see cref="IMeilisearchClientFactory"/> that returns a single
/// pre-constructed <see cref="MeilisearchClient"/> for every role.
/// </summary>
internal sealed class TestMeilisearchClientFactory : IMeilisearchClientFactory
{
    private readonly MeilisearchClient _client;
    private readonly HttpClient? _http;

    public TestMeilisearchClientFactory(MeilisearchClient client, HttpClient? http = null)
    {
        _client = client;
        _http = http;
    }

    public Task EnsureClientsAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public MeilisearchClient GetSearchClient() => _client;

    public MeilisearchClient GetIndexingClient() => _client;
    public HttpClient? GetIndexingHttpClient() => _http;

    public MeilisearchClient GetAdminClient() => _client;

    public MeilisearchClient GetMcpClient() => _client;

    public MeilisearchClient GetPreviewClient() => _client;
}

internal sealed class ReadyMeilisearchCredentials(string apiKey) : IMeilisearchCredentialManager
{
    public bool IsReady => true;
    public Task EnsureCredentialsAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public MeilisearchCredential GetCredential(MeilisearchCredentialRole role) => new(role, apiKey, null, null);
}
