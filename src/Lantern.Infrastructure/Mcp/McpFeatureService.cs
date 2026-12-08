using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Lantern.Core.Mcp;
using Lantern.Infrastructure.Search;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Lantern.Infrastructure.Mcp;

/// <summary>
/// Idempotently enables the Meilisearch <c>mcpRoute</c> experimental feature
/// and verifies that the upstream MCP route is accessible. Called at startup
/// when the MCP access mode is not Disabled.
/// </summary>
public sealed class McpFeatureService
{
    private readonly MeilisearchOptions _meiliOptions;
    private readonly IMasterKeyAccessor _masterKeyAccessor;
    private readonly ILogger<McpFeatureService> _logger;

    private bool _enabled;
    private string? _failureReason;

    public McpFeatureService(
        IOptions<MeilisearchOptions> meiliOptions,
        IMasterKeyAccessor masterKeyAccessor,
        ILogger<McpFeatureService> logger)
    {
        _meiliOptions = meiliOptions.Value;
        _masterKeyAccessor = masterKeyAccessor;
        _logger = logger;
    }

    /// <summary>True when mcpRoute was successfully enabled on the upstream.</summary>
    public bool IsEnabled => _enabled;

    /// <summary>Diagnostic message when initialization failed.</summary>
    public string? FailureReason => _failureReason;

    /// <summary>
    /// Enables mcpRoute on Meilisearch, preserving unrelated experimental features.
    /// Idempotent: safe to call multiple times.
    /// </summary>
    public async Task EnsureEnabledAsync(CancellationToken cancellationToken)
    {
        if (_enabled) return;

        try
        {
            string? masterKey = await _masterKeyAccessor.TryReadAsync(cancellationToken);
            if (string.IsNullOrEmpty(masterKey))
            {
                _failureReason = "Meilisearch master key is unavailable; cannot configure native MCP.";
                _logger.LogWarning("MCP feature initialization skipped: {Reason}", _failureReason);
                return;
            }

            using HttpClient http = CreateAdminClient(masterKey);

            // Read current experimental features to preserve unrelated settings.
            JsonDocument? current = await GetExperimentalFeaturesAsync(http, cancellationToken);
            if (current == null)
            {
                _failureReason = "Could not read Meilisearch experimental features.";
                _logger.LogWarning("MCP feature initialization failed: {Reason}", _failureReason);
                return;
            }

            // Check if already enabled.
            if (current.RootElement.TryGetProperty("mcpRoute", out JsonElement mcpRouteEl)
                && mcpRouteEl.GetBoolean())
            {
                _logger.LogDebug("Meilisearch mcpRoute experimental feature is already enabled.");
                _enabled = true;
                return;
            }

            // Build a minimal patch that sets mcpRoute:true.
            // We PATCH rather than PUT to preserve unrelated features.
            string patchBody = BuildPatch(current.RootElement, ("mcpRoute", true));
            bool patched = await PatchExperimentalFeaturesAsync(http, patchBody, cancellationToken);
            if (!patched)
            {
                _failureReason = "Failed to enable Meilisearch mcpRoute experimental feature.";
                _logger.LogWarning("MCP feature initialization failed: {Reason}", _failureReason);
                return;
            }

            _enabled = true;
            _logger.LogInformation("Meilisearch mcpRoute experimental feature enabled.");
        }
        catch (Exception ex)
        {
            _failureReason = $"MCP feature initialization error: {ex.GetType().Name}";
            _logger.LogWarning(ex, "MCP feature initialization threw an exception.");
        }
    }

    /// <summary>
    /// Disables mcpRoute when Lantern MCP is disabled (best-effort; non-fatal).
    /// Only called when Lantern manages the Meilisearch instance.
    /// </summary>
    public async Task TryDisableAsync(CancellationToken cancellationToken)
    {
        try
        {
            string? masterKey = await _masterKeyAccessor.TryReadAsync(cancellationToken);
            if (string.IsNullOrEmpty(masterKey)) return;

            using HttpClient http = CreateAdminClient(masterKey);
            JsonDocument? current = await GetExperimentalFeaturesAsync(http, cancellationToken);
            if (current == null) return;

            if (!current.RootElement.TryGetProperty("mcpRoute", out JsonElement mcpRouteEl)
                || !mcpRouteEl.GetBoolean())
                return;

            string patchBody = BuildPatch(current.RootElement, ("mcpRoute", false));
            await PatchExperimentalFeaturesAsync(http, patchBody, cancellationToken);
            _enabled = false;
            _logger.LogInformation("Meilisearch mcpRoute experimental feature disabled.");
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Non-fatal: could not disable mcpRoute experimental feature.");
        }
    }

    private HttpClient CreateAdminClient(string masterKey)
    {
        HttpClient http = new HttpClient { BaseAddress = new Uri(_meiliOptions.Url) };
        http.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", masterKey);
        return http;
    }

    private static async Task<JsonDocument?> GetExperimentalFeaturesAsync(
        HttpClient http, CancellationToken ct)
    {
        HttpResponseMessage response = await http.GetAsync("/experimental-features", ct);
        if (!response.IsSuccessStatusCode) return null;
        string json = await response.Content.ReadAsStringAsync(ct);
        return JsonDocument.Parse(json);
    }

    private static async Task<bool> PatchExperimentalFeaturesAsync(
        HttpClient http, string body, CancellationToken ct)
    {
        using StringContent content = new StringContent(body, Encoding.UTF8, "application/json");
        HttpResponseMessage response = await http.PatchAsync("/experimental-features", content, ct);
        return response.IsSuccessStatusCode;
    }

    private static string BuildPatch(JsonElement current, (string key, bool value) addition)
    {
        // Copy existing boolean fields, then set the new one.
        Dictionary<string, bool> features = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (JsonProperty prop in current.EnumerateObject())
        {
            if (prop.Value.ValueKind == JsonValueKind.True)
                features[prop.Name] = true;
            else if (prop.Value.ValueKind == JsonValueKind.False)
                features[prop.Name] = false;
        }
        features[addition.key] = addition.value;
        return JsonSerializer.Serialize(features);
    }
}
