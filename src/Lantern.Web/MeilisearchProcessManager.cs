using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Lantern.Infrastructure.Search;
using Microsoft.Extensions.Options;

namespace Lantern.Web;

/// <summary>Starts and supervises the bundled Meilisearch process.</summary>
public sealed partial class MeilisearchProcessManager(
    IOptions<MeilisearchProcessOptions> options,
    IMasterKeyAccessor masterKeyAccessor,
    IHostApplicationLifetime lifetime,
    ILogger<MeilisearchProcessManager> logger) : IHostedService, IDisposable
{
    private readonly MeilisearchProcessOptions _options = options.Value;
    private readonly CancellationTokenSource _stop = CancellationTokenSource.CreateLinkedTokenSource(lifetime.ApplicationStopping);
    private readonly object _lifecycle = new();
    private volatile Process? _process;
    private Task? _startup;
    private Task _monitor = Task.CompletedTask;
    private Task? _shutdown;
    private volatile string? _failure;
    private volatile string _health = "not checked";
    private bool _disposed;

    public bool IsRunning
    {
        get
        {
            try { return _process is { HasExited: false }; }
            catch (InvalidOperationException) { return false; }
        }
    }

    public string? LastFailure => _failure;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        lock (_lifecycle)
        {
            if (!_options.Managed || _disposed || _stop.IsCancellationRequested)
                return Task.CompletedTask;

            return _startup ??= StartCoreAsync(cancellationToken);
        }
    }

    private async Task StartCoreAsync(CancellationToken cancellationToken)
    {
        using var startup = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stop.Token);
        CancellationToken ct = startup.Token;
        try
        {
            for (int retry = 0; ; retry++)
            {
                var result = await StartAttemptAsync(retry, ct);
                if (result.Process is { } process)
                {
                    if (ct.IsCancellationRequested)
                        await ReleaseAsync(process.Process, process.Output);
                    else
                        _monitor = MonitorAsync(process, _stop.Token);
                    ct.ThrowIfCancellationRequested();
                    return;
                }

                ct.ThrowIfCancellationRequested();
                if (result.Permanent || retry == _options.MaxRestartAttempts)
                    break;

                await Task.Delay(TimeSpan.FromSeconds(_options.RestartDelaySeconds), ct);
            }

            if (_options.FailOnStartupError)
                throw new MeilisearchStartupException(_failure!);
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
            logger.LogInformation("Meilisearch startup canceled during shutdown.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        lock (_lifecycle)
        {
            return (_shutdown ??= StopCoreAsync()).WaitAsync(cancellationToken);
        }
    }

    public void Dispose()
    {
        Task shutdown;
        lock (_lifecycle)
        {
            if (_disposed)
                return;

            _disposed = true;
            shutdown = _shutdown ??= StopCoreAsync();
        }

        try { shutdown.GetAwaiter().GetResult(); }
        finally { _stop.Dispose(); }
    }

    private async Task StopCoreAsync()
    {
        await _stop.CancelAsync();
        // StartAsync reports its own exception. Shutdown still has to wait for its cleanup.
        if (_startup != null)
            await _startup.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        await _monitor;
    }

    private async Task<(RunningProcess? Process, bool Permanent)> StartAttemptAsync(int retry, CancellationToken ct)
    {
        var elapsed = Stopwatch.StartNew();
        _health = "not checked";
        Process? process = null;
        Task output = Task.CompletedTask;
        var diagnostics = new ChildDiagnostics();
        bool ready = false;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            ct.ThrowIfCancellationRequested();
            if (_options.StartupTimeoutSeconds <= 0 || _options.MaxRestartAttempts < 0 || _options.RestartDelaySeconds < 0)
                throw new ConfigurationFailure("Set a positive startup timeout and non-negative retry settings under MeilisearchProcess.");

            deadline.CancelAfter(TimeSpan.FromSeconds(_options.StartupTimeoutSeconds));
            string executable = Path.GetFullPath(_options.ExecutablePath, AppContext.BaseDirectory);
            string workingDirectory = Path.GetDirectoryName(executable)!;
            string dataDirectory = string.IsNullOrWhiteSpace(_options.DataDirectory)
                ? "" : Path.GetFullPath(_options.DataDirectory, AppContext.BaseDirectory);
            if (!IPAddress.TryParse(_options.BindAddress, out var ip) || _options.Port is <= 0 or > 65535)
                throw new ConfigurationFailure("Set a valid IP address and nonzero port in MeilisearchProcess:BindAddress and MeilisearchProcess:Port.");

            string address = new IPEndPoint(ip, _options.Port).ToString();
            string? networks = _options.AllowedIpNetworks;
            if (!string.IsNullOrEmpty(networks) &&
                networks.Split(',', StringSplitOptions.TrimEntries).Any(network => !IPNetwork.TryParse(network, out _)))
                throw new ConfigurationFailure("MeilisearchProcess:AllowedIpNetworks must contain comma-separated CIDR networks.");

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

            logger.LogInformation("Preparing Meilisearch (retry {Retry}/{Max}). Executable: {Executable}. Working directory: {WorkingDirectory}. Database: {Database}. Listen: {Address}. Arguments: {Arguments}",
                retry, _options.MaxRestartAttempts, executable, workingDirectory, dataDirectory, address,
                string.Join(" ", startInfo.ArgumentList.Select(argument => System.Text.Json.JsonSerializer.Serialize(argument))));

            if (!File.Exists(executable))
                throw new ConfigurationFailure("Meilisearch executable is missing or inaccessible. Check the release package and ExecutablePath.");
            if (dataDirectory.Length == 0 || File.Exists(dataDirectory))
                throw new ConfigurationFailure("Configure MeilisearchProcess:DataDirectory to a directory for the managed database.");

            string? masterKey;
            try { masterKey = await masterKeyAccessor.TryReadAsync(deadline.Token); }
            catch (CryptographicException)
            {
                throw new ConfigurationFailure("The Meilisearch master key file could not be read. Check the DPAPI format and run Lantern as the Windows account that protected the key. For a legacy installation, run setup with --migrate-windows-secrets.");
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or DecoderFallbackException)
            {
                throw new ConfigurationFailure($"The Meilisearch master key file could not be read ({ex.GetType().Name}). Check MasterKeyFile, its format and the service account's permissions.");
            }

            if (masterKey == null)
                throw new ConfigurationFailure("The Meilisearch master key file is missing. Check MasterKeyFile and run setup for a new installation.");
            if (string.IsNullOrWhiteSpace(masterKey) || masterKey.Length < 16 || masterKey.Any(char.IsControl))
                throw new ConfigurationFailure("The Meilisearch master key file must contain at least 16 characters and no control characters.");
            Directory.CreateDirectory(dataDirectory);
            deadline.Token.ThrowIfCancellationRequested();

            // Pass the key only through the child process environment.
            startInfo.Environment["MEILI_MASTER_KEY"] = masterKey;
            process = Process.Start(startInfo) ?? throw new IOException("The Meilisearch process could not be created.");
            logger.LogInformation("Meilisearch child started (PID {Pid}, retry {Retry}/{Max}).", process.Id, retry, _options.MaxRestartAttempts);
            output = Task.WhenAll(
                DrainAsync(process.StandardOutput, "stdout", masterKey, diagnostics),
                DrainAsync(process.StandardError, "stderr", masterKey, diagnostics));
            await WaitForHealthAsync(process, address, deadline.Token);
            deadline.Token.ThrowIfCancellationRequested();

            _process = process;
            _failure = null;
            ready = true;
            logger.LogInformation("Meilisearch ready on {Address} after {DurationMs} ms (PID {Pid}, retry {Retry}, health {Health}).",
                address, elapsed.ElapsedMilliseconds, process.Id, retry, _health);
            return (new RunningProcess(process, output, diagnostics), false);
        }
        catch (Exception ex) when (ex is ConfigurationFailure or ChildExited or UnauthorizedAccessException
            or Win32Exception or IOException or ArgumentException
            || ex is OperationCanceledException && deadline.IsCancellationRequested)
        {
            ct.ThrowIfCancellationRequested();
            bool permanent = ex is ConfigurationFailure or UnauthorizedAccessException or ArgumentException
                || ex is Win32Exception nativeError && (OperatingSystem.IsWindows()
                    ? nativeError.NativeErrorCode is 2 or 3 or 5 or 126 or 193 or 216
                    : nativeError.NativeErrorCode is 2 or 8 or 13);
            string reason = ex switch
            {
                ConfigurationFailure => ex.Message,
                OperationCanceledException when process == null =>
                    $"Meilisearch startup timed out before launch after {_options.StartupTimeoutSeconds} seconds. Check database and master key paths.",
                OperationCanceledException =>
                    $"Meilisearch health timed out after {_options.StartupTimeoutSeconds} seconds. Check the child logs and listening configuration.",
                ChildExited child => ExitReason(child.ExitCode),
                UnauthorizedAccessException => "Access denied. Check the service account's executable, database directory and key file permissions.",
                Win32Exception native => $"Meilisearch could not launch (OS error {native.NativeErrorCode}). Check executable permissions, platform and architecture.",
                IOException => "Meilisearch could not access a required file. Check database and executable paths and permissions.",
                _ => "Invalid Meilisearch startup configuration. Check executable, database and listening settings."
            };

            int? exitCode = null;
            if (process is { HasExited: true })
            {
                exitCode = process.ExitCode;
                try { await output.WaitAsync(TimeSpan.FromSeconds(2), ct); }
                catch (Exception drainError) when (drainError is IOException or TimeoutException) { }
                reason = ExitReason(exitCode.Value, diagnostics.ConfigurationHint);
                permanent = diagnostics.ConfigurationHint != null;
            }

            ct.ThrowIfCancellationRequested();
            _failure = reason;
            logger.LogError("Meilisearch startup failed after {DurationMs} ms (retry {Retry}/{Max}, exit code {ExitCode}, health {Health}, classification {Classification}). {Reason}",
                elapsed.ElapsedMilliseconds, retry, _options.MaxRestartAttempts, exitCode, _health, permanent ? "configuration" : "transient", reason);
            return (null, permanent);
        }
        finally
        {
            if (!ready && process != null)
                await ReleaseAsync(process, output);
        }
    }

    private async Task WaitForHealthAsync(Process process, string address, CancellationToken ct)
    {
        using var health = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Task exited = process.WaitForExitAsync(health.Token);
        Task probe = PollHealthAsync(address, health.Token);
        try
        {
            if (await Task.WhenAny(exited, probe) == exited)
                await exited;
            else
                await probe;

            if (process.HasExited)
                throw new ChildExited(process.ExitCode);
        }
        finally
        {
            // A different listener on the configured port can accept the HTTP connection
            // even after Meilisearch has failed to bind. Stop polling as soon as the child exits.
            await health.CancelAsync();
            await exited.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            await probe.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private async Task PollHealthAsync(string address, CancellationToken ct)
    {
        using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false })
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
        string endpoint = $"http://{address}/health";
        while (true)
        {
            // Give the process time to report a bind error before accepting health from this port.
            await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
            using var request = CancellationTokenSource.CreateLinkedTokenSource(ct);
            request.CancelAfter(TimeSpan.FromSeconds(2));
            try
            {
                using var response = await http.GetAsync(endpoint, HttpCompletionOption.ResponseHeadersRead, request.Token);
                _health = $"HTTP {(int)response.StatusCode}";
                if (response.IsSuccessStatusCode)
                    return;
            }
            catch (HttpRequestException ex)
            {
                _health = ex.HttpRequestError.ToString();
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested && request.IsCancellationRequested)
            {
                _health = "request timed out";
            }
        }
    }

    private async Task MonitorAsync(RunningProcess started, CancellationToken ct)
    {
        RunningProcess? current = started;
        try
        {
            int retry = 0;
            while (true)
            {
                await current.Process.WaitForExitAsync(ct);
                ct.ThrowIfCancellationRequested();
                int exitCode = current.Process.ExitCode;
                await ReleaseAsync(current.Process, current.Output);
                string reason = ExitReason(exitCode, current.Diagnostics.ConfigurationHint);
                current = null;
                ct.ThrowIfCancellationRequested();
                _failure = reason;
                logger.LogWarning("{Reason} Last health check: {Health}. Restart attempts used: {Retry}/{Max}.",
                    _failure, _health, retry, _options.MaxRestartAttempts);

                while (retry < _options.MaxRestartAttempts)
                {
                    int next = retry + 1;
                    await Task.Delay(TimeSpan.FromSeconds(_options.RestartDelaySeconds), ct);
                    var result = await StartAttemptAsync(next, ct);
                    if (result.Permanent)
                    {
                        _failure = $"Automatic restarts stopped because of a configuration error. {_failure}";
                        logger.LogError("{Reason}", _failure);
                        return;
                    }

                    retry = next;
                    if (result.Process is { } restarted)
                    {
                        current = restarted;
                        break;
                    }
                }

                if (current == null)
                {
                    ct.ThrowIfCancellationRequested();
                    _failure = $"Automatic restarts exhausted ({retry}/{_options.MaxRestartAttempts}). {_failure}";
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
                    if (!process.CloseMainWindow() || !await Task.Run(() => process.WaitForExit(3000)))
                        process.Kill(entireProcessTree: true);
                }

                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or TimeoutException)
            {
                if (!process.HasExited)
                    logger.LogWarning("Meilisearch process cleanup failed ({ErrorType}).", ex.GetType().Name);
            }

            try { await output.WaitAsync(TimeSpan.FromSeconds(5)); }
            catch (Exception ex) when (ex is IOException or TimeoutException)
            {
                logger.LogWarning("Meilisearch output collection failed ({ErrorType}).", ex.GetType().Name);
            }
        }
    }

    private async Task DrainAsync(StreamReader reader, string stream, string masterKey, ChildDiagnostics diagnostics)
    {
        while (await reader.ReadLineAsync() is { } line)
        {
            line = line.Replace(masterKey, "[redacted]", StringComparison.Ordinal);
            if (line.Contains("address already in use", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("(os error 10048)", StringComparison.Ordinal) ||
                line.Contains("(os error 10013)", StringComparison.Ordinal))
                diagnostics.ConfigurationHint = "A port conflict or socket permission error prevented Meilisearch from listening. Check the port owner and MeilisearchProcess:Port and Meilisearch:Url.";
            if (line.Contains("unexpected argument", StringComparison.OrdinalIgnoreCase) &&
                line.Contains("--experimental-allowed-ip-networks", StringComparison.Ordinal))
                diagnostics.ConfigurationHint = "The Meilisearch executable does not support the configured IP allowlist argument. Check the bundled version and MeilisearchProcess:AllowedIpNetworks.";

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

    private sealed class ConfigurationFailure(string message) : Exception(message);
    private sealed class ChildExited(int exitCode) : Exception
    {
        public int ExitCode { get; } = exitCode;
    }

    private sealed record RunningProcess(Process Process, Task Output, ChildDiagnostics Diagnostics);
    private sealed class ChildDiagnostics
    {
        public volatile string? ConfigurationHint;
    }
}

internal sealed class MeilisearchStartupException(string message) : Exception(message);
