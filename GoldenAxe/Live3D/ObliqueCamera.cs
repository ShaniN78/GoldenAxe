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

    /// <summary>~30° turn so the chest faces the camera in a 2.5D beat-em-up 3/4 view.</summary>
    public const float ThreeQuarterYaw = 0.52f;

    public static float ArtisticYaw(int facing) => facing < 0 ? ThreeQuarterYaw : -ThreeQuarterYaw;

    /// <summary>
    /// Mixamo / Meshy / dragon meshes face +Z. Yaw +90° maps that front onto arcade +X (screen right).
    /// The extra ThreeQuarterYaw turns the chest toward the camera. Facing left then mirrors X, so
    /// both directions keep the same camera-side 3/4 instead of flipping one of them onto the back.
    /// </summary>
    public static float ArtisticYaw(int facing, bool mixamoOrDragon)
    {
        if (!mixamoOrDragon)
            return ArtisticYaw(facing);
        return MathF.PI * 0.5f + ThreeQuarterYaw;
    }

    /// <summary>Arcade-space facing vector of the model front (+Z) after yaw and left/right mirror.</summary>
    public static (float X, float Z) ArcadeForward(int facing, bool mixamoOrDragon = true)
    {
        var yaw = ArtisticYaw(facing, mixamoOrDragon);
        var c = MathF.Cos(yaw);
        var s = MathF.Sin(yaw);
        var rx = s;
        var rz = c;
        var face = facing < 0 ? -1f : 1f;
        return (rx * face, rz);
    }

    /// <summary>
    /// Live 3D uses the arcade oblique projection: larger Z sits lower on screen (closer to the
    /// foreground). After the Mixamo yaw above, a camera-facing chest has negative arcade Z.
    /// </summary>
    public static (float X, float Y, float Z) TowardCamera => (0f, 0.28f, -1f);
}
