using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Lantern.Infrastructure.Search;
using Lantern.Web;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Lantern.IntegrationTests;

[Trait("Category", "Component")]
public sealed class MeilisearchProcessManagerTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("lantern-meili-test-").FullName;
    private readonly TestLifetime _lifetime = new();
    private readonly TestLogger _logger = new();
    private readonly TestMasterKey _key = new();

    [Theory]
    [InlineData(null, "master key file is missing")]
    [InlineData("short", "master key file must contain at least 16 characters")]
    public async Task InvalidConfigurationFailsBeforeLaunch(string? value, string diagnostic)
    {
        _key.Value = value;
        using var manager = Manager("exit");

        var error = await Assert.ThrowsAnyAsync<Exception>(() => manager.StartAsync(default));

        Assert.Contains(diagnostic, error.Message);
        Assert.Equal(1, _key.Reads);
        Assert.DoesNotContain(_logger.Messages, message => message.Contains("child started"));
    }

    [Fact]
    public async Task AKeyAccessorCryptographicFailureIsPermanentAndSanitized()
    {
        _key.Error = new CryptographicException("sensitive provider detail");
        using var manager = Manager("exit");

        var error = await Assert.ThrowsAnyAsync<Exception>(() => manager.StartAsync(default));

        Assert.Contains("master key file could not be read", error.Message);
        Assert.DoesNotContain("sensitive provider detail", error.Message);
        Assert.DoesNotContain(_logger.Messages, message => message.Contains("sensitive provider detail"));
        Assert.Equal(1, _key.Reads);
    }

    [Fact]
    public async Task ATransientExitRetriesAndConcurrentStartupSharesOneChild()
    {
        using var manager = Manager("retry");
        Task startup = manager.StartAsync(default);

        Assert.Same(startup, manager.StartAsync(default));
        await startup.WaitAsync(TimeSpan.FromSeconds(20));

        Assert.True(manager.IsRunning);
        Assert.Equal(2, _key.Reads);
        Assert.Single(_logger.Messages, message => message.Contains("classification transient"));
        await manager.StopAsync(default);
        Assert.False(manager.IsRunning);
    }

    [Fact]
    public async Task HealthRequestTimeoutsRetryWithinEachBoundedStartupAttempt()
    {
        using var manager = Manager("stall");

        var error = await Assert.ThrowsAnyAsync<Exception>(() => manager.StartAsync(default).WaitAsync(TimeSpan.FromSeconds(20)));

        Assert.Contains("health timed out after 5 seconds", error.Message);
        Assert.Equal(2, _key.Reads);
        Assert.Equal(2, _logger.Messages.Count(message => message.Contains("health request timed out")));
        Assert.True(_logger.Messages.Count(message => message.Contains("Health request received")) >= 4);
        Assert.False(manager.IsRunning);
    }

    [Fact]
    public async Task ChildExitInterruptsAnUnresponsiveHealthRequest()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var manager = Manager("exit-on-signal", port: port, maxRetries: 0);
        Task startup = manager.StartAsync(default);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using TcpClient connection = await listener.AcceptTcpClientAsync(deadline.Token);
        await File.WriteAllTextAsync(Path.Combine(_root, "exit-on-signal", "exit"), "", deadline.Token);

        var error = await Assert.ThrowsAnyAsync<Exception>(() => startup.WaitAsync(deadline.Token));

        Assert.Contains("exited with code 1", error.Message);
        Assert.DoesNotContain(_logger.Messages, message => message.Contains("request timed out"));
        Assert.False(manager.IsRunning);
    }

    [Theory]
    [InlineData("stall", "Health request received")]
    [InlineData("exit", "classification transient")]
    public async Task ShutdownCancelsHealthCheckOrRetryDelay(string mode, string waitFor)
    {
        _logger.WaitFor = waitFor;
        using var manager = Manager(mode, retryDelay: 30);
        Task startup = manager.StartAsync(default);
        await _logger.Observed.Task.WaitAsync(TimeSpan.FromSeconds(10));

        _lifetime.StopApplication();
        await startup.WaitAsync(TimeSpan.FromSeconds(5));
        await manager.StopAsync(default);

        Assert.Equal(1, _key.Reads);
        Assert.False(manager.IsRunning);
        Assert.Contains(_logger.Messages, message => message.Contains("startup canceled during shutdown"));
        if (mode == "stall")
            Assert.Null(manager.LastFailure);
    }

    private MeilisearchProcessManager Manager(string mode, int retryDelay = 0, int? port = null, int maxRetries = 1)
    {
        if (port == null)
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            port = ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        string executable = OperatingSystem.IsWindows() ? "MeilisearchStartupFixture.exe" : "MeilisearchStartupFixture";
        return new MeilisearchProcessManager(Options.Create(new MeilisearchProcessOptions
        {
            Managed = true,
            ExecutablePath = Path.Combine(AppContext.BaseDirectory, executable),
            DataDirectory = Path.Combine(_root, mode),
            Port = port.Value,
            StartupTimeoutSeconds = 5,
            MaxRestartAttempts = maxRetries,
            RestartDelaySeconds = retryDelay
        }), _key, _lifetime, _logger);
    }

    public void Dispose()
    {
        _lifetime.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private sealed class TestMasterKey : IMasterKeyAccessor
    {
        public string? Value { get; set; } = new string('k', 32);
        public Exception? Error { get; set; }
        public int Reads { get; private set; }

        public Task<string?> TryReadAsync(CancellationToken cancellationToken)
        {
            Reads++;
            return Error == null ? Task.FromResult(Value) : Task.FromException<string?>(Error);
        }
    }

    private sealed class TestLifetime : IHostApplicationLifetime, IDisposable
    {
        private readonly CancellationTokenSource _stopping = new();
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => _stopping.Token;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() => _stopping.Cancel();
        public void Dispose() => _stopping.Dispose();
    }

    private sealed class TestLogger : ILogger<MeilisearchProcessManager>
    {
        public ConcurrentQueue<string> Messages { get; } = new();
        public TaskCompletionSource Observed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string? WaitFor { get; set; }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            string message = formatter(state, exception);
            Messages.Enqueue(message);
            if (WaitFor is { } expected && message.Contains(expected))
                Observed.TrySetResult();
        }
    }
}
