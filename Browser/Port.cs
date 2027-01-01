using System;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices.JavaScript;
using Avalonia.Input;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("browser")]

namespace GoldenAxe;

internal static partial class Port
{
    static Campaign game;
    static readonly int[] pixels = GC.AllocateArray<int>(320 * 224, pinned: true);
    public static void Main() { }
    [JSImport("store", "host")] internal static partial void Store(string name, string value);
    [JSExport]
    public static void Start(string save, string hero)
    {
        using var data = typeof(Port).Assembly.GetManifestResourceStream("data.zip");
        ZipFile.ExtractToDirectory(data, ArcadeData.AssetDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(SaveGameStore.DefaultFile)!);
        if (save.Length > 0) File.WriteAllText(SaveGameStore.DefaultFile, save);
        if (hero.Length > 0) File.WriteAllText(Path.Combine(Path.GetDirectoryName(SaveGameStore.DefaultFile)!, "hero.txt"), hero);
        game = new Campaign(true);
    }
    [JSExport]
    public static void Input(string name, bool down)
    {
        game.SetKey(Enum.Parse<Key>(name), down);
        if (name == "F5" && down && File.Exists(SaveGameStore.DefaultFile))
            Store("save", File.ReadAllText(SaveGameStore.DefaultFile));
    }
    [JSExport] public static void Clear() => game.ClearInput();
    [JSExport]
    public static unsafe int Tick(double dt)
    {
        var before = HeroPreference.Selected;
        game.Update(dt);
        if (before != HeroPreference.Selected) Store("hero", HeroPreference.Selected.ToString());
        game.CopyFrame(pixels);
        fixed (int* p = pixels) return (int)p;
    }
}
internal sealed partial class ArcadeAudio : IDisposable
{
    int track;
    float gain;
    public static ArcadeAudio TryOpen() => new();
    [JSImport("effect", "host")] static partial void Effect(int id, double pan, double volume);
    [JSImport("music", "host")] static partial void Music(int id, double volume, double start, double end);
    [JSImport("pause", "host")] internal static partial void Pause(bool paused);
    public void SetPaused(bool paused) => Pause(paused);
    public void Play(ArcadeSound id, float pan) => Play(id, pan, 1);
    public void Play(ArcadeSound id, float pan, float volume) => Effect((int)id, pan, volume * 0.8);
    internal void PlayAirstrike(AirstrikeCue cue, float pan, int level)
    {
        _ = cue;
        _ = pan;
        _ = level;
    }
    public void Update(int requested, double elapsed, float sceneGain)
    {
        track = ArcadeMusic.Advance(track, requested, elapsed, sceneGain, ref gain);
        var (start, end) = ArcadeMusic.Loop(track);
        Music(track, ArcadeMusic.Volume * gain, start, end);
    }
    public void Dispose() => Music(0, 0, 0, 0);
}
