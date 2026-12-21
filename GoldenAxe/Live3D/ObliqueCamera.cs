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
        // Larger arcade Z is closer to the foreground camera, so it must win the depth test.
        var t = Math.Clamp((depth - DepthMin) / (DepthMax - DepthMin), 0f, 1f);
        return 1f - t * 2f;
    }

    public static (double X, double Y) Project(double x, double z, double y, double cameraX, double cameraY) =>
        (x - 4096 + cameraX + 8, z - 4096 - Math.Floor((z - 4096) / 4) + y - 4096 + cameraY);

    public static (double X, double Y) ProjectView(Game game, double x, double z, double y) =>
        Project(x, z, y, game.ViewCamera.X, game.ViewCamera.Y);

    /// <summary>Converts a Y-up model vertex into arcade world (X, Z, Y-down).</summary>
    public static (double X, double Z, double Y) ModelToArcade(
        double actorX, double actorZ, double actorY, int facing, float mx, float myUp, float mz, float yawRadians)
    {
        TransformModel(mx, myUp, mz, (float)yawRadians, Live3DCameraTuner.PitchRadians, Live3DCameraTuner.Scale,
            out var rx, out var ryUp, out var rz);
        var face = facing < 0 ? -1 : 1;
        return (actorX + rx * face, actorZ + rz, actorY - ryUp + Live3DCameraTuner.FootY);
    }

    /// <summary>
    /// Yaw the mesh onto the arcade plane, then pitch the camera down from the foreground (+Z).
    /// Positive pitch looks onto the tops of boots and heads. Larger arcade Z is closer and lower on screen.
    /// </summary>
    public static void TransformModel(float mx, float myUp, float mz, float yaw, float pitch, float scale,
        out float rx, out float ryUp, out float rz)
    {
        mx *= scale;
        myUp *= scale;
        mz *= scale;
        var cy = MathF.Cos(yaw);
        var sy = MathF.Sin(yaw);
        var x1 = mx * cy + mz * sy;
        var z1 = -mx * sy + mz * cy;
        var cp = MathF.Cos(pitch);
        var sp = MathF.Sin(pitch);
        rx = x1;
        // pitch is stored as a downward look, so the head leans toward the foreground camera.
        ryUp = myUp * cp - z1 * sp;
        rz = myUp * sp + z1 * cp;
    }

    public static void TransformNormal(float nx, float ny, float nz, float yaw, float pitch, float facing,
        out float ox, out float oy, out float oz)
    {
        var cy = MathF.Cos(yaw);
        var sy = MathF.Sin(yaw);
        var x1 = nx * cy + nz * sy;
        var y1 = ny;
        var z1 = -nx * sy + nz * cy;
        var cp = MathF.Cos(pitch);
        var sp = MathF.Sin(pitch);
        ox = x1 * facing;
        oy = y1 * cp - z1 * sp;
        oz = y1 * sp + z1 * cp;
        var len = MathF.Sqrt(ox * ox + oy * oy + oz * oz);
        if (len > 1e-6f)
        {
            ox /= len;
            oy /= len;
            oz /= len;
        }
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
    public static float ThreeQuarterYaw => Live3DCameraTuner.YawRadians;

    public static float ArtisticYaw(int facing) => facing < 0 ? ThreeQuarterYaw : -ThreeQuarterYaw;

    /// <summary>
    /// Mixamo / Meshy / dragon meshes face +Z. A ~30° yaw keeps the chest toward arcade +Z,
    /// which is closer to the foreground camera and lower on screen, while the body still
    /// reads along screen-right. Facing left then mirrors X, so both directions keep a camera-side 3/4.
    /// </summary>
    public static float ArtisticYaw(int facing, bool mixamoOrDragon)
    {
        if (!mixamoOrDragon)
            return ArtisticYaw(facing);
        return ThreeQuarterYaw;
    }

    /// <summary>Arcade-space facing vector of the model front (+Z) after yaw and left/right mirror.</summary>
    public static (float X, float Z) ArcadeForward(int facing, bool mixamoOrDragon = true)
    {
        var yaw = ArtisticYaw(facing, mixamoOrDragon);
        TransformModel(0, 0, 1, yaw, Live3DCameraTuner.PitchRadians, 1f, out var rx, out _, out var rz);
        var face = facing < 0 ? -1f : 1f;
        return (rx * face, rz);
    }

    /// <summary>
    /// Arcade foreground is +Z: larger Z sits lower on screen and closer to the camera.
    /// The view direction points from the character toward that foreground camera.
    /// </summary>
    public static (float X, float Y, float Z) TowardCamera => (0f, 0.28f, 1f);

    /// <summary>Projects a ground-plane point. Closer (+Z) must land lower on screen.</summary>
    public static (double X, double Y) ProjectGround(double x, double z, double groundY, double cameraX, double cameraY) =>
        Project(x, z, groundY, cameraX, cameraY);
}
