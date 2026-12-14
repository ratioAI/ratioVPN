using System.Collections.Generic;
using System.Threading.Tasks;

namespace RatioConsole.App.Services;

public sealed record BluetoothCandidate(string Id, string Name);

/// <summary>Bluetooth-Geräte in Kopplungsbereitschaft finden und koppeln (Einstellungen → Controller).</summary>
public interface IBluetoothPairing
{
    /// <summary>Noch nicht gekoppelte Geräte in Reichweite; leer bei Fehlern. Wirft nie.</summary>
    Task<IReadOnlyList<BluetoothCandidate>> FindUnpairedAsync();

    /// <returns>true, wenn das Gerät danach gekoppelt ist. Wirft nie.</returns>
    Task<bool> PairAsync(BluetoothCandidate device);
}
