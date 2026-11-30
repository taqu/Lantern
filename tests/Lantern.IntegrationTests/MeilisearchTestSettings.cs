using System.Text.Json;
using Meilisearch;

namespace Lantern.IntegrationTests;

internal static class MeilisearchTestSettings
{
    public static string Host => Environment.GetEnvironmentVariable("MEILI_HOST") ?? "http://127.0.0.1:7700";

    public static string RequireMasterKey() => Require("MEILI_MASTER_KEY", "the isolated Meilisearch instance");

    public static string Require(string variable, string prerequisite)
    {
        string? value = Environment.GetEnvironmentVariable(variable);
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException($"Set {variable} for {prerequisite} before running this suite.");
        return value;
    }

    public static async Task WaitForSuccessAsync(this MeilisearchClient client, TaskInfo task)
    {
        TaskResource result = await client.WaitForTaskAsync(task.TaskUid, timeoutMs: 60_000);
        Assert.True(result.Status == TaskInfoStatus.Succeeded,
            $"Meilisearch task {task.TaskUid} ended in {result.Status}: {JsonSerializer.Serialize(result.Error)}");
    }

    public static async Task DeleteTestIndexAsync(this MeilisearchClient client, string uid)
    {
        try
        {
            await client.GetIndexAsync(uid);
        }
        catch (MeilisearchApiError ex) when (ex.Code == "index_not_found")
        {
            return;
        }
        await client.WaitForSuccessAsync(await client.DeleteIndexAsync(uid));
    }
}
