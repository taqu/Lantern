using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Text.RegularExpressions;
using Lantern.Infrastructure.Search;
using Microsoft.Extensions.Options;

namespace Lantern.Web;

/// <summary>Starts and supervises the bundled Meilisearch process.</summary>
public sealed partial class MeilisearchProcessManager(
    IOptions<MeilisearchProcessOptions> options,
    IMasterKeyAccessor masterKeyAccessor,
    ILogger<MeilisearchProcessManager> logger) : IHostedService, IDisposable
{
    private readonly MeilisearchProcessOptions _options = options.Value;
    private readonly CancellationTokenSource _stop = new();
    private volatile Process? _process;
    private Task _monitor = Task.CompletedTask;
    private volatile string? _failure;
    private volatile string _health = "not checked";
    private int _disposed;

    public bool IsRunning
    {
        get
        {
            try { return _process is { HasExited: false }; }
            catch (InvalidOperationException) { return false; }
        }
    }

    public string? LastFailure => _failure;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!_options.Managed)
            return;

        using var startup = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stop.Token);
        var process = await StartAttemptAsync(0, startup.Token);
        if (process == null && _options.FailOnStartupError)
            throw new InvalidOperationException(_failure);

        if (process != null)
            _monitor = MonitorAsync(process, _stop.Token);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _stop.CancelAsync();
        await _monitor.WaitAsync(cancellationToken);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        _stop.Cancel();
        try { _monitor.GetAwaiter().GetResult(); }
        finally { _stop.Dispose(); }
    }

    private async Task<RunningProcess?> StartAttemptAsync(int attempt, CancellationToken ct)
    {
        var elapsed = Stopwatch.StartNew();
        _health = "not checked";
        Process? process = null;
        Task output = Task.CompletedTask;
        var diagnostics = new ChildDiagnostics();
        bool ready = false;
        try
        {
            string executable = Path.GetFullPath(_options.ExecutablePath, AppContext.BaseDirectory);
            string workingDirectory = Path.GetDirectoryName(executable)!;
            string dataDirectory = string.IsNullOrWhiteSpace(_options.DataDirectory)
                ? "" : Path.GetFullPath(_options.DataDirectory, AppContext.BaseDirectory);
            string address = new IPEndPoint(IPAddress.Parse(_options.BindAddress), _options.Port).ToString();
            string? networks = _options.AllowedIpNetworks;
            if (!string.IsNullOrEmpty(networks) &&
                networks.Split(',', StringSplitOptions.TrimEntries).Any(network => !IPNetwork.TryParse(network, out _)))
                throw new StartupFailure("MeilisearchProcess:AllowedIpNetworks must contain comma-separated CIDR networks.");
            var startInfo = new ProcessStartInfo
            {
                FileName = executable,
                WorkingDirectory = workingDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (string argument in new[] { "--db-path", dataDirectory, "--http-addr", address, "--env", "production", "--no-analytics" })
                startInfo.ArgumentList.Add(argument);
            if (!string.IsNullOrEmpty(networks))
            {
                startInfo.ArgumentList.Add("--experimental-allowed-ip-networks");
                startInfo.ArgumentList.Add(networks);
            }
            logger.LogInformation("Starting Meilisearch attempt {Attempt}/{Max}. Executable: {Executable}. Working directory: {WorkingDirectory}. Database: {Database}. Listen: {Address}. Arguments: {Arguments}",
                attempt, _options.MaxRestartAttempts, executable, workingDirectory, dataDirectory, address,
                string.Join(" ", startInfo.ArgumentList.Select(argument => System.Text.Json.JsonSerializer.Serialize(argument))));

            if (!File.Exists(executable))
                throw new StartupFailure("Meilisearch executable is missing. Check the release package and ExecutablePath.");
            if (dataDirectory.Length == 0)
                throw new StartupFailure("Configure MeilisearchProcess:DataDirectory for the managed database.");
            string? masterKey = await masterKeyAccessor.TryReadAsync(ct);
            if (string.IsNullOrWhiteSpace(masterKey) || masterKey.Length < 16)
                throw new StartupFailure("The Meilisearch master key file must be readable and contain at least 16 characters.");
            Directory.CreateDirectory(dataDirectory);

            // Pass the key only through the child process environment.
            startInfo.Environment["MEILI_MASTER_KEY"] = masterKey;
            process = Process.Start(startInfo) ?? throw new StartupFailure("The Meilisearch process could not be created.");
            output = Task.WhenAll(
                DrainAsync(process.StandardOutput, "stdout", masterKey, diagnostics),
                DrainAsync(process.StandardError, "stderr", masterKey, diagnostics));
            await WaitForHealthAsync(process, address, ct);
            _process = process;
            _failure = null;
            ready = true;
            logger.LogInformation("Meilisearch ready on {Address} after {DurationMs} ms (PID {Pid}, attempt {Attempt}, health {Health}).",
                address, elapsed.ElapsedMilliseconds, process.Id, attempt, _health);
            return new RunningProcess(process, output, diagnostics);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _failure = ex switch
            {
                StartupFailure => ex.Message,
                UnauthorizedAccessException => "Access denied. Check the service account's executable, database directory and key file permissions.",
                Win32Exception native => $"Meilisearch could not launch (OS error {native.NativeErrorCode}). Check executable permissions, platform and architecture.",
                IOException => "Meilisearch could not access a required file. Check database and master key paths and permissions.",
                _ => $"Invalid Meilisearch startup configuration ({ex.GetType().Name}). Check executable, database and listening settings."
            };
            if (process is { HasExited: true })
            {
                try { await output.WaitAsync(TimeSpan.FromSeconds(2), ct); }
                catch (Exception drainError) when (drainError is IOException or TimeoutException) { }
                _failure = ExitReason(process.ExitCode, diagnostics.Hint);
            }
            logger.LogError("Meilisearch startup failed after {DurationMs} ms (attempt {Attempt}/{Max}, exit code {ExitCode}, health {Health}). {Reason}",
                elapsed.ElapsedMilliseconds, attempt, _options.MaxRestartAttempts,
                process is { HasExited: true } ? process.ExitCode : null, _health, _failure);
            return null;
        }
        finally
        {
            if (!ready && process != null)
                await ReleaseAsync(process, output);
        }
    }

    private async Task WaitForHealthAsync(Process process, string address, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(_options.StartupTimeoutSeconds));
        using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false });
        string endpoint = $"http://{address}/health";
        try
        {
            while (true)
            {
                // Give the process time to report a bind error before accepting health from this port.
                await Task.Delay(TimeSpan.FromMilliseconds(500), timeout.Token);
                if (process.HasExited)
                    throw new StartupFailure(ExitReason(process.ExitCode));

                try
                {
                    using var response = await http.GetAsync(endpoint, timeout.Token);
                    _health = $"HTTP {(int)response.StatusCode}";
                    if (response.IsSuccessStatusCode && !process.HasExited)
                        return;
                }
                catch (HttpRequestException ex)
                {
                    _health = ex.HttpRequestError.ToString();
                }
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new StartupFailure(process.HasExited ? ExitReason(process.ExitCode) :
                $"Meilisearch health timed out on {address} after {_options.StartupTimeoutSeconds} seconds. Check the child logs and listening configuration.");
        }
    }

    private async Task MonitorAsync(RunningProcess started, CancellationToken ct)
    {
        RunningProcess? current = started;
        try
        {
            int attempt = 0;
            while (true)
            {
                await current.Process.WaitForExitAsync(ct);
                int exitCode = current.Process.ExitCode;
                await ReleaseAsync(current.Process, current.Output);
                _failure = ExitReason(exitCode, current.Diagnostics.Hint);
                current = null;
                logger.LogWarning("{Reason} Last health check: {Health}. Restart attempts used: {Attempt}/{Max}.",
                    _failure, _health, attempt, _options.MaxRestartAttempts);

                while (attempt < _options.MaxRestartAttempts)
                {
                    attempt++;
                    await Task.Delay(TimeSpan.FromSeconds(_options.RestartDelaySeconds), ct);
                    var restarted = await StartAttemptAsync(attempt, ct);
                    if (restarted != null)
                    {
                        current = restarted;
                        break;
                    }
                }

                if (current == null)
                {
                    _failure = $"Automatic restarts exhausted ({attempt}/{_options.MaxRestartAttempts}). {_failure}";
                    logger.LogError("{Reason} Last health check: {Health}.", _failure, _health);
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        finally
        {
            if (current != null)
                await ReleaseAsync(current.Process, current.Output);
        }
    }

    private async Task ReleaseAsync(Process process, Task output)
    {
        if (ReferenceEquals(_process, process))
            _process = null;
        using (process)
        {
            try
            {
                if (!process.HasExited)
                {
                    if (!process.CloseMainWindow() ||
                        !await Task.Run(() => process.WaitForExit(3000)))
                        process.Kill(entireProcessTree: true);
                }
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                await output.WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or IOException or TimeoutException)
            {
                logger.LogWarning("Meilisearch process cleanup or output collection failed ({ErrorType}).", ex.GetType().Name);
            }
        }
    }

    private async Task DrainAsync(StreamReader reader, string stream, string masterKey, ChildDiagnostics diagnostics)
    {
        while (await reader.ReadLineAsync() is { } line)
        {
            line = line.Replace(masterKey, "[redacted]", StringComparison.Ordinal);
            if (line.Contains("address already in use", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("(os error 10048)", StringComparison.Ordinal))
                diagnostics.Hint = "A port conflict prevented Meilisearch from listening. Stop the other owner or change MeilisearchProcess:Port and Meilisearch:Url together.";
            if (CredentialLine().IsMatch(line))
                line = "[credential-related output redacted]";
            if (line.StartsWith("Error:", StringComparison.OrdinalIgnoreCase) ||
                line.Contains(" ERROR ", StringComparison.Ordinal))
                logger.LogWarning("Meilisearch {Stream}: {Line}", stream, line);
            else
                logger.LogInformation("Meilisearch {Stream}: {Line}", stream, line);
        }
    }

    private static string ExitReason(int exitCode, string? hint = null) =>
        $"Meilisearch exited with code {exitCode}. {hint ?? "Check stdout/stderr for a port conflict, database version mismatch, or database permissions."}";

    [GeneratedRegex(@"authorization|bearer|(?:master|api)[_ -]*key|password|secret|token", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CredentialLine();

    private sealed class StartupFailure(string message) : Exception(message);
    private sealed record RunningProcess(Process Process, Task Output, ChildDiagnostics Diagnostics);

    private sealed class ChildDiagnostics
    {
        public volatile string? Hint;
    }
}
