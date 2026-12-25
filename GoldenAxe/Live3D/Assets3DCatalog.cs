using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using DTC.Core.Extensions;

namespace GoldenAxe;

internal sealed class Actor3DBinding
{
    public ActorKind Kind { get; init; }
    public string Hero { get; init; }
    public int? Palette { get; init; }
    public string Model { get; init; }
    public string Weapon { get; init; }
    public string Shield { get; init; }
    public float Height { get; init; }
    public float[] Tint { get; init; } = [1, 1, 1];
    public bool PaletteTint { get; init; }
    public Dictionary<int, float[]> Palettes { get; init; } = new();
    public HashSet<int> StonePalettes { get; init; } = [];
}

/// <summary>Loads Assets/3D/manifest.json and caches lookups. Disk is not touched every frame.</summary>
internal sealed class Assets3DCatalog
{
    private static readonly long ReloadIntervalTicks = Stopwatch.Frequency * 7 / 4;
    private readonly string[] m_roots;
    private List<Actor3DBinding> m_actors = [];
    private long m_nextDiskCheck;
    private long m_manifestStamp = long.MinValue;

    public Assets3DCatalog(IReadOnlyList<string> roots)
    {
        var list = new List<string>();
        if (roots != null)
        {
            foreach (var root in roots)
            {
                if (!string.IsNullOrWhiteSpace(root))
                    list.Add(root);
            }
        }
        m_roots = list.ToArray();
        ReloadManifest(force: true);
    }

    public static Assets3DCatalog CreateDefault()
    {
        var roots = new List<string>();
        var local = TryLocalDirectory();
        if (local != null)
            roots.Add(local);
        roots.Add(Path.Combine(AppContext.BaseDirectory, "Assets", "3D"));
        roots.Add(Path.Combine(AppContext.BaseDirectory, "Assets", "GoldenAxe", "3D"));
        return new Assets3DCatalog(roots);
    }

    public IReadOnlyList<Actor3DBinding> Actors
    {
        get
        {
            MaybeReload();
            return m_actors;
        }
    }

    public Actor3DBinding TryBind(ActorKind kind, int palette, string hero = null)
    {
        MaybeReload();
        Actor3DBinding fallback = null;
        foreach (var actor in m_actors)
        {
            if (actor.Kind != kind)
                continue;
            if (!string.IsNullOrEmpty(actor.Hero) && !string.Equals(actor.Hero, hero, StringComparison.OrdinalIgnoreCase))
                continue;
            if (actor.Palette is int required && required != palette)
            {
                fallback ??= actor;
                continue;
            }
            return actor;
        }
        return fallback;
    }

    public string TryResolveModel(string relative)
    {
        foreach (var path in CandidatePaths(relative))
            return path;
        return null;
    }

    // The model cache retains decoded data. Keeping every GLB as well costs
    // another copy of all embedded images and geometry for the game's lifetime.
    internal IEnumerable<string> CandidatePaths(string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative)
            || relative.Contains("..", StringComparison.Ordinal))
            yield break;
        foreach (var root in m_roots)
        {
            var path = Path.Combine(root, relative);
            if (File.Exists(path))
                yield return path;
        }
    }

    public byte[] TryReadModel(string relative)
    {
        foreach (var path in CandidatePaths(relative))
        {
            try { return File.ReadAllBytes(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Debug.WriteLine($"Skipping unreadable model {path}: {ex.Message}");
            }
        }
        return null;
    }

    public float[] TintFor(Actor3DBinding binding, int palette, bool stone = false)
    {
        if (binding == null)
            return [1, 1, 1];
        if (stone || binding.StonePalettes.Contains(palette))
            return [0.62f, 0.60f, 0.56f];
        if (binding.PaletteTint && binding.Palettes.TryGetValue(palette, out var tint))
            return tint;
        return binding.Tint ?? [1, 1, 1];
    }

    public bool IsStone(Actor3DBinding binding, int palette, FighterState state) =>
        state == FighterState.Petrified || (binding != null && binding.StonePalettes.Contains(palette));

    public float HeightFor(string relative)
    {
        MaybeReload();
        foreach (var actor in m_actors)
        {
            if (string.Equals(actor.Model, relative, StringComparison.OrdinalIgnoreCase) && actor.Height > 0)
                return actor.Height;
        }
        return 0;
    }

    private void MaybeReload()
    {
        var now = Stopwatch.GetTimestamp();
        if (now < m_nextDiskCheck)
            return;
        m_nextDiskCheck = now + ReloadIntervalTicks;
        ReloadManifest(force: false);
    }

    private void ReloadManifest(bool force)
    {
        foreach (var root in m_roots)
        {
            var path = Path.Combine(root, "manifest.json");
            if (!File.Exists(path))
                continue;
            try
            {
                var stamp = File.GetLastWriteTimeUtc(path).Ticks;
                if (!force && stamp == m_manifestStamp)
                    return;
                var actors = Parse(File.ReadAllText(path));
                if (actors.Count == 0)
                    continue;
                m_actors = actors;
                m_manifestStamp = stamp;
                return;
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException
                                       or InvalidOperationException or KeyNotFoundException or FormatException)
            {
                Debug.WriteLine($"Skipping invalid manifest {path}: {ex.Message}");
            }
        }
    }

    internal static List<Actor3DBinding> Parse(string json)
    {
        var list = new List<Actor3DBinding>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("actors", out var actors))
            return list;
        foreach (var item in actors.EnumerateArray())
        {
            if (!Enum.TryParse<ActorKind>(item.GetProperty("kind").GetString(), out var kind))
                continue;
            var palettes = new Dictionary<int, float[]>();
            if (item.TryGetProperty("palettes", out var paletteMap))
            {
                foreach (var prop in paletteMap.EnumerateObject())
                {
                    if (int.TryParse(prop.Name, out var key))
                        palettes[key] = ReadTint(prop.Value);
                }
            }
            var stones = new HashSet<int>();
            if (item.TryGetProperty("stonePalettes", out var stoneList))
            {
                foreach (var stone in stoneList.EnumerateArray())
                    stones.Add(stone.GetInt32());
            }
            list.Add(new Actor3DBinding
            {
                Kind = kind,
                Hero = item.TryGetProperty("hero", out var hero) ? hero.GetString() : null,
                Palette = item.TryGetProperty("palette", out var palette) ? palette.GetInt32() : null,
                Model = item.GetProperty("model").GetString(),
                Weapon = item.TryGetProperty("weapon", out var weapon) ? weapon.GetString() : null,
                Shield = item.TryGetProperty("shield", out var shield) ? shield.GetString() : null,
                Height = item.TryGetProperty("height", out var height) ? height.GetSingle() : 0,
                Tint = item.TryGetProperty("tint", out var tint) ? ReadTint(tint) : [1, 1, 1],
                PaletteTint = item.TryGetProperty("paletteTint", out var flag) && flag.GetBoolean(),
                Palettes = palettes,
                StonePalettes = stones
            });
        }
        return list;
    }

    private static float[] ReadTint(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Array)
            return [1, 1, 1];
        var tint = new float[3];
        var i = 0;
        foreach (var c in value.EnumerateArray())
        {
            if (i >= 3)
                break;
            tint[i++] = c.GetSingle();
        }
        return tint;
    }

    private static string TryLocalDirectory()
    {
        try
        {
            var entry = Assembly.GetEntryAssembly();
            if (entry == null)
                return null;
            return Path.Combine(entry.GetAppSettingsPath().FullName, "GoldenAxe", "3D");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }
}
