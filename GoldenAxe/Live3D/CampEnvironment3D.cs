using System;
using System.Collections.Generic;
using System.Linq;

namespace GoldenAxe;

internal enum CampPropKind : byte
{
    Ground,
    Tree,
    Boulder,
    Cliff,
    FallenLog,
    Bedroll
}

internal readonly record struct CampInstance(
    CampPropKind Kind,
    float X, float Z, float Y,
    float Scale,
    float Yaw,
    int Id);

/// <summary>
/// Night-camp bonus stage full-3D layout. Reads arcade camp rest, fire and walk-lane
/// coordinates and never writes gameplay positions back.
/// </summary>
internal static class CampEnvironment3D
{
    public const float ArcadeUnitsPerMeter = Stage1Environment3D.ArcadeUnitsPerMeter;
    public const float GroundTileMeters = Stage1Environment3D.GroundTileMeters;
    public const float GroundTileArcade = GroundTileMeters * ArcadeUnitsPerMeter;
    public const float GroundTileDepthMeters = 6.4f;
    public const float GroundTileDepthArcade = GroundTileDepthMeters * ArcadeUnitsPerMeter;
    public const float WalkSurfaceMeters = Stage1Environment3D.WalkSurfaceMeters;
    public const float WildernessWalkMeshZ = Stage1Environment3D.WildernessWalkMeshZ;
    /// <summary>
    /// Extra arcade Z that pushes the wilderness tile toward the camera so the dirt
    /// covers the locked 224-line camp viewport, including Area 0.
    /// </summary>
    public const float GroundFrontPadArcade = 32f;
    public const float GroundMeshFrontMeters = 3.0f;
    public const float GroundMeshBackMeters = 3.4f;
    public const float GroundMeshHalfWidthMeters = 4.0f;
    public const float TreeScale = 0.20f;
    public const float BoulderScale = 0.24f;
    public const float CliffScale = 0.62f;
    public const float FallenLogScale = 1f;
    public const float BedrollScale = 1f;
    public const float BedrollHalfLengthArcade = 0.9512f * ArcadeUnitsPerMeter * BedrollScale;
    public const float BedrollHalfDepthArcade = 0.6613f * ArcadeUnitsPerMeter * BedrollScale;
    /// <summary>
    /// Mesh length runs along local +X. Yaw 0 keeps that axis left-to-right on screen,
    /// matching the sleeping hero: pillow on the left under the head, boots on the right.
    /// </summary>
    public const float BedrollYaw = 0f;
    public const float BedrollOffsetX = 4.4f;
    /// <summary>
    /// Arcade Z that places the mat under the sleeper on screen. The hero camera lifts the
    /// lying body, while the bedroll uses the oblique ground projection, so world-Z centering
    /// alone leaves the hero on the far edge of the mat.
    /// </summary>
    public const float BedrollOffsetZ = -21.3f;
    public const float BedrollPillowLocalX = -0.72f;
    public const float BedrollFootLocalX = 0.72f;
    public const float SleepLiftArcade = 10f;
    public const float CampfireLightRadius = 196f;
    public const float CampfireLightIntensity = 1.78f;
    public const int MaxInstances = 80;
    public const string GroundModel = "environment/stage1/stage1_ground_wilderness.glb";
    public const string TreeModel = "environment/stage1/stage1_tree_gnarled.glb";
    public const string BoulderModel = "environment/stage1/stage1_boulder_cluster.glb";
    public const string CliffModel = "environment/stage1/cliff_wall_rock.glb";
    public const string FallenLogModel = "environment/camp/camp_fallen_log.glb";
    public const string BedrollModel = "environment/camp/camp_bedroll.glb";

    public static bool Enabled { get; set; } = true;

    public static readonly StageLighting NightMood = new(
        0.22f, 0.24f, 0.34f, 0.58f, 0.66f, 0.90f, -0.22f, 0.72f, -0.58f,
        0.52f, 0.62f, 0.88f, 0.28f, 0.92f, 0.96f, 1.08f, 0.28f, true, false);

    public static bool IsCamp(Game game) => game != null && game.IsCamp;

