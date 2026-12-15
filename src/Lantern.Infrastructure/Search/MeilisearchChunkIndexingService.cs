using System.Net.Http.Json;
using System.Text.Json;
using Lantern.Core.Search;
using Meilisearch;
using Meilisearch.QueryParameters;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Lantern.Infrastructure.Search;

public sealed class MeilisearchChunkIndexingService : IChunkIndexingService
{
    private readonly IMeilisearchClientFactory _clientFactory;
    private MeilisearchClient _client = null!;
    private readonly MeilisearchOptions _documentOptions;
    private readonly HybridSearchOptions _hybridOptions;
    private readonly ILogger<MeilisearchChunkIndexingService> _logger;
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private bool _initialized;
    private readonly HybridSearchReadiness? _readiness;

    public MeilisearchChunkIndexingService(
        IMeilisearchClientFactory clientFactory,
        IOptions<MeilisearchOptions> documentOptions,
        IOptions<HybridSearchOptions> hybridOptions,
        ILogger<MeilisearchChunkIndexingService> logger, HybridSearchReadiness? readiness = null)
    {
        _clientFactory = clientFactory;
        _documentOptions = documentOptions.Value;
        _hybridOptions = hybridOptions.Value;
        _logger = logger;
        _readiness = readiness;
    }

    public async Task EnsureIndexAsync(CancellationToken cancellationToken = default)
    {
        if (!_hybridOptions.Enabled) return;
        await _initLock.WaitAsync(cancellationToken);
        try
        {
            if (_initialized) return;
            await ConfigureAsync(cancellationToken);
            _initialized = true;
        }
        finally
        {
            _initLock.Release();
        }
    }

    private async Task EnsureCompatiblePrimaryKeyAsync(Meilisearch.Index index, string name, CancellationToken ct)
    {
        if (index.PrimaryKey == "id") return;
        if (!string.IsNullOrEmpty(index.PrimaryKey))
            throw new InvalidOperationException($"Chunk index '{name}' exists with incompatible primary key '{index.PrimaryKey}'.");

        // Primary key is unset in the metadata DTO. Re-fetch current metadata to confirm
        // the index still exists and get its latest state before attempting any writes.
        Meilisearch.Index current;
        try
        {
            current = await _client.GetIndexAsync(name, ct);
        }
        catch (MeilisearchApiError ex) when (ex.Code is "missing_authorization_header" or "invalid_api_key")
        {
            throw new MeilisearchAuthenticationException(ex);
        }
        catch (MeilisearchApiError ex) when (ex.Code == "index_not_found")
        {
            throw new InvalidOperationException(
                $"Chunk index '{name}' disappeared between creation and primary-key assignment. " +
                $"Meilisearch error code: {ex.Code}", ex);
        }

        if (current.PrimaryKey == "id") return;
        if (!string.IsNullOrEmpty(current.PrimaryKey))
            throw new InvalidOperationException(
                $"Chunk index '{name}' primary key was concurrently set to '{current.PrimaryKey}'; expected 'id'.");

        // Index exists with no primary key set. Check whether it is safe to assign one.
        // Use _client.Index() for a live SDK-managed reference, not the deserialized DTO.
        IndexStats stats;
        try
        {
            stats = await _client.Index(name).GetStatsAsync();
        }
        catch (MeilisearchApiError ex) when (ex.Code is "missing_authorization_header" or "invalid_api_key")
        {
            throw new MeilisearchAuthenticationException(ex);
        }
        catch (MeilisearchApiError ex) when (ex.Code == "index_not_found")
        {
            throw new InvalidOperationException(
                $"Chunk index '{name}' was confirmed to exist but returned index_not_found when fetching stats. " +
                $"Unexpected Meilisearch state. Code: {ex.Code}", ex);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new InvalidOperationException(
                $"Chunk index '{name}' has no primary key set but fetching its statistics failed. " +
                "Cannot safely assign primary key 'id' without knowing whether the index contains documents. " +
                $"Underlying error ({ex.GetType().Name}): {ex.Message}", ex);
        }

        if (stats.NumberOfDocuments > 0)
            throw new InvalidOperationException(
                $"Chunk index '{name}' has an unset primary key and contains {stats.NumberOfDocuments} document(s). " +
                "Cannot safely assign primary key 'id'. Set the primary key manually in Meilisearch before crawling.");

        TaskInfo setPkTask = await _client.UpdateIndexAsync(name, "id", ct);
        TaskResource setPkResult = await WaitForTaskRawAsync(setPkTask.TaskUid, ct);
        if (setPkResult.Status != TaskInfoStatus.Succeeded)
            throw new InvalidOperationException(
                $"Chunk index '{name}': failed to set primary key: task {setPkTask.TaskUid} {setPkResult.Status}; {System.Text.Json.JsonSerializer.Serialize(setPkResult.Error)}");
        _logger.LogInformation("Assigned primary key 'id' on chunk index '{Name}' that had no primary key set", name);
    }

