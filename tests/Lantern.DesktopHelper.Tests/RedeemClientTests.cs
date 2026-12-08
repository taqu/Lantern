using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Lantern.DesktopProtocol;

namespace Lantern.DesktopHelper.Tests;

/// <summary>Redemption against a minimal loopback HTTP(S) server that returns canned responses.</summary>
[Trait("Category", "Component")]
public sealed class RedeemClientTests
{
    private static readonly string Ticket = new('k', 43);

    private sealed class CannedServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly Task _loop;
        private readonly CancellationTokenSource _cts = new();
        public List<string> Requests { get; } = [];
        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public CannedServer(Func<string, string> respond, X509Certificate2? certificate = null)
        {
            _listener.Start();
            _loop = Task.Run(async () =>
            {
                while (!_cts.IsCancellationRequested)
                {
                    TcpClient client;
                    try { client = await _listener.AcceptTcpClientAsync(_cts.Token); } catch (OperationCanceledException) { return; }
                    using (client)
                    {
                        Stream stream = client.GetStream();
                        try
                        {
                            if (certificate != null)
                            {
                                SslStream ssl = new(stream);
                                await ssl.AuthenticateAsServerAsync(certificate);
                                stream = ssl;
                            }
                            string request = await ReadRequestAsync(stream);
                            if (request.Length == 0) continue;
                            Requests.Add(request);
                            await stream.WriteAsync(Encoding.UTF8.GetBytes(respond(request)));
                            await stream.FlushAsync();
                        }
                        catch (Exception ex) when (ex is IOException or System.Security.Authentication.AuthenticationException) { }
                    }
                }
            });
        }

