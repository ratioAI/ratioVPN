using RatioConsole.Core.Library;
using RatioConsole.Core.Library.Scanners;

namespace RatioConsole.Tests.Library;

/// <summary>Quellen, die ihre Spiele in der Registry eintragen: GOG, EA app, Ubisoft Connect und Battle.net.</summary>
public class RegistryScannerTests
{
    private const string Uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string Uninstall32 = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string GogGames = @"SOFTWARE\WOW6432Node\GOG.com\Games";
    private const string UbisoftInstalls = @"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs";

    [Fact]
    public void Gog_ReadsRegistry()
    {
        var registry = new FakeRegistry()
            .AddKey(RegistryRoot.LocalMachine, $@"{GogGames}\1423049311",
                ("gameID", "1423049311"), ("gameName", "Cyberpunk 2077"), ("path", @"C:\GOG Games\Cyberpunk 2077"),
                ("exe", @"C:\GOG Games\Cyberpunk 2077\bin\x64\Cyberpunk2077.exe"), ("workingDir", ""), ("launchParam", ""))
            .AddKey(RegistryRoot.LocalMachine, $@"{GogGames}\1207659026",
                ("gameName", "Theme Hospital"), ("path", @"D:\GOG\Theme Hospital"),
                ("exe", @"D:\GOG\Theme Hospital\DOSBOX\DOSBox.exe"), ("workingDir", @"D:\GOG\Theme Hospital\DOSBOX"),
                ("launchParam", "-conf \"..\\dosboxTH.conf\" -conf \"..\\dosboxTH_single.conf\" -noconsole -c \"exit\""))
            .AddKey(RegistryRoot.LocalMachine, $@"{GogGames}\1207658930",
                ("gameName", "Deinstalliert"), ("path", @"C:\GOG Games\Weg"), ("exe", @"C:\GOG Games\Weg\weg.exe"));
        var files = new FakeFileSystem()
            .AddDirectory(@"C:\GOG Games\Cyberpunk 2077\bin\x64")
            .AddDirectory(@"D:\GOG\Theme Hospital\DOSBOX");

        var games = new GogScanner(files, registry).ScanAll(out var problems);

        Assert.Empty(problems);
        Assert.Equal(["gog:1207659026", "gog:1423049311"], games.Select(g => g.Id).Order());
        var cyberpunk = games.Find("gog:1423049311");
        Assert.Equal("Cyberpunk 2077", cyberpunk.Title);
        Assert.Equal(GameSource.Gog, cyberpunk.Source);
        Assert.Equal(LaunchKind.Executable, cyberpunk.Launch.Kind);
        Assert.Equal(@"C:\GOG Games\Cyberpunk 2077\bin\x64\Cyberpunk2077.exe", cyberpunk.Launch.Target);
        Assert.Empty(cyberpunk.Launch.Arguments);
        Assert.Equal(@"C:\GOG Games\Cyberpunk 2077\bin\x64", cyberpunk.Launch.WorkingDirectory);
        Assert.Equal(@"C:\GOG Games\Cyberpunk 2077", cyberpunk.InstallDirectory);

        var hospital = games.Find("gog:1207659026").Launch;
        Assert.Equal([@"-conf", @"..\dosboxTH.conf", "-conf", @"..\dosboxTH_single.conf", "-noconsole", "-c", "exit"], hospital.Arguments);
        Assert.Equal(@"D:\GOG\Theme Hospital\DOSBOX", hospital.WorkingDirectory);
    }

    [Fact]
    public void Gog_MissingExeReported()
    {
        var registry = new FakeRegistry().AddKey(RegistryRoot.LocalMachine, $@"{GogGames}\1", ("gameName", "Ohne Exe"), ("path", @"C:\GOG\x"));
        var files = new FakeFileSystem().AddDirectory(@"C:\GOG\x");

        Assert.Empty(new GogScanner(files, registry).ScanAll(out var problems));
        Assert.Contains("Ohne Exe", Assert.Single(problems).Message);
    }

