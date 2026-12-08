using Lantern.DesktopHelper;

namespace Lantern.DesktopHelper.Tests;

[Trait("Category", "Unit")]
public sealed class ActivationUriTests
{
    private static readonly string Ticket = new('A', 43);

    [Fact]
    public void ValidActivationIsParsed()
    {
        (ActivationRequest? request, string? error) = ActivationUri.Parse($"lantern://open?version=1&server=office-lantern&ticket={Ticket}");
        Assert.Null(error);
        Assert.Equal("office-lantern", request!.ServerId);
        Assert.Equal(Ticket, request.Ticket);
        Assert.Equal(1, request.Version);
    }

    [Fact]
    public void ParameterOrderAndTrailingSlashAreAccepted()
    {
        Assert.NotNull(ActivationUri.Parse($"lantern://open/?ticket={Ticket}&server=lantern&version=1").Request);
    }

    [Theory]
    [InlineData("lantern://open?version=2&server=lantern&ticket=TICKET", "version")]
    [InlineData("lantern://open?version=0&server=lantern&ticket=TICKET", "version")]
    [InlineData("lantern://open?server=lantern&ticket=TICKET", "exactly")]
    [InlineData("lantern://open?version=1&ticket=TICKET", "exactly")]
    [InlineData("lantern://open?version=1&server=lantern", "exactly")]
    [InlineData("lantern://open?version=1&server=lantern&ticket=TICKET&ticket=TICKET", "exactly")]
    [InlineData("lantern://open?version=1&version=1&ticket=TICKET", "Duplicate")]
    [InlineData("lantern://open?version=1&server=lantern&path=TICKET", "Unexpected")]
    [InlineData("lantern://open?version=1&server=lantern&ticket=short", "ticket")]
    [InlineData("lantern://open?version=1&server=Lantern&ticket=TICKET", "server")]
    [InlineData("lantern://open?version=1&server=evil.example.com&ticket=TICKET", "server")]
    [InlineData("lantern://open?version=1&server=lantern&ticket=TICKET#frag", "fragment")]
    [InlineData("lantern://open?version=1&server=lantern&ticket=%41%41", "percent")]
    [InlineData("lantern://run?version=1&server=lantern&ticket=TICKET", "only lantern://open")]
    [InlineData("lantern://user@open?version=1&server=lantern&ticket=TICKET", "only lantern://open")]
    [InlineData("lantern://open:8080?version=1&server=lantern&ticket=TICKET", "only lantern://open")]
    [InlineData("https://open?version=1&server=lantern&ticket=TICKET", "only lantern://open")]
    [InlineData("lantern://open?version=1&server=lantern&ticket=TICKET&", "exactly")]
    [InlineData("lantern://open?version=1&server=&ticket=TICKET", "server")]
    [InlineData("lantern://open?version=1&server==lantern&ticket=TICKET", "Malformed")]
    public void InvalidActivationsAreRejected(string uri, string expected)
    {
        (ActivationRequest? request, string? error) = ActivationUri.Parse(uri.Replace("TICKET", Ticket));
        Assert.Null(request);
        Assert.Contains(expected, error, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(@"lantern://open?path=C:\Windows\System32\example.exe")] // Fixture E
    [InlineData("lantern://open?version=1&server=lantern&ticket=AAAA;calc.exe")]
    [InlineData("lantern://open?version=1&server=lantern&ticket=$(touch /tmp/x)")]
    [InlineData("lantern://open?version=1&server=lantern&ticket=`id`")]
    [InlineData("lantern://open?version=1&server=lantern&ticket=a|b")]
    [InlineData("lantern://open?version=1&server=lantern&ticket=\"&calc\"")]
    [InlineData("lantern://open?version=1&server=lantern&ticket=..%2F..%2Fetc%2Fpasswd")]
    [InlineData("lantern://open?version=1&server=lantern&ticket=file:///etc/passwd")]
    [InlineData("lantern://open?version=1&server=lantern&ticket=https://evil.example/")]
    [InlineData("lantern://open?version=1&server=lantern&ticket=\\\\evil\\share")]
    [InlineData("lantern://open?version=1&server=lantern&ticket=\r\nX: y")]
    [InlineData("lantern://open?version=1&server=lantern&ticket=チケット")]
    public void MaliciousOrCommandLikeInputIsRejected(string uri)
    {
        Assert.Null(ActivationUri.Parse(uri).Request);
    }

    [Fact]
    public void ExcessivelyLongUriIsRejected()
    {
        (_, string? error) = ActivationUri.Parse("lantern://open?version=1&server=lantern&ticket=" + new string('A', 600));
        Assert.Contains("too long", error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void EmptyInputIsRejected(string? uri) => Assert.Null(ActivationUri.Parse(uri).Request);
}
