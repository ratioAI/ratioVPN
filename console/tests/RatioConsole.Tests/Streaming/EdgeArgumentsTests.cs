using RatioConsole.Core.Browser;
using RatioConsole.Core.Streaming;

namespace RatioConsole.Tests.Streaming;

public class EdgeArgumentsTests
{
    private static readonly string ProfileRoot = Path.Combine(Path.GetTempPath(), "RatioConsole", "edge-profile");

    [Fact]
    public void EdgeArgs_WithVpnAddsProxyAndResolverRules()
    {
        var args = EdgeArguments.Build("https://www.netflix.com", ProfileRoot, 51234);

        Assert.Equal(
        [
            "--app=https://www.netflix.com",
            "--start-fullscreen",
            "--user-data-dir=" + Path.Combine(ProfileRoot, "vpn"),
            "--no-first-run",
            "--proxy-server=socks5://127.0.0.1:51234",
            "--host-resolver-rules=MAP * ~NOTFOUND , EXCLUDE 127.0.0.1",
            "--force-webrtc-ip-handling-policy=disable_non_proxied_udp",
        ], args);
    }

    [Fact]
    public void EdgeArgs_WithoutVpnHasNoProxy()
    {
        var args = EdgeArguments.Build("https://www.zdf.de", ProfileRoot, proxyPort: null);

        Assert.Equal(
        [
            "--app=https://www.zdf.de",
            "--start-fullscreen",
            "--user-data-dir=" + Path.Combine(ProfileRoot, "direct"),
            "--no-first-run",
        ], args);
        Assert.DoesNotContain(args, a => a.StartsWith("--proxy-server", StringComparison.Ordinal));
        Assert.DoesNotContain(args, a => a.StartsWith("--host-resolver-rules", StringComparison.Ordinal));
    }

    [Fact]
    public void EdgeArgs_SeparateProfilesForVpn()
    {
        string withVpn = UserDataDir(EdgeArguments.Build("https://www.netflix.com", ProfileRoot, 51234));
        string withoutVpn = UserDataDir(EdgeArguments.Build("https://www.netflix.com", ProfileRoot, null));

        Assert.NotEqual(withVpn, withoutVpn);
        Assert.Equal(EdgeArguments.ProfileFor(ProfileRoot, useVpn: true), withVpn);
        Assert.Equal(EdgeArguments.ProfileFor(ProfileRoot, useVpn: false), withoutVpn);
        Assert.Equal(ProfileRoot, Path.GetDirectoryName(withVpn));
        Assert.Equal(ProfileRoot, Path.GetDirectoryName(withoutVpn));
    }

    [Theory]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("javascript:alert(1)")]
    [InlineData("www.netflix.com")]
    [InlineData("https://www.netflix.com --no-sandbox")]
    [InlineData("")]
    public void EdgeArgs_RejectsAnythingButWebAddresses(string url)
    {
        Assert.Throws<ArgumentException>(() => EdgeArguments.Build(url, ProfileRoot, null));
    }

    [Fact]
    public void EdgeArgs_RejectsInvalidProxyPort()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => EdgeArguments.Build("https://www.netflix.com", ProfileRoot, 0));
    }

    [Fact]
    public void Proxy_ArgumentListMatchesTheSingleLine()
    {
        var separate = ProxyArguments.ForArgumentList(51234);

        Assert.Equal(ProxyArguments.ForPort(51234), string.Join(' ', separate.Select(QuoteValue)));
    }

    [Theory]
    [InlineData("\"C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe\" --app=https://www.netflix.com --user-data-dir={0} --no-first-run")]
    [InlineData("msedge.exe --type=renderer --user-data-dir=\"{0}\" --lang=de")]
    [InlineData("msedge.exe \"--user-data-dir={0}\" --start-fullscreen")]
    [InlineData("msedge.exe --USER-DATA-DIR={0}")]
    public void EdgeArgs_FindsTheProfileInCommandLines(string commandLine)
    {
        string profile = EdgeArguments.ProfileFor(ProfileRoot, useVpn: true);

        Assert.True(EdgeArguments.UsesProfile(string.Format(commandLine, profile), profile));
        Assert.True(EdgeArguments.UsesProfile(string.Format(commandLine, profile.ToUpperInvariant()), profile));
    }

    [Theory]
    [InlineData("msedge.exe --user-data-dir={0}2 --no-first-run")]
    [InlineData("msedge.exe --user-data-dir=\"{0}-alt\"")]
    [InlineData("msedge.exe --profile-directory={0}")]
    [InlineData("msedge.exe")]
    [InlineData("msedge.exe --user-data-dir=")]
    [InlineData("msedge.exe --user-data-dir=\"")]
    public void EdgeArgs_IgnoresOtherProfiles(string commandLine)
    {
        string profile = EdgeArguments.ProfileFor(ProfileRoot, useVpn: true);

        Assert.False(EdgeArguments.UsesProfile(string.Format(commandLine, profile), profile));
        Assert.False(EdgeArguments.UsesProfile(
            "msedge.exe --user-data-dir=" + EdgeArguments.ProfileFor(ProfileRoot, useVpn: false), profile));
    }

    [Fact]
    public void EdgeArgs_FindsProfilePathsWithSpaces()
    {
        string root = Path.Combine(Path.GetTempPath(), "Ratio Console", "edge profile");
        string profile = EdgeArguments.ProfileFor(root, useVpn: true);
        var arguments = EdgeArguments.Build("https://www.netflix.com", root, 51234);
        string startedByConsole = "msedge.exe " + string.Join(' ', arguments.Select(QuoteLikeArgumentList));

        Assert.True(EdgeArguments.UsesProfile(startedByConsole, profile));
        Assert.True(EdgeArguments.UsesProfile($"msedge.exe --type=renderer --user-data-dir=\"{profile}\" --lang=de", profile));
        Assert.False(EdgeArguments.UsesProfile($"msedge.exe \"--user-data-dir={profile} alt\" --no-first-run", profile));
    }

    private static string UserDataDir(IReadOnlyList<string> args) =>
        args.Single(a => a.StartsWith("--user-data-dir=", StringComparison.Ordinal))["--user-data-dir=".Length..];

    /// <summary>ProcessStartInfo.ArgumentList setzt ein Argument mit Leerzeichen als Ganzes in Anführungszeichen.</summary>
    private static string QuoteLikeArgumentList(string argument) => argument.Contains(' ') ? $"\"{argument}\"" : argument;

    /// <summary>Die Zeile für WebView2 setzt nur Werte mit Leerzeichen in Anführungszeichen.</summary>
    private static string QuoteValue(string argument)
    {
        int equals = argument.IndexOf('=');
        return argument.Contains(' ') ? $"{argument[..(equals + 1)]}\"{argument[(equals + 1)..]}\"" : argument;
    }
}
