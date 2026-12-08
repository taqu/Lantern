using System.Collections.Concurrent;
using Lantern.Core.Administration;
using Lantern.Core.DocumentAccess;
using Lantern.Core.DocumentPreview;
using Lantern.Core.Search;
using Lantern.Infrastructure.Persistence;
using Lantern.Infrastructure.Search;
using Meilisearch;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Lantern.IntegrationTests.DocumentPreview;

/// <summary>
/// A Lantern host with real SQLite authorization data, the real Document Access and Document
/// Preview services, and an in-memory passage store standing in for the Meilisearch chunk index.
/// </summary>
public sealed class PreviewTestSite : IAsyncDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lantern-preview-" + Guid.NewGuid().ToString("N"));
    private readonly OfflineLanternHost _host;
    private readonly WebApplicationFactory<Program> _app;

    public Guid AllowedCrawler { get; } = Guid.NewGuid();
    public Guid BlockedCrawler { get; } = Guid.NewGuid();
    public Guid WebCrawler { get; } = Guid.NewGuid();
    public string FilesRoot { get; }
    public string BlockedRoot { get; }
    public FakeContentStore Store { get; } = new();
    public HttpClient Client { get; }

    public PreviewTestSite(IDictionary<string, string?>? settings = null, bool storeAvailable = true,
        Action<IServiceCollection>? configureServices = null, MeilisearchClient? liveClient = null)
    {
        FilesRoot = Path.Combine(_dir, "files");
        BlockedRoot = Path.Combine(_dir, "blocked");
        Directory.CreateDirectory(FilesRoot);
        Directory.CreateDirectory(BlockedRoot);
        Store.IsAvailable = storeAvailable;

        Dictionary<string, string?> all = new()
        {
            ["DocumentAccess:Enabled"] = "true",
        };
        foreach (var (key, value) in settings ?? new Dictionary<string, string?>()) all[key] = value;

        _host = new OfflineLanternHost(_dir);
        _app = _host.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(all));
            if (liveClient is not null) builder.UseStaticWebAssets();
            builder.ConfigureServices(services =>
            {
                if (liveClient is null)
                {
                    services.RemoveAll<IDocumentContentStore>();
                    services.AddSingleton<IDocumentContentStore>(Store);
                }
                else
                {
                    services.AddSingleton<IMeilisearchClientFactory>(new TestMeilisearchClientFactory(liveClient));
                }
                configureServices?.Invoke(services);
            });
        });
        if (liveClient is not null)
        {
            _app.UseKestrel(options => options.Listen(System.Net.IPAddress.Loopback, 0));
            Client = _app.CreateClient();
        }
        else Client = _app.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
    }

    public string DatabasePath => Path.Combine(_dir, "database", "lantern.db");

    public IServiceProvider Services => _app.Services;

    public IDocumentPreviewService Preview => _app.Services.GetRequiredService<IDocumentPreviewService>();

    public async Task SeedCrawlersAsync(bool enabled = false)
    {
        await using LanternDbContext db = await CreateDbAsync();
        db.CrawlerDefinitions.AddRange(
            new CrawlerDefinition { Id = AllowedCrawler, Name = "Allowed", CrawlerType = "file", Enabled = enabled },
            new CrawlerDefinition { Id = BlockedCrawler, Name = "Blocked", CrawlerType = "file", Enabled = enabled },
            new CrawlerDefinition { Id = WebCrawler, Name = "Web", CrawlerType = "web" });
        db.FileCrawlerProfiles.AddRange(
            new FileCrawlerProfileRecord { CrawlerId = AllowedCrawler, RootPath = FilesRoot, AllowDocumentAccess = true },
            new FileCrawlerProfileRecord { CrawlerId = BlockedCrawler, RootPath = BlockedRoot, AllowDocumentAccess = false });
        db.WebCrawlerProfiles.Add(new WebCrawlerProfileRecord
        {
            CrawlerId = WebCrawler,
            StartUrls = "https://intranet.example/",
            AllowedHosts = "intranet.example"
        });
        await db.SaveChangesAsync();
    }

    /// <summary>Creates a file on disk plus its crawl state and returns the real (hashed) document ID.</summary>
    public async Task<string> AddFileAsync(string name, byte[] content, Guid? crawlerId = null, string? root = null)
    {
        Guid crawler = crawlerId ?? AllowedCrawler;
        string path = Path.Combine(root ?? FilesRoot, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, content);
        string documentId = DocumentIdentity.Generate("file", crawler.ToString(), path);

        await using LanternDbContext db = await CreateDbAsync();
        db.CrawledFileStates.Add(new CrawledFileState
        {
            CrawlerId = crawler,
            DocumentId = documentId,
            CanonicalPath = path,
            FileSize = content.Length,
            LastWriteTimeUtc = File.GetLastWriteTimeUtc(path),
            LastSeenScanId = Guid.NewGuid(),
            LastIndexedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
        return documentId;
    }

    public async Task<string> AddWebPageAsync(string url, string syncStatus = "Indexed")
    {
        string documentId = DocumentIdentity.Generate("web", WebCrawler.ToString(), url);
        await using LanternDbContext db = await CreateDbAsync();
        db.CrawledUrlStates.Add(new CrawledUrlState
        {
            CrawlerId = WebCrawler,
            CanonicalUrl = url,
            DocumentId = documentId,
            LastSeenScanId = Guid.NewGuid(),
            SyncStatus = syncStatus,
            LastIndexedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
        return documentId;
    }

    public string PathOf(string name) => Path.Combine(FilesRoot, name);

    /// <summary>Adds ordered passages exactly as <c>StructureAwareChunker</c> identifies them.</summary>
    public IReadOnlyList<SearchChunk> AddChunks(
        string documentId, Guid crawlerId, string extension, int count,
        Func<int, SearchChunk, SearchChunk>? customize = null, string sourceType = "file", string? uri = null)
    {
        List<SearchChunk> chunks = [];
        for (int i = 0; i < count; i++)
        {
            SearchChunk chunk = new()
            {
                Id = ChunkIdentity.Generate(documentId, i),
                DocumentId = documentId,
                SourceId = crawlerId.ToString(),
                SourceType = sourceType,
                Title = "Fixture " + extension,
                FileName = "fixture" + extension,
                Content = $"Passage {i} content.",
                ChunkIndex = i,
                Uri = uri ?? "file:///fixture" + extension,
                Extension = extension,
                ModifiedAt = DateTimeOffset.UtcNow,
                IndexedAt = DateTimeOffset.UtcNow,
            };
            chunk = customize?.Invoke(i, chunk) ?? chunk;
            Store.Add(chunk);
            chunks.Add(chunk);
        }
        return chunks;
    }

    public async Task SetCrawlerAccessAsync(Guid crawlerId, bool allowed)
    {
        await using LanternDbContext db = await CreateDbAsync();
        FileCrawlerProfileRecord profile = await db.FileCrawlerProfiles.SingleAsync(p => p.CrawlerId == crawlerId);
        profile.AllowDocumentAccess = allowed;
        await db.SaveChangesAsync();
    }

    public static string PreviewUrl(string documentId, string? query = null) =>
        $"/documents/{DocumentAccessId.Encode(documentId)}/preview{query}";

    public static string OpenUrl(string documentId) => $"/documents/{DocumentAccessId.Encode(documentId)}/open";

    public async Task<LanternDbContext> CreateDbAsync()
    {
        IDbContextFactory<LanternDbContext> factory = _app.Services.GetRequiredService<IDbContextFactory<LanternDbContext>>();
        return await factory.CreateDbContextAsync();
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.DisposeAsync();
        await _host.DisposeAsync();
        OfflineLanternHost.ClearDatabasePool(_dir);
        try { Directory.Delete(_dir, true); } catch { }
    }
}

public sealed class FakeContentStore : IDocumentContentStore
{
    private readonly ConcurrentDictionary<string, SearchChunk> _chunks = new();
    private int _requests;

    public bool IsAvailable { get; set; } = true;
    public bool Fail { get; set; }
    public bool Timeout { get; set; }
    public TimeSpan Delay { get; set; }
    public int Requests => _requests;

    public void Add(SearchChunk chunk) => _chunks[chunk.Id] = chunk;
    public void Clear() => _chunks.Clear();

    public async Task<SearchChunk?> GetChunkAsync(string chunkId, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _requests);
        if (Delay > TimeSpan.Zero) await Task.Delay(Delay, cancellationToken);
        if (Timeout) throw new TaskCanceledException("Simulated Meilisearch request timeout.");
        if (Fail) throw new HttpRequestException("Simulated Meilisearch outage.");
        return _chunks.TryGetValue(chunkId, out SearchChunk? chunk) ? chunk : null;
    }
}
