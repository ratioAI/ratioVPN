using System.Collections.Generic;
using System.IO;
using System.Media;
using RatioConsole.Core.Sound;

namespace RatioConsole.App.Services;

/// <summary>Spielt die drei Klänge der Oberfläche; die WAV-Daten entstehen einmal beim Start.</summary>
public sealed class SoundBoard
{
    private readonly Dictionary<UiSound, SoundPlayer> _players = new();

    public SoundBoard()
    {
        foreach (var sound in new[] { UiSound.Move, UiSound.Confirm, UiSound.Back })
        {
            var player = new SoundPlayer(new MemoryStream(ToneSynth.Render(sound)));
            player.Load();
            _players[sound] = player;
        }
    }

    public bool Enabled { get; set; } = true;

    public void Play(UiSound sound)
    {
        if (Enabled) _players[sound].Play();
    }
}
