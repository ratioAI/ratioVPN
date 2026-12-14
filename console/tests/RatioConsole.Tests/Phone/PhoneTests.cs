using System.Net;
using RatioConsole.Core.Input;
using RatioConsole.Core.Phone;

namespace RatioConsole.Tests.Phone;

/// <summary>Uhr, die nur weitergeht, wenn ein Test es sagt.</summary>
internal sealed class FakeClock
{
    public DateTimeOffset Now { get; set; } = new(2026, 12, 14, 20, 0, 0, TimeSpan.Zero);

    public void Advance(TimeSpan by) => Now += by;
}

public class PhoneAddressTests
{
    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("185.107.56.12")]
    [InlineData("172.32.0.1")]
    [InlineData("100.64.0.1")]
    [InlineData("2001:db8::1")]
    [InlineData("::ffff:8.8.8.8")]
    public void Phone_RejectsPublicAddress(string address)
    {
        Assert.False(PhoneRequestGuard.IsHomeAddress(IPAddress.Parse(address)));
    }

    [Theory]
    [InlineData("10.0.0.7")]
    [InlineData("172.16.4.2")]
    [InlineData("172.31.255.1")]
    [InlineData("192.168.178.20")]
    [InlineData("169.254.10.10")]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    [InlineData("fd12:3456::1")]
    [InlineData("fe80::1c2d:3e4f")]
    public void Phone_AcceptsHomeAddress(string address)
    {
        Assert.True(PhoneRequestGuard.IsHomeAddress(IPAddress.Parse(address)));
    }

    [Fact]
    public void Phone_AcceptsMappedPrivateIpv6()
    {
        Assert.True(PhoneRequestGuard.IsHomeAddress(IPAddress.Parse("::ffff:192.168.1.5")));
        Assert.True(PhoneRequestGuard.IsHomeAddress(IPAddress.Parse("192.168.1.5").MapToIPv6()));
        Assert.False(PhoneRequestGuard.IsHomeAddress(IPAddress.Parse("1.1.1.1").MapToIPv6()));
    }

    [Fact]
    public void Phone_LanAddressExcludesLoopbackAndLinkLocal()
    {
        Assert.True(PhoneRequestGuard.IsLanIpv4(IPAddress.Parse("192.168.178.20")));
        Assert.False(PhoneRequestGuard.IsLanIpv4(IPAddress.Parse("127.0.0.1")));
        Assert.False(PhoneRequestGuard.IsLanIpv4(IPAddress.Parse("169.254.1.1")));
        Assert.False(PhoneRequestGuard.IsLanIpv4(IPAddress.Parse("fd00::1")));
    }
}

public class PairingCodeTests
{
    [Fact]
    public void Phone_RejectsWrongCode()
    {
        var clock = new FakeClock();
        var pairing = new PairingCode(() => clock.Now);
        string code = pairing.Renew();
        Assert.Matches("^[0-9]{6}$", code);

        string wrong = code == "000000" ? "000001" : "000000";
        Assert.False(pairing.TryRedeem(wrong));
        Assert.False(pairing.TryRedeem(null));
        Assert.False(pairing.TryRedeem("12345"));
        Assert.False(pairing.TryRedeem(code + "0"));
        Assert.True(pairing.TryRedeem(code));
    }

    [Fact]
    public void Phone_CodeIsSingleUse()
    {
        var clock = new FakeClock();
        var pairing = new PairingCode(() => clock.Now);
        string code = pairing.Renew();

        Assert.True(pairing.TryRedeem(code));
        Assert.False(pairing.TryRedeem(code));
        Assert.Null(pairing.Current);
    }

    [Fact]
    public void Phone_CodeExpiresAfterTenMinutes()
    {
        var clock = new FakeClock();
        var pairing = new PairingCode(() => clock.Now);
        string code = pairing.Renew();

        clock.Advance(PairingCode.Lifetime);
        Assert.False(pairing.TryRedeem(code));
    }

    [Fact]
    public void Phone_CodeLocksAfterTooManyWrongTries()
    {
        var clock = new FakeClock();
        var pairing = new PairingCode(() => clock.Now);
        string code = pairing.Renew();
        string wrong = code == "000000" ? "000001" : "000000";

        for (int i = 0; i < PairingCode.MaxFailedAttempts; i++) Assert.False(pairing.TryRedeem(wrong));
        Assert.False(pairing.TryRedeem(code));
    }

    [Fact]
    public void Phone_NewCodeReplacesOldOne()
    {
        var clock = new FakeClock();
        var pairing = new PairingCode(() => clock.Now);
        string first = pairing.Renew();
        string second = pairing.Renew();

        Assert.Equal(second, pairing.Current);
        if (first != second) Assert.False(pairing.TryRedeem(first));
        Assert.True(pairing.TryRedeem(second));
    }

    [Fact]
    public void Phone_RevokedCodeCannotBeRedeemed()
    {
        var clock = new FakeClock();
        var pairing = new PairingCode(() => clock.Now);
        string code = pairing.Renew();

        pairing.Revoke();

        Assert.Null(pairing.Current);
        Assert.False(pairing.TryRedeem(code));
    }
}

public class PhoneRequestGuardTests
{
    private static readonly IPAddress Phone = IPAddress.Parse("192.168.178.31");