    internal static readonly string[] SearchableAttributes = ["title", "fileName", "sectionTitle", "content"];
    private static readonly HashSet<string> _desiredFilterableAttributeNames = new(StringComparer.Ordinal) { "documentId", "sourceId", "sourceType", "extension", "categoryIds" };

    private async Task<bool> IsSettingsAlreadyAppliedAsync(Meilisearch.Index index, string indexName, CancellationToken ct)
    {
        try
        {
            Settings current = await index.GetSettingsAsync(ct);
            if (!SearchableAttributes.SequenceEqual(current.SearchableAttributes ?? [], StringComparer.Ordinal))
                return false;
            HashSet<string> currentFilterable = new(
                (current.FilterableAttributes ?? []).Select(f => f.Attribute ?? ""),
                StringComparer.Ordinal);
            if (!currentFilterable.SetEquals(_desiredFilterableAttributeNames))
                return false;
            string[] displayed = (current.DisplayedAttributes ?? []).ToArray();
            if (displayed.Length != 1 || displayed[0] != "*")
                return false;
            return true;
        }
        catch (MeilisearchApiError ex) when (ex.Code is "missing_authorization_header" or "invalid_api_key")
        {
            throw new MeilisearchAuthenticationException(ex);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Could not read current settings on chunk index '{IndexName}'; will re-apply", indexName);
            return false;
        }
    }

    private async Task ConfigureAsync(CancellationToken cancellationToken)
    {
        if (null == _client)
        {
            _client = _clientFactory.GetIndexingClient();
        }
        string indexName = _hybridOptions.ChunkIndexName;
        _logger.LogInformation("Configuring chunk index '{IndexName}'", indexName);

        Meilisearch.Index index = await EnsureIndexCreatedAsync(indexName, cancellationToken);
        await EnsureCompatiblePrimaryKeyAsync(index, indexName, cancellationToken);

        if (await IsSettingsAlreadyAppliedAsync(index, indexName, cancellationToken))
        {
            _logger.LogInformation("Chunk index '{IndexName}' settings are already up to date; skipping UpdateSettingsAsync", indexName);
        }
        else
        {
            TaskInfo settingsTask = await index.UpdateSettingsAsync(new Settings
            {
                SearchableAttributes = SearchableAttributes,
                FilterableAttributes = ["documentId", "sourceId", "sourceType", "extension", "categoryIds"],
                DisplayedAttributes = ["*"]
            });
            await WaitAsync(settingsTask.TaskUid, cancellationToken);
            _logger.LogInformation("Chunk index '{IndexName}' settings updated (task {TaskUid})", indexName, settingsTask.TaskUid);
        }
    }