    [Fact]
    public void Ea_OfferIdFromInstallerData()
    {
        var registry = new FakeRegistry()
            .AddKey(RegistryRoot.LocalMachine, $@"{Uninstall}\{{8D4A2A5B-6B39-4E5C-9E2F-3B0F2E1C4D11}}",
                ("DisplayName", "Battlefield™ 2042"), ("Publisher", "Electronic Arts"),
                ("InstallLocation", @"C:\Program Files\EA Games\Battlefield 2042\"))
            .AddKey(RegistryRoot.LocalMachine, $@"{Uninstall32}\{{1F6D7E3A-0C1B-4B25-8E7D-62A9C3F0B5E4}}",
                ("DisplayName", "Die Sims™ 4"), ("Publisher", "Electronic Arts"), ("InstallLocation", @"D:\EA Games\The Sims 4"))
            .AddKey(RegistryRoot.LocalMachine, $@"{Uninstall}\{{2B9C1D44-7E8F-4A61-B3C2-D5E6F7A8B9C0}}",
                ("DisplayName", "EA app"), ("Publisher", "Electronic Arts"), ("InstallLocation", @"C:\Program Files\Electronic Arts\EA Desktop"))
            .AddKey(RegistryRoot.LocalMachine, $@"{Uninstall}\{{3C0D2E55-8F90-4B72-C4D3-E6F708192A3B}}",
                ("DisplayName", "Need for Speed™ Unbound"), ("Publisher", "Electronic Arts"), ("InstallLocation", @"C:\Program Files\EA Games\NFS Unbound"))
            .AddKey(RegistryRoot.LocalMachine, $@"{Uninstall}\7-Zip", ("DisplayName", "7-Zip"), ("Publisher", "Igor Pavlov"));
        var files = new FakeFileSystem()
            .AddSample(@"C:\Program Files\EA Games\Battlefield 2042\__Installer\installerdata.xml", "EaApp/installerdata.xml")
            .AddSample(@"D:\EA Games\The Sims 4\__Installer\installerdata.xml", "EaApp/installerdata-legacy.xml")
            .AddDirectory(@"C:\Program Files\EA Games\NFS Unbound");

        var games = new EaAppScanner(files, registry).ScanAll(out var problems);

        var battlefield = games.Find("eaapp:origin.ofr.50.0004390");
        Assert.Equal("Battlefield™ 2042", battlefield.Title);
        Assert.Equal(GameSource.EaApp, battlefield.Source);
        Assert.Equal(LaunchTarget.ForUri("origin2://game/launch?offerIds=Origin.OFR.50.0004390&autoDownload=1"), battlefield.Launch);
        Assert.Equal(@"C:\Program Files\EA Games\Battlefield 2042", battlefield.InstallDirectory);
        Assert.Equal("origin2://game/launch?offerIds=SIMS4.OFF.SOLP.0x0000000000030553&autoDownload=1",
            games.Find("eaapp:sims4.off.solp.0x0000000000030553").Launch.Target);
        Assert.Equal(2, games.Count);
        Assert.Contains("Need for Speed", Assert.Single(problems).Message);
    }

    [Fact]
    public void Publishers_SkipSteamOwnUninstallEntries()
    {
        const string bf2042 = @"C:\Program Files (x86)\Steam\steamapps\common\Battlefield 2042";
        const string overwatch = @"C:\Program Files (x86)\Steam\steamapps\common\Overwatch";
        var registry = new FakeRegistry()
            .AddKey(RegistryRoot.LocalMachine, $@"{Uninstall}\Steam App 1517290",
                ("DisplayName", "Battlefield™ 2042"), ("Publisher", "Electronic Arts"), ("InstallLocation", bf2042),
                ("UninstallString", "\"C:\\Program Files (x86)\\Steam\\steam.exe\" steam://uninstall/1517290"))
            .AddKey(RegistryRoot.LocalMachine, $@"{Uninstall32}\Overwatch Steam",
                ("DisplayName", "Overwatch® 2"), ("Publisher", "Blizzard Entertainment"), ("InstallLocation", overwatch),
                ("UninstallString", "\"C:\\Program Files (x86)\\Steam\\steam.exe\" steam://uninstall/2357570"));
        var files = new FakeFileSystem()
            .AddSample($@"{bf2042}\__Installer\installerdata.xml", "EaApp/installerdata.xml")
            .AddDirectory(overwatch);

        Assert.Empty(new EaAppScanner(files, registry).ScanAll(out var eaProblems));
        Assert.Empty(eaProblems);
        Assert.Empty(new BattleNetScanner(files, registry).ScanAll(out var blizzardProblems));
        Assert.Empty(blizzardProblems);
    }

    [Fact]
    public void Ea_InstallerDataWithDtdRejected()
    {
        var registry = new FakeRegistry().AddKey(RegistryRoot.LocalMachine, $@"{Uninstall}\{{X}}",
            ("DisplayName", "Böse"), ("Publisher", "Electronic Arts"), ("InstallLocation", @"C:\EA\Boese"));
        var files = new FakeFileSystem().AddFile(@"C:\EA\Boese\__Installer\installerdata.xml",
            "<?xml version=\"1.0\"?><!DOCTYPE x [<!ENTITY a \"aaaa\">]><game><contentIDs><contentID>&a;</contentID></contentIDs></game>");

        Assert.Empty(new EaAppScanner(files, registry).ScanAll(out var problems));
        Assert.Single(problems);
    }

    [Fact]
    public void Ubisoft_LaunchUri()
    {
        var registry = new FakeRegistry()
            .AddKey(RegistryRoot.LocalMachine, $@"{UbisoftInstalls}\5059",
                ("InstallDir", "C:/Program Files (x86)/Ubisoft/Ubisoft Game Launcher/games/Assassin's Creed Valhalla/"))
            .AddKey(RegistryRoot.LocalMachine, $@"{Uninstall32}\Uplay Install 5059", ("DisplayName", "Assassin's Creed Valhalla"))
            .AddKey(RegistryRoot.LocalMachine, $@"{UbisoftInstalls}\4553", ("InstallDir", "D:/Ubisoft/Anno 1800/"))
            .AddKey(RegistryRoot.LocalMachine, $@"{UbisoftInstalls}\720", ("InstallDir", "E:/Ubisoft/Weg/"));
        var files = new FakeFileSystem()
            .AddDirectory(@"C:\Program Files (x86)\Ubisoft\Ubisoft Game Launcher\games\Assassin's Creed Valhalla")
            .AddDirectory(@"D:\Ubisoft\Anno 1800");

        var games = new UbisoftScanner(files, registry).ScanAll(out var problems);

        Assert.Empty(problems);
        Assert.Equal(2, games.Count);
        var valhalla = games.Find("ubisoft:5059");
        Assert.Equal("Assassin's Creed Valhalla", valhalla.Title);
        Assert.Equal(GameSource.Ubisoft, valhalla.Source);
        Assert.Equal(LaunchTarget.ForUri("uplay://launch/5059/0"), valhalla.Launch);
        Assert.Equal(@"C:\Program Files (x86)\Ubisoft\Ubisoft Game Launcher\games\Assassin's Creed Valhalla", valhalla.InstallDirectory);
        Assert.Equal("Anno 1800", games.Find("ubisoft:4553").Title);
    }

    [Fact]
    public void BattleNet_ProductCodeFromUid()
    {
        const string uninstaller = "\"C:\\ProgramData\\Battle.net\\Agent\\Blizzard Uninstaller Files\\Blizzard Uninstaller.exe\"";
        var registry = new FakeRegistry()
            .AddKey(RegistryRoot.LocalMachine, $@"{Uninstall32}\Overwatch",
                ("DisplayName", "Overwatch"), ("Publisher", "Blizzard Entertainment"), ("InstallLocation", @"C:\Program Files (x86)\Overwatch"),
                ("UninstallString", $"{uninstaller} --lang=deDE --uid=prometheus --displayname=\"Overwatch\""))
            .AddKey(RegistryRoot.LocalMachine, $@"{Uninstall32}\World of Warcraft",
                ("DisplayName", "World of Warcraft"), ("Publisher", "Blizzard Entertainment"), ("InstallLocation", @"D:\World of Warcraft"),
                ("UninstallString", $"{uninstaller} --lang=deDE --uid=wow_dede --displayname=\"World of Warcraft\""))
            .AddKey(RegistryRoot.LocalMachine, $@"{Uninstall32}\Hearthstone",
                ("DisplayName", "Hearthstone"), ("Publisher", "Blizzard Entertainment"), ("InstallLocation", @"C:\Program Files (x86)\Hearthstone"),
                ("UninstallString", $"{uninstaller} --lang=deDE --uid=hs_beta --displayname=\"Hearthstone\""))
            .AddKey(RegistryRoot.LocalMachine, $@"{Uninstall32}\Neues Spiel",
                ("DisplayName", "Neues Spiel"), ("Publisher", "Blizzard Entertainment"), ("InstallLocation", @"C:\Program Files (x86)\Neu"),
                ("UninstallString", $"{uninstaller} --lang=deDE --uid=unbekannt --displayname=\"Neues Spiel\""))
            .AddKey(RegistryRoot.LocalMachine, $@"{Uninstall32}\Battle.net",
                ("DisplayName", "Battle.net"), ("Publisher", "Blizzard Entertainment"), ("InstallLocation", @"C:\Program Files (x86)\Battle.net"),
                ("UninstallString", $"{uninstaller} --lang=deDE --uid=battle.net --displayname=\"Battle.net\""));
        var files = new FakeFileSystem()
            .AddDirectory(@"C:\Program Files (x86)\Overwatch")
            .AddDirectory(@"D:\World of Warcraft")
            .AddDirectory(@"C:\Program Files (x86)\Hearthstone")
            .AddDirectory(@"C:\Program Files (x86)\Neu");

        var games = new BattleNetScanner(files, registry).ScanAll(out var problems);

        Assert.Equal(["battlenet:hs_beta", "battlenet:prometheus", "battlenet:wow"], games.Select(g => g.Id).Order());
        var overwatch = games.Find("battlenet:prometheus");
        Assert.Equal(LaunchTarget.ForUri("battlenet://Pro"), overwatch.Launch);
        Assert.Equal(GameSource.BattleNet, overwatch.Source);
        Assert.Equal(@"C:\Program Files (x86)\Overwatch", overwatch.InstallDirectory);
        Assert.Equal("battlenet://WoW", games.Find("battlenet:wow").Launch.Target);
        Assert.Equal("battlenet://WTCG", games.Find("battlenet:hs_beta").Launch.Target);
        Assert.Contains("Neues Spiel", Assert.Single(problems).Message);
    }
}