    [Fact]
    public void Phone_TokenExpiresAfter12h()
    {
        var clock = new FakeClock();
        var guard = new PhoneRequestGuard(() => clock.Now);
        string token = guard.CreateSession();
        Assert.Matches("^[A-Za-z0-9_-]{22}$", token);
        Assert.True(guard.IsValidSession(token));

        clock.Advance(PhoneRequestGuard.SessionLifetime - TimeSpan.FromSeconds(1));
        Assert.True(guard.IsValidSession(token));
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.False(guard.IsValidSession(token));
    }

    [Fact]
    public void Phone_RejectsUnknownToken()
    {
        var clock = new FakeClock();
        var guard = new PhoneRequestGuard(() => clock.Now);
        string token = guard.CreateSession();

        Assert.False(guard.IsValidSession(null));
        Assert.False(guard.IsValidSession(""));
        Assert.False(guard.IsValidSession(token[..^1] + (token[^1] == 'A' ? 'B' : 'A')));
        guard.RevokeAll();
        Assert.False(guard.IsValidSession(token));
    }

    [Fact]
    public void Phone_RejectsTooLongText()
    {
        Assert.True(PhoneRequestGuard.IsTextAllowed(new string('a', PhoneRequestGuard.MaxTextLength)));
        Assert.False(PhoneRequestGuard.IsTextAllowed(new string('a', PhoneRequestGuard.MaxTextLength + 1)));
        Assert.False(PhoneRequestGuard.IsTextAllowed(""));

        string json = "{\"text\":\"" + new string('b', PhoneRequestGuard.MaxTextLength + 1) + "\"}";
        var text = PhoneRequests.ReadText(json);
        Assert.NotNull(text);
        Assert.False(PhoneRequestGuard.IsTextAllowed(text));
    }

    [Fact]
    public void Phone_RateLimit()
    {
        var clock = new FakeClock();
        var guard = new PhoneRequestGuard(() => clock.Now);
        var other = IPAddress.Parse("192.168.178.32");

        for (int i = 0; i < PhoneRequestGuard.MaxRequestsPerSecond; i++)
        {
            Assert.True(guard.TryAcquire(Phone));
            clock.Advance(TimeSpan.FromMilliseconds(10));
        }
        Assert.False(guard.TryAcquire(Phone));
        Assert.True(guard.TryAcquire(other));

        // Das Fenster gleitet: sobald die erste Anfrage älter als eine Sekunde ist, geht wieder eine durch.
        clock.Advance(TimeSpan.FromMilliseconds(800));
        Assert.True(guard.TryAcquire(Phone));
        Assert.False(guard.TryAcquire(Phone));
    }

    [Fact]
    public void Phone_RateLimitTreatsMappedAddressAsSame()
    {
        var clock = new FakeClock();
        var guard = new PhoneRequestGuard(() => clock.Now);
        for (int i = 0; i < PhoneRequestGuard.MaxRequestsPerSecond; i++) Assert.True(guard.TryAcquire(Phone));
        Assert.False(guard.TryAcquire(Phone.MapToIPv6()));
    }
}

public class PhoneRequestsTests
{
    [Fact]
    public void Phone_ParsesRequestBodies()
    {
        Assert.Equal("123456", PhoneRequests.ReadCode("{\"code\":\"123456\"}"));
        Assert.Null(PhoneRequests.ReadCode("{\"code\":123456}"));
        Assert.Null(PhoneRequests.ReadCode("{\"code\":\"12a456\"}"));
        Assert.Null(PhoneRequests.ReadCode("not json"));

        Assert.Equal("Grüße an alle", PhoneRequests.ReadText("{\"text\":\"Grüße an alle\"}"));
        Assert.Equal("ab", PhoneRequests.ReadText("{\"text\":\"a\\r\\nb\\u0000\"}"));
        Assert.Null(PhoneRequests.ReadText("[\"text\"]"));
        Assert.Null(PhoneRequests.ReadText("{\"text\":null}"));

        Assert.Equal(TextKey.Backspace, PhoneRequests.ReadKey("{\"key\":\"backspace\"}"));
        Assert.Equal(TextKey.Enter, PhoneRequests.ReadKey("{\"key\":\"enter\"}"));
        Assert.Null(PhoneRequests.ReadKey("{\"key\":\"tab\"}"));
    }

    [Theory]
    [InlineData("application/json", true)]
    [InlineData("application/json; charset=utf-8", true)]
    [InlineData("Application/JSON", true)]
    [InlineData("text/plain", false)]
    [InlineData("application/x-www-form-urlencoded", false)]
    [InlineData(null, false)]
    public void Phone_ChecksContentType(string? contentType, bool expected)
    {
        Assert.Equal(expected, PhoneRequests.IsJsonContentType(contentType));
    }

    [Theory]
    [InlineData(null, "192.168.178.20:47800", true)]
    [InlineData("http://192.168.178.20:47800", "192.168.178.20:47800", true)]
    [InlineData("http://evil.example", "192.168.178.20:47800", false)]
    [InlineData("null", "192.168.178.20:47800", false)]
    public void Phone_ChecksOrigin(string? origin, string host, bool expected)
    {
        Assert.Equal(expected, PhoneRequests.IsSameOrigin(origin, host));
    }

    [Fact]
    public void Phone_PageIsSelfContained()
    {
        string page = PhonePage.Html;
        Assert.Contains("/pair", page);
        Assert.Contains("/type", page);
        Assert.Contains("/key", page);
        Assert.DoesNotContain("http://", page);
        Assert.DoesNotContain("https://", page);
        Assert.DoesNotContain("src=", page);
    }
}