    private async Task<Meilisearch.Index> EnsureIndexCreatedAsync(string indexName, CancellationToken cancellationToken)
    {
        try
        {
            return await _client.GetIndexAsync(indexName, cancellationToken);
        }
        catch (MeilisearchApiError ex) when (ex.Code is "missing_authorization_header" or "invalid_api_key")
        {
            throw new MeilisearchAuthenticationException(ex);
        }
        catch (MeilisearchApiError ex) when (ex.Code == "index_not_found")
        {
            _ = ex;
        }

        TaskInfo createTask = await _client.CreateIndexAsync(indexName, "id");
        TaskResource createResult = await WaitForTaskRawAsync(createTask.TaskUid, cancellationToken);

        if (createResult.Status == TaskInfoStatus.Succeeded)
        {
            Meilisearch.Index created = await _client.GetIndexAsync(indexName, cancellationToken);
            if (string.IsNullOrEmpty(created.PrimaryKey))
                _logger.LogWarning(
                    "Chunk index '{IndexName}' was created with primaryKey='id' but GetIndexAsync returned null PrimaryKey. " +
                    "EnsureCompatiblePrimaryKeyAsync will attempt to recover.", indexName);
            return created;
        }

        if (createResult.Error != null && createResult.Error.TryGetValue("code", out string? code) && code == "index_already_exists")
        {
            _logger.LogInformation("Chunk index '{IndexName}' was already created concurrently; verifying compatibility", indexName);
            Meilisearch.Index existing;
            try
            {
                existing = await _client.GetIndexAsync(indexName, cancellationToken);
            }
            catch (MeilisearchApiError ex) when (ex.Code is "missing_authorization_header" or "invalid_api_key")
            {
                throw new MeilisearchAuthenticationException(ex);
            }
            await EnsureCompatiblePrimaryKeyAsync(existing, indexName, cancellationToken);
            return existing;
        }

        throw new InvalidOperationException(
            $"Meilisearch create chunk index task {createTask.TaskUid}: {createResult.Status}; {System.Text.Json.JsonSerializer.Serialize(createResult.Error)}");
    }

