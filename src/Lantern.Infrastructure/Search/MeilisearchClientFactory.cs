using System.Net.Http.Headers;
using Meilisearch;

namespace Lantern.Infrastructure.Search;

/// <summary>
/// Returns cached <see cref="MeilisearchClient"/> instances bound to the
/// credential of the requested role. Clients are created lazily on first
/// access and reused for the lifetime of the factory.
/// <para>
/// Credentials are resolved at <em>request</em> time, not at client creation
/// time. Singletons (and hosted services) that depend on a client are
/// constructed before any <c>IHostedService.StartAsync</c> runs, i.e. before
/// <see cref="IMeilisearchCredentialManager.EnsureCredentialsAsync"/> has
/// completed, so the client must not touch the credential manager until it
/// actually sends a request.
/// </para>
/// </summary>
public sealed class MeilisearchClientFactory : IMeilisearchClientFactory
{
    private readonly MeilisearchOptions _options;
    private readonly IMeilisearchCredentialManager _credentialManager;
    private readonly object _gate = new();
    private readonly Dictionary<MeilisearchCredentialRole, MeilisearchClient> _clients = new();
    private HttpClient? _indexingHttp;

    public MeilisearchClientFactory(
        MeilisearchOptions options,
        IMeilisearchCredentialManager credentialManager)
    {
        _options = options;
        _credentialManager = credentialManager;
    }

    public async Task EnsureClientsAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            foreach (MeilisearchCredentialRole role in Enum.GetValues<MeilisearchCredentialRole>())
            {
                if (_clients.TryGetValue(role, out MeilisearchClient? existing))
                {
                    continue;
                }

                MeilisearchCredential credential;
                try
                {
                    credential = _credentialManager.GetCredential(role);
                }
                catch (InvalidOperationException)
                {
                    // Optional roles (MCP, Preview) may be absent when keys were loaded from the
                    // local secret store without a master key. Requests on that role fail later.
                    continue;
                }
                HttpClient http = role == MeilisearchCredentialRole.Indexing ? GetIndexingHttpClient() : CreateHttpClient(role);
                MeilisearchClient client = new MeilisearchClient(http, credential.KeyValue);
                _clients[role] = client;
            }
        }
    }

    public MeilisearchClient GetSearchClient() => Get(MeilisearchCredentialRole.Search);

    public MeilisearchClient GetIndexingClient() => Get(MeilisearchCredentialRole.Indexing);

    public HttpClient GetIndexingHttpClient()
    {
        lock (_gate)
            return _indexingHttp ??= CreateHttpClient(MeilisearchCredentialRole.Indexing);
    }

    public MeilisearchClient GetAdminClient() => Get(MeilisearchCredentialRole.Admin);

    public MeilisearchClient GetMcpClient() => Get(MeilisearchCredentialRole.Mcp);

    public MeilisearchClient GetPreviewClient() => Get(MeilisearchCredentialRole.Preview);

    private MeilisearchClient Get(MeilisearchCredentialRole role)
    {
        lock (_gate)
        {
            if (_clients.TryGetValue(role, out MeilisearchClient? existing))
                return existing;

            HttpClient http = role == MeilisearchCredentialRole.Indexing ? GetIndexingHttpClient() : CreateHttpClient(role);
            MeilisearchClient client = new MeilisearchClient(http, "");
            _clients[role] = client;
            return client;
        }
    }

    private HttpClient CreateHttpClient(MeilisearchCredentialRole role) =>
        new(new CredentialHandler(_credentialManager, role, new MeilisearchMessageHandler(
            new TaskPollingResponseHandler(new SocketsHttpHandler
            {
                ConnectTimeout = TimeSpan.FromSeconds(Math.Max(1, _options.ConnectTimeoutSeconds))
            }))))
        {
            BaseAddress = new Uri(_options.Url),
            Timeout = TimeSpan.FromSeconds(Math.Max(1, _options.HttpRequestTimeoutSeconds))
        };

    /// <summary>Attaches the role's Bearer token to each outgoing request.</summary>
    private sealed class CredentialHandler(
        IMeilisearchCredentialManager credentialManager,
        MeilisearchCredentialRole role,
        HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            MeilisearchCredential credential = credentialManager.GetCredential(role);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential.KeyValue);
            return base.SendAsync(request, cancellationToken);
        }
    }

    private sealed class TaskPollingResponseHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            HttpResponseMessage response = await base.SendAsync(request, ct);
            string path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Get && (path.EndsWith("/tasks", StringComparison.Ordinal) ||
                path.Contains("/tasks/", StringComparison.Ordinal)) && (int)response.StatusCode is 408 or 429 or >= 500)
            {
                using (response)
                {
                    var header = response.Headers.RetryAfter;
                    TimeSpan? delay = header?.Delta ?? (header?.Date - DateTimeOffset.UtcNow);
                    throw new MeilisearchPollingException(response.StatusCode, delay);
                }
            }
            return response;
        }
    }
}

internal sealed class MeilisearchPollingException(System.Net.HttpStatusCode statusCode, TimeSpan? retryAfter)
    : HttpRequestException($"Meilisearch task polling returned HTTP {(int)statusCode}.", null, statusCode)
{
    public TimeSpan? RetryAfter { get; } = retryAfter;
}