        private static async Task<string> ReadRequestAsync(Stream stream)
        {
            byte[] buffer = new byte[8192];
            StringBuilder sb = new();
            while (true)
            {
                int read = await stream.ReadAsync(buffer);
                if (read == 0) break;
                sb.Append(Encoding.UTF8.GetString(buffer, 0, read));
                string text = sb.ToString();
                int end = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                if (end < 0) continue;
                int length = int.Parse(System.Text.RegularExpressions.Regex.Match(text, "Content-Length: (\\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Groups[1].Value);
                if (text.Length >= end + 4 + length) break;
            }
            return sb.ToString();
        }

        public async ValueTask DisposeAsync()
        {
            _cts.Cancel();
            _listener.Stop();
            try { await _loop; } catch { }
        }
    }

    private static string Response(int status, string body, string contentType = "application/json", string extraHeaders = "") =>
        $"HTTP/1.1 {status} X\r\nContent-Type: {contentType}\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n{extraHeaders}\r\n{body}";

    private static string DescriptorJson() =>
        JsonSerializer.Serialize(LaunchDescriptorTests.Valid(), DesktopProtocolJsonContext.Default.LaunchDescriptor);

    private static TrustedServer Server(int port, string path = "", string scheme = "http") =>
        new() { Id = "lantern", BaseUrl = $"{scheme}://localhost:{port}{path}", AllowLoopbackHttp = scheme == "http" };

    [Fact]
    public async Task ValidRedemptionPostsTicketToConfiguredPathOnly()
    {
        await using CannedServer server = new(_ => Response(200, DescriptorJson()));
        (LaunchDescriptor? d, string? error) = await new RedeemClient().RedeemAsync(Server(server.Port, "/lantern"), Ticket, default);
        Assert.Null(error);
        Assert.Equal("Reports/LightProbe.pdf", d!.Source.RelativePath);
        string request = Assert.Single(server.Requests);
        Assert.StartsWith("POST /lantern/api/desktop/launch-tickets/redeem HTTP/1.1", request);
        Assert.Contains($"\"ticket\":\"{Ticket}\"", request);
        Assert.DoesNotContain("?ticket", request); // never in the query string
        Assert.DoesNotContain("Cookie:", request, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Authorization:", request, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RedirectsAreNotFollowed()
    {
        await using CannedServer target = new(_ => Response(200, DescriptorJson()));
        await using CannedServer server = new(_ => Response(307, "", extraHeaders: $"Location: http://localhost:{target.Port}/api/desktop/launch-tickets/redeem\r\n"));
        (LaunchDescriptor? d, string? error) = await new RedeemClient().RedeemAsync(Server(server.Port), Ticket, default);
        Assert.Null(d);
        Assert.Contains("redirect", error);
        Assert.Empty(target.Requests); // the ticket never reaches another origin
    }

    [Fact]
    public async Task OversizedResponseIsRejected()
    {
        await using CannedServer server = new(_ => Response(200, "{\"x\":\"" + new string('a', 40_000) + "\"}"));
        (LaunchDescriptor? d, string? error) = await new RedeemClient().RedeemAsync(Server(server.Port), Ticket, default);
        Assert.Null(d);
        Assert.Contains("too large", error);
    }

    [Fact]
    public async Task DescriptorWithCommandFieldIsRejected()
    {
        string json = DescriptorJson().TrimEnd('}') + ",\"command\":\"calc.exe\"}";
        await using CannedServer server = new(_ => Response(200, json));
        (LaunchDescriptor? d, string? error) = await new RedeemClient().RedeemAsync(Server(server.Port), Ticket, default);
        Assert.Null(d);
        Assert.Contains("rejected", error);
    }

    [Fact]
    public async Task NonJsonResponseIsRejected()
    {
        await using CannedServer server = new(_ => Response(200, "<html></html>", "text/html"));
        Assert.Null((await new RedeemClient().RedeemAsync(Server(server.Port), Ticket, default)).Descriptor);
    }

    [Theory]
    [InlineData(410, "expired", "expired")]
    [InlineData(400, "invalid_ticket", "already been used")]
    [InlineData(403, "revoked", "no longer allowed")]
    [InlineData(404, "disabled", "disabled")]
    [InlineData(429, "", "Too many")]
    public async Task ServerErrorsAreExplained(int status, string code, string expected)
    {
        await using CannedServer server = new(_ => Response(status, code.Length > 0 ? $"{{\"error\":\"{code}\"}}" : ""));
        (_, string? error) = await new RedeemClient().RedeemAsync(Server(server.Port), Ticket, default);
        Assert.Contains(expected, error);
    }

    [Fact]
    public async Task InvalidServerCertificateIsRejected()
    {
        using RSA key = RSA.Create(2048);
        CertificateRequest request = new("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        SubjectAlternativeNameBuilder san = new();
        san.AddDnsName("localhost");
        request.CertificateExtensions.Add(san.Build());
        using X509Certificate2 ephemeral = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        using X509Certificate2 certificate = X509CertificateLoader.LoadPkcs12(ephemeral.Export(X509ContentType.Pfx), null);
        await using CannedServer server = new(_ => Response(200, DescriptorJson()), certificate);

        (LaunchDescriptor? d, string? error) = await new RedeemClient().RedeemAsync(Server(server.Port, scheme: "https"), Ticket, default);

        Assert.Null(d);
        Assert.Contains("certificate", error);
        Assert.Empty(server.Requests); // the ticket was never sent over the untrusted connection
    }

    [Fact]
    public async Task UnreachableServerIsReported()
    {
        TcpListener probe = new(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        (_, string? error) = await new RedeemClient().RedeemAsync(Server(port), Ticket, default);
        Assert.Contains("could not be reached", error);
    }
}

[Trait("Category", "Unit")]
public sealed class LocalizedMessageTests
{
    [Fact]
    public void ErrorMessagesFollowTheUserInterfaceLanguage()
    {
        byte[] expired = System.Text.Encoding.UTF8.GetBytes("{\"error\":\"expired\"}");
        using (new CultureScope("ja-JP"))
        {
            Assert.Equal("起動リンクの有効期限が切れました。Lantern で操作をもう一度選択してください。", RedeemClient.Describe(expired, System.Net.HttpStatusCode.Gone));
            Assert.Contains("要求が多すぎます", RedeemClient.Describe([], System.Net.HttpStatusCode.TooManyRequests));
        }
        using (new CultureScope("en-US"))
            Assert.StartsWith("The launch link has expired", RedeemClient.Describe(expired, System.Net.HttpStatusCode.Gone));
    }
}
