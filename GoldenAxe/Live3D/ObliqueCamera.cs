using System;

namespace GoldenAxe;

/// <summary>
/// Oblique orthographic camera that reproduces <see cref="Game.Project"/> so 3D feet land on the arcade sprite anchor.
/// Arcade Y increases downward; model space is Y-up with the pivot at the feet.
/// </summary>
internal static class ObliqueCamera
{
    public const int Scale = HdAssetKeys.Scale;
    public const float DepthPixelsPerUnit = 0.75f;
    /// <summary>Arcade lanes sit near Z=4096–4300. Keep the far plane inside the depth buffer.</summary>
    public const float DepthMin = 3840f;
    public const float DepthMax = 5248f;

    public static float ToNdcZ(float depth)
    {
        var t = Math.Clamp((depth - DepthMin) / (DepthMax - DepthMin), 0f, 1f);
        return t * 2f - 1f;
    }

    public static (double X, double Y) Project(double x, double z, double y, double cameraX, double cameraY) =>
        (x - 4096 + cameraX + 8, z - 4096 - Math.Floor((z - 4096) / 4) + y - 4096 + cameraY);

    public static (double X, double Y) ProjectView(Game game, double x, double z, double y) =>
        Project(x, z, y, game.ViewCamera.X, game.ViewCamera.Y);

    /// <summary>Converts a Y-up model vertex into arcade world (X, Z, Y-down).</summary>
    public static (double X, double Z, double Y) ModelToArcade(
        double actorX, double actorZ, double actorY, int facing, float mx, float myUp, float mz, float yawRadians)
    {
        var c = Math.Cos(yawRadians);
        var s = Math.Sin(yawRadians);
        var rx = mx * c + mz * s;
        var rz = -mx * s + mz * c;
        var face = facing < 0 ? -1 : 1;
        return (actorX + rx * face, actorZ + rz, actorY - myUp);
    }

    public static float Depth(double z, double ground, double y) =>
        (float)(z + 0.15 * Math.Max(0, ground - y));

    public static void ToNdc(double screenX, double screenY, float depth, float zMin, float zMax,
        out float ndcX, out float ndcY, out float ndcZ)
    {
        ndcX = (float)(screenX / ArcadeData.Width * 2 - 1);
        ndcY = (float)(1 - screenY / ArcadeData.Height * 2);
        var span = Math.Max(1f, zMax - zMin);
        ndcZ = Math.Clamp((depth - zMin) / span, 0f, 1f) * 2f - 1f;
    }

    public static float ArtisticYaw(int facing) => facing < 0 ? 0.42f : -0.42f;

    /// <summary>Mixamo / Meshy meshes face +Z. Rotate them onto the arcade left/right axis.</summary>
    public static float ArtisticYaw(int facing, bool mixamoOrDragon)
    {
        if (!mixamoOrDragon)
            return ArtisticYaw(facing);
        return MathF.PI * 0.5f + (facing < 0 ? 0.42f : -0.42f);
    }
}