    public static bool IsCamp(SceneSnapshot snapshot) => snapshot != null && snapshot.IsCamp;

    public static bool IsActive(SceneSnapshot snapshot) =>
        Enabled && IsCamp(snapshot);

    public static bool IsActive(Game game) =>
        Enabled && IsCamp(game);

    public static StageLighting? MoodFor(Game game) =>
        IsActive(game) ? NightMood : null;

    public static float InstanceOriginY(float floorY) =>
        floorY + WalkSurfaceMeters * ArcadeUnitsPerMeter;

    public static string ModelPath(CampPropKind kind) => kind switch
    {
        CampPropKind.Ground => GroundModel,
        CampPropKind.Tree => TreeModel,
        CampPropKind.Boulder => BoulderModel,
        CampPropKind.Cliff => CliffModel,
        CampPropKind.FallenLog => FallenLogModel,
        CampPropKind.Bedroll => BedrollModel,
        _ => null
    };

    public static float HalfWidth(in CampInstance instance)
    {
        if (instance.Kind == CampPropKind.Bedroll)
        {
            BedrollWorldBounds(instance, out var minX, out var maxX, out _, out _);
            return (maxX - minX) * 0.5f;
        }
        var meters = instance.Kind switch
        {
            CampPropKind.Ground => 4.0f,
            CampPropKind.Tree => 2.6f,
            CampPropKind.Boulder => 2.0f,
            CampPropKind.Cliff => 1.05f,
            CampPropKind.FallenLog => 1.30f,
            _ => 1.5f
        };
        return meters * ArcadeUnitsPerMeter * instance.Scale;
    }

    public static float HalfDepth(in CampInstance instance)
    {
        if (instance.Kind == CampPropKind.Bedroll)
        {
            BedrollWorldBounds(instance, out _, out _, out var minZ, out var maxZ);
            return (maxZ - minZ) * 0.5f;
        }
        var meters = instance.Kind switch
        {
            CampPropKind.Ground => 3.2f,
            CampPropKind.Tree => 2.4f,
            CampPropKind.Boulder => 1.2f,
            CampPropKind.Cliff => 0.32f,
            CampPropKind.FallenLog => 0.40f,
            _ => 1f
        };
        return meters * ArcadeUnitsPerMeter * instance.Scale;
    }

    public static void BedrollWorldBounds(in CampInstance bed, out float minX, out float maxX, out float minZ, out float maxZ)
    {
        minX = float.PositiveInfinity;
        maxX = float.NegativeInfinity;
        minZ = float.PositiveInfinity;
        maxZ = float.NegativeInfinity;
        var hx = 0.9512f * ArcadeUnitsPerMeter * bed.Scale;
        var hz = 0.6613f * ArcadeUnitsPerMeter * bed.Scale;
        var c = MathF.Cos(bed.Yaw);
        var s = MathF.Sin(bed.Yaw);
        ReadOnlySpan<float> xs = [-hx, hx, hx, -hx];
        ReadOnlySpan<float> zs = [-hz, -hz, hz, hz];
        for (var i = 0; i < 4; i++)
        {
            var lx = xs[i] * c + zs[i] * s;
            var lz = -xs[i] * s + zs[i] * c;
            minX = Math.Min(minX, bed.X + lx);
            maxX = Math.Max(maxX, bed.X + lx);
            minZ = Math.Min(minZ, bed.Z + lz);
            maxZ = Math.Max(maxZ, bed.Z + lz);
        }
    }

    public static void BedrollPillowAndFoot(in CampInstance bed, out float pillowX, out float footX)
    {
        pillowX = BedrollLocalX(bed, BedrollPillowLocalX);
        footX = BedrollLocalX(bed, BedrollFootLocalX);
    }

    private static float BedrollLocalX(in CampInstance bed, float localXMeters)
    {
        var x = localXMeters * ArcadeUnitsPerMeter * bed.Scale;
        return bed.X + x * MathF.Cos(bed.Yaw);
    }

