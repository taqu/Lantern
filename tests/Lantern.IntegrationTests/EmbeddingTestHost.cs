using Lantern.Embedding;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Lantern.IntegrationTests;

[CollectionDefinition(nameof(RealEmbeddingTests), DisableParallelization = true)]
public sealed class RealEmbeddingTests;

internal static class EmbeddingTestHost
{
    public static readonly Uri Endpoint = new("http://127.0.0.1:17703/embed");

    public static IHost Create()
    {
        string path = MeilisearchTestSettings.Require("MODEL_PATH", "the Granite GGUF model");
        Assert.True(File.Exists(path), $"Missing GGUF: {path}");
        HostApplicationBuilder builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Logging.AddSimpleConsole();
        builder.Services.AddLanternEmbedding(new ConfigurationBuilder().Build());
        builder.Services.Configure<EmbeddingOptions>(options =>
        {
            options.ModelPath = path;
            options.ListenAddress = Endpoint.Host;
            options.Port = Endpoint.Port;
        });
        return builder.Build();
    }

    public static async Task<EmbeddingServiceStatus> StartAsync(IHost host, CancellationToken cancellationToken)
    {
        await host.StartAsync(cancellationToken);
        EmbeddingServiceStatus state = host.Services.GetRequiredService<EmbeddingServiceStatus>();
        while (state.Status is ModelStatus.Loading or ModelStatus.NotLoaded)
            await Task.Delay(100, cancellationToken);
        Assert.True(state.IsReady, state.Message);
        await state.Listening.WaitAsync(cancellationToken);
        return state;
    }
}
