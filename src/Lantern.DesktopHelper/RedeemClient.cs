using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Lantern.DesktopProtocol;

namespace Lantern.DesktopHelper;

public interface IRedeemClient
{
    Task<(LaunchDescriptor? Descriptor, string? Error)> RedeemAsync(TrustedServer server, string ticket, CancellationToken cancellationToken);
}

/// <summary>
/// Sends the ticket to the locally configured server only. Redirects are never followed (a ticket
/// is never forwarded to another origin), TLS uses the operating system's certificate validation
/// with no overrides, and connection, request and response sizes are bounded.
/// </summary>
public sealed class RedeemClient : IRedeemClient
{
    public const string RelativePath = "api/desktop/launch-tickets/redeem";

    public async Task<(LaunchDescriptor? Descriptor, string? Error)> RedeemAsync(TrustedServer server, string ticket, CancellationToken cancellationToken)
    {
        Uri? baseUri = server.EndpointBase();
        if (baseUri == null) return (null, Text.L("The trusted server address is not valid.", "信頼済みサーバーのアドレスが無効です。"));
        Uri endpoint = new(baseUri, RelativePath); // keeps the configured PathBase

        using SocketsHttpHandler handler = new()
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = true,
            ConnectTimeout = TimeSpan.FromSeconds(5),
            MaxResponseHeadersLength = 32,
        };
        using HttpClient http = new(handler) { Timeout = TimeSpan.FromSeconds(15) };
        string body = JsonSerializer.Serialize(new RedeemRequest(ticket, DesktopProtocolVersion.Descriptor), DesktopProtocolJsonContext.Default.RedeemRequest);
        using HttpRequestMessage request = new(HttpMethod.Post, endpoint) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        }
        catch (HttpRequestException ex) when (ex.InnerException is System.Security.Authentication.AuthenticationException)
        {
            return (null, Text.L("The server's HTTPS certificate is not trusted by this computer.", "サーバーの HTTPS 証明書はこのコンピューターで信頼されていません。"));
        }
        catch (HttpRequestException)
        {
            return (null, Text.L("The Lantern server could not be reached.", "Lantern サーバーに接続できませんでした。"));
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (null, Text.L("The Lantern server did not respond in time.", "Lantern サーバーが時間内に応答しませんでした。"));
        }

        using (response)
        {
            if ((int)response.StatusCode is >= 300 and < 400) return (null, Text.L("The server answered with a redirect, which is not followed.", "サーバーがリダイレクトを返しました。リダイレクトには従いません。"));
            byte[]? payload = await ReadBoundedAsync(response.Content, LaunchDescriptorRules.MaxDescriptorBytes, cancellationToken);
            if (response.StatusCode != HttpStatusCode.OK) return (null, Describe(payload ?? [], response.StatusCode));
            if (payload == null) return (null, Text.L("The server response is too large.", "サーバーの応答が大きすぎます。"));
            if (response.Content.Headers.ContentType?.MediaType != "application/json") return (null, Text.L("The server response is not a launch descriptor.", "サーバーの応答は起動情報ではありません。"));
            try
            {
                LaunchDescriptor? descriptor = JsonSerializer.Deserialize(payload, (System.Text.Json.Serialization.Metadata.JsonTypeInfo<LaunchDescriptor>)LaunchDescriptorRules.Json.GetTypeInfo(typeof(LaunchDescriptor)));
                return LaunchDescriptorRules.Validate(descriptor) is { } error ? (null, Text.L("The launch descriptor was rejected: ", "起動情報が拒否されました: ") + error) : (descriptor, null);
            }
            catch (JsonException)
            {
                return (null, Text.L("The launch descriptor was rejected: unexpected content.", "起動情報が拒否されました: 予期しない内容です。"));
            }
        }
    }

    private static async Task<byte[]?> ReadBoundedAsync(HttpContent content, int max, CancellationToken ct)
    {
        if (content.Headers.ContentLength > max) return null;
        await using Stream stream = await content.ReadAsStreamAsync(ct);
        using MemoryStream buffer = new();
        byte[] chunk = new byte[4096];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > max) return null;
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    internal static string Describe(byte[] payload, HttpStatusCode status)
    {
        string? code = null;
        if (payload.Length > 0)
            try { code = JsonSerializer.Deserialize(payload, DesktopProtocolJsonContext.Default.RedeemError)?.Error; } catch (JsonException) { }
        if (code == null && status == HttpStatusCode.TooManyRequests) code = RedeemErrorCodes.RateLimited;
        return code switch
        {
            RedeemErrorCodes.Expired => Text.L("The launch link has expired. Select the action in Lantern again.", "起動リンクの有効期限が切れました。Lantern で操作をもう一度選択してください。"),
            RedeemErrorCodes.InvalidTicket => Text.L("The launch link is not valid or has already been used. Select the action in Lantern again.", "起動リンクが無効か、既に使用されています。Lantern で操作をもう一度選択してください。"),
            RedeemErrorCodes.Revoked => Text.L("Access to this document is no longer allowed.", "このドキュメントへのアクセスは許可されなくなりました。"),
            RedeemErrorCodes.NotFound => Text.L("The document is no longer available on the server.", "このドキュメントはサーバー上で利用できなくなりました。"),
            RedeemErrorCodes.Disabled => Text.L("Desktop integration is disabled on the Lantern server.", "Lantern サーバーでデスクトップ連携が無効になっています。"),
            RedeemErrorCodes.UnsupportedVersion => Text.L("The Lantern server uses a different protocol version. Update the Desktop Helper.", "Lantern サーバーのプロトコル バージョンが異なります。Desktop Helper を更新してください。"),
            RedeemErrorCodes.RateLimited => Text.L("Too many requests. Try again in a minute.", "要求が多すぎます。1 分後にもう一度お試しください。"),
            _ when status == HttpStatusCode.NotFound => Text.L("The Lantern server does not offer desktop integration at this address.", "このアドレスの Lantern サーバーはデスクトップ連携を提供していません。"),
            _ => Text.L($"The server rejected the request ({(int)status}).", $"サーバーが要求を拒否しました ({(int)status})。"),
        };
    }
}
