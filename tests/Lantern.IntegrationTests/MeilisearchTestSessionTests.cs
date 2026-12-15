using System.Net;
using System.Net.Http.Json;
using Meilisearch;
using Xunit.Sdk;

namespace Lantern.IntegrationTests;

[Trait("Category", "Component")]
public sealed class MeilisearchTestSessionTests
{
    [Fact]
    public async Task ConnectionFailureDoesNotSendTeardownRequests()
    {
        ScriptedTransport transport = new(_ => throw new HttpRequestException("connection refused"));
        await using (MeilisearchTestSession session = CreateSession(transport))
        {
            MeilisearchCommunicationError failure = await Assert.ThrowsAsync<MeilisearchCommunicationError>(
                () => session.Client.CreateIndexAsync("unreachable", "id"));
            Assert.Equal("connection refused", failure.InnerException?.Message);
        }

        Assert.Equal(new[] { "POST /indexes" }, transport.Requests);
    }

    [Fact]
    public async Task RejectedCreationDoesNotDeleteExistingIndex()
    {
        ScriptedTransport transport = new(request => request switch
        {
            "POST /indexes" => Accepted(7, "indexCreation", "existing"),
            "GET /tasks/7" => Terminal(7, "indexCreation", "index_already_exists"),
            _ => throw new InvalidOperationException($"Unexpected request: {request}")
        });
        await using (MeilisearchTestSession session = CreateSession(transport))
        {
            TaskInfo creation = await session.Client.CreateIndexAsync("existing", "id");
            XunitException failure = await Assert.ThrowsAnyAsync<XunitException>(() => session.WaitForSuccessAsync(creation));
            Assert.Contains("index_already_exists", failure.Message);
        }

        Assert.Equal(new[] { "POST /indexes", "GET /tasks/7", "GET /tasks/7" }, transport.Requests);
    }

    [Theory]
    [InlineData("index_not_found")]
    [InlineData("internal")]
    public async Task TeardownSuppressesOnlyMissingIndex(string errorCode)
    {
        ScriptedTransport transport = new(request => request switch
        {
            "POST /indexes" => Accepted(7, "indexCreation", "owned"),
            "GET /tasks/7" => Terminal(7, "indexCreation"),
            "DELETE /indexes/owned" => Accepted(8, "indexDeletion", "owned"),
            "GET /tasks/8" => Terminal(8, "indexDeletion", errorCode),
            _ => throw new InvalidOperationException($"Unexpected request: {request}")
        });
        MeilisearchTestSession session = CreateSession(transport);
        TaskInfo creation = await session.Client.CreateIndexAsync("owned", "id");
        await session.WaitForSuccessAsync(creation);

        Exception? failure = await Record.ExceptionAsync(() => session.DisposeAsync().AsTask());
        if (errorCode == "index_not_found")
        {
            Assert.Null(failure);
        }
        else
        {
            AggregateException cleanup = Assert.IsType<AggregateException>(failure);
            Assert.Contains(errorCode, Assert.Single(cleanup.InnerExceptions).ToString());
        }

        Assert.Equal(new[] { "POST /indexes", "GET /tasks/7", "GET /tasks/7", "DELETE /indexes/owned", "GET /tasks/8" },
            transport.Requests);
    }

    [Fact]
    public async Task UnrecoverableCleanupFailsFastForTheNextSessionOnThatEndpoint()
    {
        var settings = new MeilisearchTestSettings(new Uri("http://unrecoverable.test:7700"), "test-key", "test", 5);
        var transport = new ScriptedTransport(_ => throw new HttpRequestException("connection refused during cleanup"));
        var session = new MeilisearchTestSession(settings, transport, reconcilePendingTasks: true);
        session.NewIndexUid("stranded");

        var cleanup = await Assert.ThrowsAsync<AggregateException>(() => session.DisposeAsync().AsTask());
        using var next = new ScriptedTransport(_ => throw new InvalidOperationException("The endpoint is quarantined."));
        var rejected = Assert.Throws<InvalidOperationException>(() => new MeilisearchTestSession(settings, next));
        Assert.Same(cleanup, rejected.InnerException);
        Assert.Empty(next.Requests);
    }

    private static MeilisearchTestSession CreateSession(ScriptedTransport transport) =>
        new(new MeilisearchTestSettings(new Uri("http://localhost:7700"), "test-key", "test", 5), transport);

    private static HttpResponseMessage Accepted(int uid, string type, string indexUid) =>
        new(HttpStatusCode.Accepted)
        {
            Content = JsonContent.Create(new { taskUid = uid, status = "enqueued", type, indexUid })
        };

    private static HttpResponseMessage Terminal(int uid, string type, string? code = null) =>
        new(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new
            {
                uid,
                type,
                status = code == null ? "succeeded" : "failed",
                error = code == null ? null : new { code }
            })
        };

    private sealed class ScriptedTransport(Func<string, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string operation = $"{request.Method} {request.RequestUri!.AbsolutePath}";
            Requests.Add(operation);
            return Task.FromResult(respond(operation));
        }
    }
}
