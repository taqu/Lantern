using System.Diagnostics;

namespace Lantern.DesktopHelper.Tests;

/// <summary>Real filesystem checks: links, junctions and special files inside an approved root.</summary>
[Trait("Category", "Unit")]
public sealed class FileSystemProbeTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "lantern-probe-" + Guid.NewGuid().ToString("N"));
    private readonly string _root;
    private readonly string _outside;
    private readonly FileSystemProbe _probe = new();

    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public FileSystemProbeTests(Xunit.Abstractions.ITestOutputHelper output)
    {
        _output = output;
        _root = Path.Combine(_base, "approved");
        _outside = Path.Combine(_base, "approvedBackup");
        Directory.CreateDirectory(Path.Combine(_root, "Reports"));
        Directory.CreateDirectory(_outside);
        File.WriteAllText(Path.Combine(_root, "Reports", "a.pdf"), "%PDF-1.7");
        File.WriteAllText(Path.Combine(_outside, "secret.pdf"), "%PDF-1.7 secret");
    }

    public void Dispose()
    {
        try { Directory.Delete(_base, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void RegularFileInsideRootIsAccepted() =>
        Assert.Null(_probe.ValidateTarget(_root, Path.Combine(_root, "Reports", "a.pdf")));

    [Fact]
    public void MissingFileAndFolderTargetsAreRejected()
    {
        Assert.Contains("does not exist", _probe.ValidateTarget(_root, Path.Combine(_root, "Reports", "missing.pdf")));
        Assert.Contains("folder", _probe.ValidateTarget(_root, Path.Combine(_root, "Reports")));
    }

    [Fact]
    public void UnavailableRootIsRejected() =>
        Assert.Contains("not available", _probe.ValidateTarget(Path.Combine(_base, "gone"), Path.Combine(_base, "gone", "a.pdf")));

    [Fact]
    public void FileSymbolicLinkEscapeIsRejected()
    {
        string link = Path.Combine(_root, "Reports", "link.pdf");
        if (!TryCreate(() => File.CreateSymbolicLink(link, Path.Combine(_outside, "secret.pdf")))) return;
        Assert.Contains("symbolic link", _probe.ValidateTarget(_root, link));
    }

    [Fact]
    public void DirectorySymbolicLinkEscapeIsRejected()
    {
        string link = Path.Combine(_root, "linked");
        if (!TryCreate(() => Directory.CreateSymbolicLink(link, _outside))) return;
        Assert.Contains("symbolic link", _probe.ValidateTarget(_root, Path.Combine(link, "secret.pdf")));
    }

    [Fact]
    public void WindowsJunctionEscapeIsRejected()
    {
        if (!OperatingSystem.IsWindows()) return;
        string junction = Path.Combine(_root, "junction");
        // Test setup only: the Helper itself never starts cmd.exe.
        ProcessStartInfo info = new(Path.Combine(Environment.SystemDirectory, "cmd.exe")) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (string a in new[] { "/c", "mklink", "/J", junction, _outside }) info.ArgumentList.Add(a);
        using Process process = Process.Start(info)!;
        process.WaitForExit(10_000);
        Assert.True(Directory.Exists(junction), "junction was not created");
        Assert.Contains("reparse point", _probe.ValidateTarget(_root, Path.Combine(junction, "secret.pdf")));
    }

    [Fact]
    public void UnixFifoIsRejectedWithoutBlocking()
    {
        if (OperatingSystem.IsWindows() || !File.Exists("/usr/bin/mkfifo")) return;
        string fifo = Path.Combine(_root, "Reports", "pipe.pdf");
        using (Process p = Process.Start("/usr/bin/mkfifo", [fifo])) p.WaitForExit(5000);
        Stopwatch watch = Stopwatch.StartNew();
        Assert.NotNull(_probe.ValidateTarget(_root, fifo));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void RevisionIsReported()
    {
        (DateTimeOffset written, long size) = _probe.Revision(Path.Combine(_root, "Reports", "a.pdf"))!.Value;
        Assert.Equal(8, size);
        Assert.True(written > DateTimeOffset.UtcNow.AddMinutes(-5));
    }

    // Symbolic links need Developer Mode or a privilege on Windows; skip silently where unavailable.
    private bool TryCreate(Action create)
    {
        try { create(); _output.WriteLine("symbolic link created; check ran"); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _output.WriteLine("SKIPPED: symbolic links cannot be created here: " + ex.Message);
            return false;
        }
    }
}
