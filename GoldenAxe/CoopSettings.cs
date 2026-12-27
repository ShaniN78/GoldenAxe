using System;
using System.IO;

namespace GoldenAxe;

/// <summary>Persisted local co-op options. Friendly fire matches the arcade default.</summary>
internal static class CoopSettings
{
    private static readonly string s_file = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeanTheCoder", "GoldenAxe", "coop.txt");
    private static bool s_friendlyFire = Load();

    internal static bool FriendlyFire
    {
        get => s_friendlyFire;
        set
        {
            if (value == s_friendlyFire)
                return;
            s_friendlyFire = value;
            Save();
        }
    }

    internal static bool ToggleFriendlyFire()
    {
        FriendlyFire = !FriendlyFire;
        return FriendlyFire;
    }

    private static bool Load()
    {
        try
        {
            if (File.Exists(s_file) && bool.TryParse(File.ReadAllText(s_file).Trim(), out var value))
                return value;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning(e.Message);
        }
        return true;
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(s_file)!);
            File.WriteAllText(s_file, s_friendlyFire.ToString());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning(e.Message);
        }
    }
}
