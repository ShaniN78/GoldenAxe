using System;
using System.Collections.Generic;
using System.Linq;

namespace GoldenAxe;

internal readonly record struct Live3DDepthBand(
    ActorSnapshot Actor,
    int Group,
    float FarNdc,
    float NearNdc,
    float FarCpu,
    float NearCpu);

/// <summary>
/// Back-to-front arcade lane order plus non-overlapping depth bands.
/// Smaller ground Z is farther from the camera. Lying corpses occupy the background bands.
/// </summary>
internal static class Live3DDepth
{
    public const float LocalExtent = 56f;
    /// <summary>Keep bands inside the clip volume so float rounding cannot discard triangles at ±1.</summary>
    public const float NdcMargin = 0.98f;

    public static List<Live3DDepthBand> AssignBands(IReadOnlyList<ActorSnapshot> actors)
    {
        var groups = BuildGroups(actors);
        groups.Sort(CompareGroups);
        var bands = new List<Live3DDepthBand>(actors.Count);
        var count = Math.Max(1, groups.Count);
        for (var i = 0; i < groups.Count; i++)
        {
            var farNdc = NdcMargin - i * (2f * NdcMargin / count);
            var nearNdc = NdcMargin - (i + 1) * (2f * NdcMargin / count);
            var farCpu = i / (float)count;
            var nearCpu = (i + 1) / (float)count;
            foreach (var actor in groups[i])
                bands.Add(new Live3DDepthBand(actor, i, farNdc, nearNdc, farCpu, nearCpu));
        }
        return bands;
    }

    public static List<ActorSnapshot> BackToFront(IReadOnlyList<ActorSnapshot> actors) =>
        AssignBands(actors).Select(b => b.Actor).ToList();

    public static Live3DDepthBand BandFor(IReadOnlyList<Live3DDepthBand> bands, int actorId)
    {
        foreach (var band in bands)
        {
            if (band.Actor.Id == actorId)
                return band;
        }
        return new Live3DDepthBand(default, 0, NdcMargin, -NdcMargin, 0f, 1f);
    }

    /// <summary>GPU: smaller NDC Z is closer. Local +Z toward the camera maps toward the near edge of the band.</summary>
    public static float GpuNdc(Live3DDepthBand band, float worldZ, float actorZ)
    {
        var t = LocalT(worldZ, actorZ);
        return band.FarNdc + (band.NearNdc - band.FarNdc) * t;
    }

    /// <summary>CPU: larger depth wins. Local +Z toward the camera maps toward the near edge of the band.</summary>
    public static float CpuDepth(Live3DDepthBand band, float worldZ, float actorZ)
    {
        var t = LocalT(worldZ, actorZ);
        return band.FarCpu + (band.NearCpu - band.FarCpu) * t;
    }

    public static float LocalT(float worldZ, float actorZ)
    {
        var local = Math.Clamp((worldZ - actorZ) / LocalExtent, -1f, 1f);
        return (local + 1f) * 0.5f;
    }

    private static List<List<ActorSnapshot>> BuildGroups(IReadOnlyList<ActorSnapshot> actors)
    {
        var remaining = actors.ToList();
        var groups = new List<List<ActorSnapshot>>();
        var ridersByMount = remaining.Where(a => a.Mounted && a.MountId != 0)
            .GroupBy(a => a.MountId)
            .ToDictionary(g => g.Key, g => g.ToList());

        foreach (var actor in remaining)
        {
            if (actor.Mounted)
                continue;
            var group = new List<ActorSnapshot> { actor };
            if (ridersByMount.TryGetValue(actor.Id, out var riders))
                group.AddRange(riders);
            groups.Add(group);
        }

        foreach (var rider in remaining.Where(a => a.Mounted))
        {
            if (groups.Any(g => g.Any(a => a.Id == rider.Id)))
                continue;
            groups.Add([rider]);
        }

        return groups;
    }

    private static int CompareGroups(List<ActorSnapshot> a, List<ActorSnapshot> b)
    {
        var lyingA = a.All(Live3DDefeat.IsLying) ? 0 : 1;
        var lyingB = b.All(Live3DDefeat.IsLying) ? 0 : 1;
        var lying = lyingA.CompareTo(lyingB);
        if (lying != 0)
            return lying;
        var z = GroupZ(a).CompareTo(GroupZ(b));
        if (z != 0)
            return z;
        return GroupY(b).CompareTo(GroupY(a));
    }

    private static double GroupZ(List<ActorSnapshot> group) => group.Min(a => a.Z);

    private static double GroupY(List<ActorSnapshot> group) => group.Max(a => a.Y);
}
