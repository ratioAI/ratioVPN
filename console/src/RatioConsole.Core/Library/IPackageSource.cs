namespace RatioConsole.Core.Library;

/// <summary>Installierte Store-Pakete des Benutzers; die App liest sie über WinRT, die Tests geben eine Liste vor.</summary>
public interface IPackageSource
{
    IReadOnlyList<InstalledPackage> GetPackages();
}

public sealed record InstalledPackage(string FamilyName, string InstallLocation);
