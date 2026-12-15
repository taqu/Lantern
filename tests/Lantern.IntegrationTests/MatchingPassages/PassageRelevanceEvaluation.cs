using System.Text;
using System.Text.Json;
using Lantern.Core.Search;
using Lantern.Infrastructure.Search;
using Meilisearch;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Lantern.IntegrationTests.MatchingPassages;

/// <summary>
/// Labelled passage-relevance set used to choose the hybrid passage policy (UX-7.3). Grades follow the
/// UX-2 scale: 0 irrelevant, 1 weak, 2 relevant, 3 highly relevant; a passage is relevant at grade ≥ 2.
/// Each document is searched once per query with the document-scoped hybrid search (real model),
/// and candidate policies are applied to the same candidates.
/// </summary>
public static class PassageRelevanceSet
{
    public sealed record Passage(string Doc, string Title, string Text);

    public static readonly Passage[] Passages =
    [
        new("gi", "Global Illumination Notes", "Light Probe placement: place probes densely where indirect lighting changes quickly."),
        new("gi", "Global Illumination Notes", "空間内に配置したサンプル点から間接照明の情報を取得し、動的オブジェクトの位置に応じて補間する。"),
        new("gi", "Global Illumination Notes", "Spherical Harmonics (L2) compress the irradiance stored at each probe."),
        new("gi", "Global Illumination Notes", "Reflection probes capture specular cubemaps for glossy surfaces."),
        new("gi", "Global Illumination Notes", "The build server runs nightly and publishes artifacts to the share."),
        new("gi", "Global Illumination Notes", "最後に 御清聴ありがとうございました"),
        new("sh", "Shader Programming Guide", "SV_Position is the clip-space position output by the vertex shader."),
        new("sh", "Shader Programming Guide", "Use the BRDF lookup texture to approximate split-sum specular."),
        new("sh", "Shader Programming Guide", "LTC (Linearly Transformed Cosines) evaluate area light integrals."),
        new("sh", "Shader Programming Guide", "Team lunch is on Friday."),
        new("sh", "Shader Programming Guide", "動画:"),
        new("sh", "Shader Programming Guide", "テクスチャのミップマップはサンプリング時のエイリアシングを抑える。"),
        new("ja", "レンダリング設計書", "背景以外のオブジェクトには Light Probe を用いる。"),
        new("ja", "レンダリング設計書", "ライトマップは静的オブジェクトの間接光をベイクする。"),
        new("ja", "レンダリング設計書", "影はカスケードシャドウマップで描画する。"),
        new("ja", "レンダリング設計書", "デモ デモ 2"),
        new("ja", "レンダリング設計書", "更新履歴: 誤字を修正"),
    ];

    /// <summary>Graded judgments: query → passage index → grade. Unlisted passages are grade 0.</summary>
    public static readonly Dictionary<string, Dictionary<int, int>> Judgments = new()
    {
        ["Light Probe"] = new() { [0] = 3, [1] = 3, [2] = 2, [3] = 1, [12] = 3, [13] = 1 },
        ["間接照明"] = new() { [0] = 2, [1] = 3, [2] = 2, [13] = 3, [12] = 2 },
        ["BRDF"] = new() { [7] = 3, [8] = 2 },
        ["SV_Position"] = new() { [6] = 3 },
        ["shadow"] = new() { [14] = 3 },
        ["ミップマップ"] = new() { [11] = 3 },
        ["area light"] = new() { [8] = 3, [7] = 1 },
    };
}

[Trait("Category", "ExternalEmbedding")]
[Trait("Category", "Evaluation")]
[Trait("Category", "Embedding")]
[Trait("Category", "HybridIndexing")]
[Collection(nameof(RealEmbeddingTests))]
public sealed class PassageRelevanceEvaluation(Xunit.Abstractions.ITestOutputHelper output) : IAsyncLifetime
{
    private readonly MeilisearchTestSession _session = new();
    private IHost? _host;
    private MeilisearchSearchService _service = null!;
    private HybridSearchOptions _hybrid = null!;
    private static string DocId(string doc) => (doc + new string('0', 64))[..64].Replace('g', 'a').Replace('i', 'b').Replace('s', 'c').Replace('h', 'd').Replace('j', 'e');