    public static void RestPose(Game game, out float restX, out float restZ, out float floor)
    {
        if (game?.Camp != null)
        {
            restX = (float)game.Camp.RestX;
            restZ = (float)game.Camp.RestZ;
            floor = (float)game.Camp.RestY;
            return;
        }
        if (game?.Hero != null)
        {
            restX = (float)game.Hero.X;
            restZ = (float)game.Hero.Z;
            floor = (float)game.Hero.Y;
            return;
        }
        restX = 5460;
        restZ = 4200;
        floor = Stage1Environment3D.FloorY;
    }

    public static float FloorY(Game game)
    {
        RestPose(game, out _, out _, out var floor);
        return floor;
    }

    public static void WalkBounds(Game game, out float minX, out float maxX, out float minZ, out float maxZ)
    {
        minX = float.PositiveInfinity;
        maxX = float.NegativeInfinity;
        minZ = float.PositiveInfinity;
        maxZ = float.NegativeInfinity;
        if (game?.Hero == null && game?.Camp == null)
        {
            minX = 5200; maxX = 5640; minZ = 4100; maxZ = 4300;
            return;
        }

        RestPose(game, out var restX, out var restZ, out var floor);
        for (var z = 3976.0; z <= 4400; z += 2)
        {
            if (Math.Abs(game.Ground(restX, z) - floor) < 0.5)
            {
                minZ = Math.Min(minZ, (float)z);
                maxZ = Math.Max(maxZ, (float)z);
            }
        }
        for (var x = restX - 280; x <= restX + 280; x += 4)
        {
            if (Math.Abs(game.Ground(x, restZ) - floor) < 0.5)
            {
                minX = Math.Min(minX, (float)x);
                maxX = Math.Max(maxX, (float)x);
            }
        }
        if (float.IsInfinity(minX) || float.IsInfinity(minZ))
        {
            minX = restX - 180;
            maxX = restX + 180;
            minZ = restZ - 60;
            maxZ = restZ + 80;
        }
    }

    public static bool OverlapsWalkable(in CampInstance instance, float minX, float maxX, float minZ, float maxZ)
    {
        var hw = HalfWidth(instance);
        var hd = HalfDepth(instance);
        return instance.X + hw > minX && instance.X - hw < maxX
            && instance.Z + hd > minZ && instance.Z - hd < maxZ;
    }

    public static CampInstance[] BuildLayout(Game game)
    {
        if (game?.Hero == null && game?.Camp == null)
            return [];
        WalkBounds(game, out var minX, out var maxX, out var minZ, out var maxZ);
        RestPose(game, out var restX, out var restZ, out var floor);
        var originY = InstanceOriginY(floor);
        var list = new List<CampInstance>(MaxInstances);

        var tile = GroundTileArcade;
        // One wilderness row, matching Stage 1. Extra Z rows would plant each tile's back
        // rock wall across the playable clearing. GroundFrontPadArcade keeps the dirt
        // under the locked camp camera covering the bottom of the 224-line viewport.
        var groundZ = restZ - WildernessWalkMeshZ * ArcadeUnitsPerMeter + GroundFrontPadArcade;
        var firstX = Math.Min(minX, 5280f) - tile;
        var lastX = Math.Max(maxX, 5660f) + tile;
        var id = 0;
        for (var x = firstX; x <= lastX + 1f; x += tile)
            list.Add(new CampInstance(CampPropKind.Ground, x, groundZ, originY, 1f, 0f, id++));

        var sleepX = restX + CampScene3D.SleepOffsetX;
        var sleepZ = restZ + CampScene3D.SleepOffsetZ;
        list.Add(new CampInstance(CampPropKind.Bedroll, sleepX + BedrollOffsetX, sleepZ + BedrollOffsetZ,
            floor, BedrollScale, BedrollYaw, id++));

        float[] treeX = [minX - 36, minX + 48, restX - 70, restX + 86, maxX - 40, maxX + 28, restX - 150, restX + 160];
        float[] treeZ = [minZ - 28, minZ - 32, minZ - 26, minZ - 30, minZ - 27, minZ - 34, maxZ + 42, maxZ + 46];
        for (var i = 0; i < treeX.Length; i++)
            TryAddFraming(list, CampPropKind.Tree, treeX[i], treeZ[i], floor, TreeScale + (i % 3) * 0.008f,
                (i * 2.4f) % MathF.Tau, id++, minX, maxX, minZ, maxZ);

        float[] boulderX = [minX - 18, restX - 118, restX + 132, maxX + 8, minX + 20, maxX - 24];
        float[] boulderZ = [minZ - 22, minZ - 20, minZ - 21, minZ - 24, maxZ + 28, maxZ + 30];
        for (var i = 0; i < boulderX.Length; i++)
            TryAddFraming(list, CampPropKind.Boulder, boulderX[i], boulderZ[i], floor, BoulderScale + (i % 2) * 0.015f,
                (i * 1.73f) % MathF.Tau, id++, minX, maxX, minZ, maxZ);

        var cliffZ = minZ - 48f;
        for (var x = minX - 40; x <= maxX + 40; x += 52f)
            TryAddFraming(list, CampPropKind.Cliff, x, cliffZ, floor, CliffScale, 0f, id++, minX, maxX, minZ, maxZ);

        TryAddFraming(list, CampPropKind.FallenLog, restX - 168f, minZ - 26f, floor, FallenLogScale, 0.22f, id++,
            minX, maxX, minZ, maxZ);
        TryAddFraming(list, CampPropKind.FallenLog, restX + 150f, maxZ + 34f, floor, FallenLogScale * 0.92f, -0.35f, id,
            minX, maxX, minZ, maxZ);

        return list.ToArray();
    }

