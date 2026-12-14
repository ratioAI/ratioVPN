using System.Text.Json;
using RatioConsole.Core.Browser;
using RatioConsole.Core.Input;

namespace RatioConsole.Tests.Browser;

public class PageInputTests
{
    [Theory]
    [InlineData("""{"type":"textfocus","active":true,"password":false}""", true, false)]
    [InlineData("""{"type":"textfocus","active":false,"password":true}""", false, true)]
    public void PageMessage_ReadsTextFocus(string json, bool isActive, bool isPassword)
    {
        Assert.Equal(new TextFocusMessage(isActive, isPassword), PageScripts.ReadTextFocus(json));
    }

    [Theory]
    [InlineData("""{"type":"other","active":true,"password":false}""")]
    [InlineData("""{"type":"textfocus","active":"ja","password":false}""")]
    [InlineData("""["textfocus"]""")]
    [InlineData("kein json")]
    public void PageMessage_IgnoresAnythingElse(string json)
    {
        Assert.Null(PageScripts.ReadTextFocus(json));
    }

    [Fact]
    public void PageMessage_ReadsFilePickerReport()
    {
        Assert.True(PageScripts.IsFilePickerBlocked("""{"type":"filepicker"}"""));
        Assert.Null(PageScripts.ReadTextFocus("""{"type":"filepicker"}"""));
    }

    [Theory]
    [InlineData("""{"type":"textfocus","active":true,"password":false}""")]
    [InlineData("""{"type":7}""")]
    [InlineData("""["filepicker"]""")]
    [InlineData("kein json")]
    public void PageMessage_OnlyFilePickerReportCounts(string json)
    {
        Assert.False(PageScripts.IsFilePickerBlocked(json));
    }

    [Fact]
    public void DevTools_InsertTextIsJsonEscaped()
    {
        var parameters = JsonDocument.Parse(DevToolsInput.InsertTextParameters("Grüße \"Käse\"\n")).RootElement;

        Assert.Equal("Grüße \"Käse\"\n", parameters.GetProperty("text").GetString());
    }

    [Fact]
    public void DevTools_EnterTypesCarriageReturn()
    {
        var events = DevToolsInput.KeyParameters(PageKey.Enter).Select(e => JsonDocument.Parse(e).RootElement).ToList();

        Assert.Equal(["keyDown", "keyUp"], events.Select(e => e.GetProperty("type").GetString()));
        Assert.Equal("\r", events[0].GetProperty("text").GetString());
        Assert.Equal(13, events[0].GetProperty("windowsVirtualKeyCode").GetInt32());
        Assert.False(events[1].TryGetProperty("text", out _));
    }

    [Fact]
    public void DevTools_ArrowsAreRawKeys()
    {
        var down = JsonDocument.Parse(DevToolsInput.KeyParameters(PageKey.Down)[0]).RootElement;

        Assert.Equal("rawKeyDown", down.GetProperty("type").GetString());
        Assert.Equal("ArrowDown", down.GetProperty("key").GetString());
        Assert.Equal(40, down.GetProperty("windowsVirtualKeyCode").GetInt32());
    }

    [Theory]
    [InlineData(TextKey.Backspace, PageKey.Backspace)]
    [InlineData(TextKey.Enter, PageKey.Enter)]
    [InlineData(TextKey.Left, PageKey.Left)]
    [InlineData(TextKey.Right, PageKey.Right)]
    [InlineData(TextKey.Tab, PageKey.Tab)]
    public void DevTools_MapsTextKeys(TextKey key, PageKey expected)
    {
        Assert.Equal(expected, DevToolsInput.ToPageKey(key));
    }
}

public class ProxyArgumentsTests
{
    [Fact]
    public void Proxy_ArgumentsMatchTheSpec()
    {
        Assert.Equal(
            "--proxy-server=socks5://127.0.0.1:51234 --host-resolver-rules=\"MAP * ~NOTFOUND , EXCLUDE 127.0.0.1\" --force-webrtc-ip-handling-policy=disable_non_proxied_udp",
            ProxyArguments.ForPort(51234));
        Assert.Throws<ArgumentOutOfRangeException>(() => ProxyArguments.ForPort(0));
    }
}