    public async Task InitializeAsync()
    {
        string chunkIndex = _session.NewIndexUid("passage-eval");
        _hybrid = new HybridSearchOptions { Enabled = true, EmbedderName = "test-embedder", ChunkIndexName = chunkIndex, SemanticRatio = 0.5, RankingScoreThreshold = 0.6 };
        MeilisearchOptions meili = new() { Url = _session.Settings.Endpoint.AbsoluteUri, IndexName = _session.NewIndexUid("passage-eval-docs"), TaskTimeoutSeconds = _session.Settings.TimeoutSeconds };
        TestMeilisearchClientFactory factory = new(_session.Client);
        _service = new MeilisearchSearchService(factory, meili, NullLogger<MeilisearchSearchService>.Instance, hybridOptions: _hybrid);
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(_session.Settings.TimeoutSeconds * 3));
        _host = EmbeddingTestHost.Create();
        await EmbeddingTestHost.StartAsync(_host, timeout.Token);
        MeilisearchChunkIndexingService indexing = new(factory, Options.Create(meili), Options.Create(_hybrid), NullLogger<MeilisearchChunkIndexingService>.Instance);
        await indexing.EnsureIndexAsync(timeout.Token);
        await new EmbedderConfigurationService(factory, Options.Create(_hybrid), Options.Create(meili), NullLogger<EmbedderConfigurationService>.Instance)
            .ConfigureEmbedderAsync(EmbeddingTestHost.Endpoint.AbsoluteUri, timeout.Token);
        List<SearchChunk> chunks = PassageRelevanceSet.Passages.Select((p, i) => new SearchChunk
        {
            Id = ChunkIdentity.Generate(DocId(p.Doc), i),
            DocumentId = DocId(p.Doc),
            SourceId = "s",
            SourceType = "file",
            Title = p.Title,
            Content = p.Text,
            ChunkIndex = i,
            Uri = "file:///x",
            Extension = ".pptx",
        }).ToList();
        TaskInfo task = await _session.Client.Index(chunkIndex).AddDocumentsAsync(chunks, "id", timeout.Token);
        await _session.WaitForSuccessAsync(task, timeout.Token);
    }

    public async Task DisposeAsync()
    {
        try { if (_host != null) using (_host) await _host.StopAsync(); }
        finally { await _session.DisposeAsync(); }
    }

    private sealed record Scored(int Passage, double Score, bool Lexical, bool Literal, int Grade);

    [Fact]
    public async Task EvaluatePolicies()
    {
        // Candidates per (query, document), exactly as passage retrieval would see them (no threshold).
        List<(string Query, string Doc, List<Scored> Candidates)> runs = [];
        foreach (string query in PassageRelevanceSet.Judgments.Keys)
            foreach (string doc in PassageRelevanceSet.Passages.Select(p => p.Doc).Distinct())
            {
                SearchContext context = new(query, SearchMode.Hybrid, null, _hybrid.EmbedderName, 0.5, 0.6);
                PassageCandidateBatch batch = await _service.SearchDocumentPassagesAsync(context, DocId(doc), 30, null, CancellationToken.None);
                Dictionary<int, int> grades = PassageRelevanceSet.Judgments[query];
                runs.Add((query, doc, batch.Candidates.Select(c => new Scored(c.ChunkIndex, c.RankingScore ?? 0,
                    c.Snippet.Any(s => s.IsHighlighted), MatchingPassageService.HasLiteralMatch(c.Snippet, query), grades.GetValueOrDefault(c.ChunkIndex))).ToList()));
            }

        // Policies applied to identical candidates.
        Dictionary<string, Func<List<Scored>, IEnumerable<Scored>>> policies = new()
        {
            ["absolute 0.60 (inherited)"] = c => c.Where(x => x.Score >= 0.60),
        };
        foreach (double t in new[] { 0.70, 0.75, 0.80, 0.82, 0.84, 0.86 })
            policies[$"absolute {t:F2}"] = c => c.Where(x => x.Score >= t);
        foreach (double w in new[] { 0.05, 0.10, 0.15 })
            policies[$"relative window {w:F2}"] = c => c.Where(x => x.Score >= 0.6 && x.Score >= c.Max(y => y.Score) - w);
        foreach (double s in new[] { 0.80, 0.82, 0.84, 0.86 })
        {
            policies[$"lexical or semantic >= {s:F2}"] = c => c.Where(x => x.Score >= 0.6 && (x.Lexical || x.Score >= s));
            policies[$"literal lexical or semantic >= {s:F2}"] = c => c.Where(x => x.Score >= 0.6 && (x.Literal || x.Score >= s));
        }

        StringBuilder report = new("| Policy | Shown | Relevant shown | Irrelevant shown | Precision | Recall | nDCG@5 |\n|---|---|---|---|---|---|---|\n");
        int relevantTotal = runs.Sum(r => PassageRelevanceSet.Judgments[r.Query].Count(kv => kv.Value >= 2 && PassageRelevanceSet.Passages[kv.Key].Doc == r.Doc));
        foreach ((string name, Func<List<Scored>, IEnumerable<Scored>> policy) in policies)
        {
            int shown = 0, relevant = 0; double ndcg = 0; int ndcgRuns = 0;
            foreach ((string query, string doc, List<Scored> candidates) in runs)
            {
                List<Scored> kept = policy(candidates).OrderByDescending(x => x.Score).ToList();
                shown += kept.Count;
                relevant += kept.Count(x => x.Grade >= 2);
                int[] ideal = PassageRelevanceSet.Judgments[query].Where(kv => PassageRelevanceSet.Passages[kv.Key].Doc == doc).Select(kv => kv.Value).OrderDescending().Take(5).ToArray();
                if (ideal.Length == 0) continue;
                double Dcg(IEnumerable<int> g) => g.Select((v, i) => (Math.Pow(2, v) - 1) / Math.Log2(i + 2)).Sum();
                ndcg += Dcg(kept.Take(5).Select(x => x.Grade)) / Dcg(ideal);
                ndcgRuns++;
            }
            report.Append($"| {name} | {shown} | {relevant} | {shown - relevant} | {(shown == 0 ? 0 : (double)relevant / shown):F2} | {(double)relevant / relevantTotal:F2} | {ndcg / ndcgRuns:F3} |\n");
        }

        StringBuilder detail = new();
        foreach ((string query, string doc, List<Scored> candidates) in runs)
            foreach (Scored c in candidates)
                detail.Append($"{query}\t{doc}\t{c.Score:F4}\t{(c.Literal ? "literal" : c.Lexical ? "typo-lexical" : "semantic")}\tgrade {c.Grade}\t{PassageRelevanceSet.Passages[c.Passage].Text}\n");
        output.WriteLine(report.ToString());
        output.WriteLine(detail.ToString());
        if (Environment.GetEnvironmentVariable("LANTERN_EVAL_OUTPUT") is { Length: > 0 } path)
            await File.WriteAllTextAsync(path, report + "\n" + detail);
    }
}