    private async Task<TaskResource> WaitForTaskRawAsync(int taskUid, CancellationToken cancellationToken)
    {
        using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(_documentOptions.TaskTimeoutSeconds));
        try
        {
            return await _client.WaitForTaskAsync(taskUid,
                timeoutMs: _documentOptions.TaskTimeoutSeconds * 1000d,
                intervalMs: 100, cancellationToken: cts.Token);
        }
        catch (MeilisearchApiError ex) when (ex.Code is "missing_authorization_header" or "invalid_api_key")
        {
            throw new MeilisearchAuthenticationException(ex);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Meilisearch chunk create task {taskUid} did not finish within {_documentOptions.TaskTimeoutSeconds}s.", ex);
        }
    }

    public async Task UpsertChunksAsync(IEnumerable<SearchChunk> chunks, CancellationToken cancellationToken = default)
    {
        if (!_hybridOptions.Enabled) return;
        await SubmitChunkUpsertAsync(EligibleChunks(chunks), uid => WaitAsync(uid, cancellationToken), cancellationToken);
    }

    // Submits the chunk upsert task and returns its UID (or null when disabled/empty).
    // Meilisearch generates embeddings inside this task via REST calls to the embedding server;
    // it can take many minutes for large batches and can fail if the embedder URL is misconfigured.
    private async Task<int?> SubmitChunkUpsertAsync(IReadOnlyList<SearchChunk> batch, Func<int, Task> observePartialUpsert,
        CancellationToken cancellationToken)
    {
        if (!_hybridOptions.Enabled) return null;
        if (_readiness?.IsIndexingConfigured == false)
            throw new InvalidOperationException("Hybrid indexing is waiting for REST embedder configuration");
        await EnsureIndexAsync(cancellationToken);
        Meilisearch.Index index = _client.Index(_hybridOptions.ChunkIndexName);
        if (batch.Count == 0) return null;

        try
        {
            int? previousUid = null;
            var payloads = DocumentBatcher.Split(batch, _documentOptions.MaxDocumentsPerBatch,
                _documentOptions.MaxPayloadBytesPerBatch).ToList();
            for (int i = 0; i < payloads.Count; i++)
            {
                IReadOnlyList<SearchChunk> payload = payloads[i];
                long started = System.Diagnostics.Stopwatch.GetTimestamp();
                TaskInfo task = await index.AddDocumentsAsync(payload, primaryKey: "id", cancellationToken: cancellationToken);
                previousUid = task.TaskUid;
                _logger.LogDebug("Submitted passage upsert task {TaskUid} with batch size {BatchSize} in {SubmissionMs} ms",
                    task.TaskUid, payload.Count, System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                if (i < payloads.Count - 1)
                    await observePartialUpsert(task.TaskUid);
            }
            return previousUid;
        }
        catch (MeilisearchApiError ex) when (ex.Code is "missing_authorization_header" or "invalid_api_key")
        {
            throw new MeilisearchAuthenticationException(ex);
        }
    }

    public Task DeleteChunksByDocumentAsync(string documentId, CancellationToken cancellationToken = default) =>
        DeleteChunksByDocumentAsync(documentId, _ => Task.CompletedTask, cancellationToken);

    public async Task DeleteChunksByDocumentAsync(string documentId, Func<int, Task> observe, CancellationToken cancellationToken)
    {
        if (!_hybridOptions.Enabled) return;
        await EnsureIndexAsync(cancellationToken);
        Meilisearch.Index index = _client.Index(_hybridOptions.ChunkIndexName);
        DeleteDocumentsQuery query = new Meilisearch.QueryParameters.DeleteDocumentsQuery { Filter = $"documentId = \"{documentId}\"" };
        TaskInfo task = await index.DeleteDocumentsAsync(query, cancellationToken);
        _logger.LogDebug("Submitted chunk delete task {TaskUid} for document {DocumentId}", task.TaskUid, documentId);
        await observe(task.TaskUid);
    }

    public Task<int?> ReplaceDocumentChunksAsync(string documentId, IEnumerable<SearchChunk> newChunks, CancellationToken cancellationToken = default) =>
        ReplaceDocumentChunksAsync(documentId, newChunks, uid => WaitAsync(uid, cancellationToken), cancellationToken);

    public Task<int?> ReplaceDocumentChunksAsync(string documentId, IEnumerable<SearchChunk> newChunks,
        Func<int, Task> observeRemoval, CancellationToken cancellationToken) =>
        ReplaceDocumentChunksAsync(documentId, newChunks, observeRemoval, uid => WaitAsync(uid, cancellationToken), cancellationToken);

    public async Task<int?> ReplaceDocumentChunksAsync(string documentId, IEnumerable<SearchChunk> newChunks,
        Func<int, Task> observeRemoval, Func<int, Task> observePartialUpsert, CancellationToken cancellationToken) =>
        await ReplaceAsync(documentId, newChunks, observeRemoval, observePartialUpsert, repairVectors: false, cancellationToken);

    public bool CanVerifyCrawlChunks => _hybridOptions.Enabled && _clientFactory.GetIndexingHttpClient() is not null;

    public Task<int?> ReplaceCrawlChunksAsync(string documentId, IReadOnlyList<SearchChunk> chunks,
        Func<int, Task> observeRemoval, Func<int, Task> observePartialUpsert, CancellationToken cancellationToken) =>
        ReplaceAsync(documentId, chunks, observeRemoval, observePartialUpsert, CanVerifyCrawlChunks, cancellationToken);

    private async Task<int?> ReplaceAsync(string documentId, IEnumerable<SearchChunk> newChunks,
        Func<int, Task> observeRemoval, Func<int, Task> observePartialUpsert, bool repairVectors, CancellationToken cancellationToken)
    {
        if (!_hybridOptions.Enabled) return null;
        if (_readiness?.IsIndexingConfigured == false)
            throw new InvalidOperationException("Hybrid indexing is waiting for REST embedder configuration");
        await EnsureIndexAsync(cancellationToken);
        List<SearchChunk> chunkList = EligibleChunks(newChunks);

        // Upsert retained passages in place and delete only IDs absent from the eligible replacement.
        // Meilisearch re-renders the embedder document template on upsert and only calls the
        // embedder when the rendered text changed (verified against Meilisearch 1.57.0), so
        // passages whose title, section title and content are unchanged keep their vectors —
        // including metadata-only changes such as source locations. Deleting first, as earlier
        // releases did, discarded every vector of the document and re-embedded all of it.
        // Confirm stale removals independently. The subsequent upsert can succeed even if a
        // removal failed, and a replacement with no passages has no upsert to wait for.
        HashSet<string> keep = chunkList.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        List<string> stale;
        if (repairVectors)
        {
            var stored = await ReadCrawlChunksAsync(documentId, cancellationToken);
            // Replacing an identical template can retain an explicitly empty vector.
            // Remove only the obsolete passages and those whose vectors need repair.
            stale = stored.Where(c => !keep.Contains(c.Key) || !c.Value.ValidVector).Select(c => c.Key).ToList();
        }
        else
        {
            var existingIds = await GetChunkIdsAsync(documentId, cancellationToken);
            stale = existingIds.Where(id => !keep.Contains(id)).ToList();
        }
        Meilisearch.Index index = _client.Index(_hybridOptions.ChunkIndexName);
        foreach (string[] batch in stale.Chunk(1000))
        {
            TaskInfo task = await index.DeleteDocumentsAsync(batch, cancellationToken);
            _logger.LogDebug("Submitted stale chunk delete task {TaskUid} ({Count} chunks) for document {DocumentId}", task.TaskUid, batch.Length, documentId);
            await observeRemoval(task.TaskUid);
        }
        return await SubmitChunkUpsertAsync(chunkList, observePartialUpsert, cancellationToken);
    }

    public async Task<bool> VerifyCrawlChunksAsync(string documentId, IReadOnlyList<SearchChunk> chunks, CancellationToken cancellationToken)
    {
        if (!CanVerifyCrawlChunks) return true;
        var expected = EligibleChunks(chunks);
        var stored = await ReadCrawlChunksAsync(documentId, cancellationToken);
        int confirmed = 0, vectors = 0, matching = 0;
        foreach (SearchChunk chunk in expected)
        {
            if (!stored.TryGetValue(chunk.Id, out var found)) continue;
            confirmed++;
            if (found.ValidVector) vectors++;
            if (found.Title == chunk.Title && found.SectionTitle == chunk.SectionTitle && found.Content == chunk.Content)
                matching++;
        }
        bool ready = confirmed == expected.Count && matching == expected.Count && vectors == expected.Count && stored.Count == expected.Count;
        _logger.LogDebug("Document {DocumentId} chunk readiness {Ready}. Expected {ExpectedChunks} chunks and {ExpectedEmbeddings} embeddings for {Embedder}; found {IndexedChunks} chunks, {MatchingChunks} with matching content, {ValidEmbeddings} valid embeddings and {StaleChunks} obsolete chunks",
            documentId, ready, expected.Count, expected.Count, _hybridOptions.EmbedderName, confirmed, matching, vectors, stored.Count - confirmed);
        return ready;
    }

    private async Task<Dictionary<string, StoredCrawlChunk>> ReadCrawlChunksAsync(string documentId, CancellationToken ct)
    {
        HttpClient http = _clientFactory.GetIndexingHttpClient()!;
        string index = Uri.EscapeDataString(_hybridOptions.ChunkIndexName);
        string filter = Uri.EscapeDataString($"documentId = {JsonSerializer.Serialize(documentId)}");
        const int pageSize = 100;
        var stored = new Dictionary<string, StoredCrawlChunk>(StringComparer.Ordinal);
        for (int offset = 0; ; offset += pageSize)
        {
            using HttpResponseMessage response = await http.GetAsync(
                $"indexes/{index}/documents?filter={filter}&limit={pageSize}&offset={offset}&fields=id,title,sectionTitle,content&retrieveVectors=true", ct);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return stored;
            response.EnsureSuccessStatusCode();
            JsonElement page = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            JsonElement results = page.GetProperty("results");
            foreach (JsonElement chunk in results.EnumerateArray())
            {
                string id = chunk.GetProperty("id").GetString()!;
                stored[id] = new StoredCrawlChunk(ReadText(chunk, "title"), ReadText(chunk, "sectionTitle"),
                    ReadText(chunk, "content"), HasValidVector(chunk, _hybridOptions.EmbedderName));
            }
            if (results.GetArrayLength() < pageSize) return stored;
        }
    }

    private static string? ReadText(JsonElement chunk, string field) =>
        chunk.TryGetProperty(field, out JsonElement value) ? value.GetString() : null;

    internal static bool HasValidVector(JsonElement chunk, string embedder) =>
        chunk.TryGetProperty("_vectors", out var vectors) && vectors.ValueKind == JsonValueKind.Object &&
        vectors.TryGetProperty(embedder, out var vector) && vector.ValueKind == JsonValueKind.Object &&
        vector.TryGetProperty("embeddings", out var embeddings) && embeddings.ValueKind == JsonValueKind.Array &&
        embeddings.GetArrayLength() == 1 && embeddings[0].ValueKind == JsonValueKind.Array &&
        embeddings[0].GetArrayLength() == EmbedderConfigurationService.EmbedderDimensions &&
        embeddings[0].EnumerateArray().All(value => value.ValueKind == JsonValueKind.Number &&
            value.TryGetSingle(out float component) && float.IsFinite(component));

    private sealed record StoredCrawlChunk(string? Title, string? SectionTitle, string? Content, bool ValidVector);

    private List<SearchChunk> EligibleChunks(IEnumerable<SearchChunk> chunks)
    {
        int minimum = _hybridOptions.MinChunkContentCharacters;
        List<SearchChunk> eligible = [];
        int omitted = 0;
        foreach (SearchChunk chunk in chunks)
        {
            if (minimum > 0 && CountNonWhitespace(chunk.Content) < minimum)
                omitted++;
            else
                eligible.Add(chunk);
        }
        if (omitted > 0)
            _logger.LogDebug("Excluded {ChunkCount} passages below the {Minimum} non-whitespace character limit",
                omitted, minimum);
        return eligible;
    }

    // Lists the IDs of the chunks currently indexed for a document (paged, IDs only).
    private async Task<IReadOnlyList<string>> GetChunkIdsAsync(string documentId, CancellationToken cancellationToken)
    {
        Meilisearch.Index index = _client.Index(_hybridOptions.ChunkIndexName);
        List<string> ids = [];
        const int pageSize = 1000;
        for (int offset = 0; ; offset += pageSize)
        {
            Meilisearch.QueryParameters.DocumentsQuery query = new()
            {
                Filter = $"documentId = \"{documentId}\"",
                Fields = ["id"],
                Limit = pageSize,
                Offset = offset,
            };
            ResourceResults<IEnumerable<ChunkIdOnly>> page;
            try
            {
                page = await index.GetDocumentsAsync<ChunkIdOnly>(query, cancellationToken);
            }
            catch (MeilisearchApiError ex) when (ex.Code == "index_not_found")
            {
                return ids;
            }
            List<ChunkIdOnly> results = page.Results?.ToList() ?? [];
            ids.AddRange(results.Select(r => r.Id).Where(id => !string.IsNullOrEmpty(id))!);
            if (results.Count < pageSize) return ids;
        }
    }

    private sealed class ChunkIdOnly
    {
        [System.Text.Json.Serialization.JsonPropertyName("id")] public string? Id { get; set; }
    }

    public async Task DeleteChunkAsync(string chunkId, CancellationToken cancellationToken = default)
    {
        if (!_hybridOptions.Enabled) return;
        await EnsureIndexAsync(cancellationToken);
        Meilisearch.Index index = _client.Index(_hybridOptions.ChunkIndexName);
        TaskInfo task = await index.DeleteOneDocumentAsync(chunkId);
        _logger.LogDebug("Submitted chunk delete task {TaskUid} for chunk {ChunkId}", task.TaskUid, chunkId);
    }

    private static int CountNonWhitespace(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        int count = 0;
        foreach (char c in text)
            if (!char.IsWhiteSpace(c)) count++;
        return count;
    }

    private async Task WaitAsync(int taskUid, CancellationToken cancellationToken)
    {
        using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(_documentOptions.TaskTimeoutSeconds));
        TaskResource result;
        try
        {
            result = await _client.WaitForTaskAsync(taskUid,
                timeoutMs: _documentOptions.TaskTimeoutSeconds * 1000d,
                intervalMs: 100, cancellationToken: cts.Token);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Meilisearch task {taskUid} timed out after {_documentOptions.TaskTimeoutSeconds}s.", ex);
        }
        if (result.Status != TaskInfoStatus.Succeeded)
            throw new InvalidOperationException($"Meilisearch task {taskUid}: {result.Status}; {System.Text.Json.JsonSerializer.Serialize(result.Error)}");
    }
}