    public static int CollectVisible(Game game, Span<CampInstance> destination)
    {
        var layout = BuildLayout(game);
        var count = Math.Min(layout.Length, destination.Length);
        for (var i = 0; i < count; i++)
            destination[i] = layout[i];
        return count;
    }

    public static PointLight CampfireLight(Fighter fire, int tick)
    {
        var flicker = 0.78f
            + 0.14f * MathF.Sin(tick * 0.37f + fire.Id * 1.7f)
            + 0.08f * MathF.Sin(tick * 0.91f + fire.Id * 0.63f);
        var jitterX = 1.4f * MathF.Sin(tick * 0.53f + fire.Id);
        var jitterZ = 1.0f * MathF.Cos(tick * 0.47f + fire.Id * 1.3f);
        return new PointLight
        {
            X = (float)fire.X + jitterX,
            Y = (float)(fire.Y - 12) + 0.5f * MathF.Sin(tick * 0.41f + fire.Id),
            Z = (float)fire.Z + jitterZ,
            R = 1f, G = 0.58f, B = 0.18f,
            Radius = CampfireLightRadius,
            Intensity = CampfireLightIntensity * flicker,
            Kind = PointLightKind.Torch
        };
    }

    public static float SleepLift(ActorSnapshot actor)
    {
        if (actor.Kind != ActorKind.Hero)
            return 0f;
        if (actor.State == FighterState.Sleeping)
            return SleepLiftArcade;
        if (actor.State == FighterState.GettingUp)
        {
            var remain = 1f - Math.Clamp(AnimationDriver.NormalizedTime(actor), 0f, 1f);
            return SleepLiftArcade * remain;
        }
        return 0f;
    }

    public static IEnumerable<string> ModelPaths() =>
        Enum.GetValues<CampPropKind>().Select(ModelPath).Distinct(StringComparer.OrdinalIgnoreCase);

    private static void TryAddFraming(List<CampInstance> list, CampPropKind kind, float x, float z, float y,
        float scale, float yaw, int id, float minX, float maxX, float minZ, float maxZ)
    {
        var instance = new CampInstance(kind, x, z, y, scale, yaw, id);
        if (OverlapsWalkable(instance, minX, maxX, minZ, maxZ))
        {
            var push = HalfDepth(instance) + 10f;
            z = z < (minZ + maxZ) * 0.5f ? minZ - push : maxZ + push;
            instance = instance with { Z = z };
        }
        if (!OverlapsWalkable(instance, minX, maxX, minZ, maxZ))
            list.Add(instance);
    }
}
