namespace Lantern.IntegrationTests;

internal sealed record MeilisearchTestSettings(Uri Endpoint, string ApiKey, string IndexPrefix, int TimeoutSeconds)
{
    public static MeilisearchTestSettings Load()
    {
        string url = Require("LANTERN_TEST_MEILI_URL", "the isolated Meilisearch instance");
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? endpoint) || endpoint.Scheme is not ("http" or "https"))
            throw new InvalidOperationException("LANTERN_TEST_MEILI_URL must be an absolute HTTP or HTTPS URL.");

        string apiKey = Require("LANTERN_TEST_MEILI_API_KEY", "the isolated Meilisearch instance");
        string prefix = Environment.GetEnvironmentVariable("LANTERN_TEST_MEILI_INDEX_PREFIX") ?? "lantern-test";
        if (prefix.Length == 0 || !prefix.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new InvalidOperationException("LANTERN_TEST_MEILI_INDEX_PREFIX must contain only ASCII letters, digits, hyphens, and underscores.");

        string? timeout = Environment.GetEnvironmentVariable("LANTERN_TEST_MEILI_TIMEOUT_SECONDS");
        int seconds = 60;
        if (timeout != null && (!int.TryParse(timeout, out seconds) || seconds is < 1 or > 3600))
            throw new InvalidOperationException("LANTERN_TEST_MEILI_TIMEOUT_SECONDS must be between 1 and 3600.");

        return new(endpoint, apiKey, prefix, seconds);
    }

    public static string Require(string variable, string prerequisite)
    {
        string? value = Environment.GetEnvironmentVariable(variable);
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException($"Set {variable} for {prerequisite} before running this suite.");
        return value;
    }
}
