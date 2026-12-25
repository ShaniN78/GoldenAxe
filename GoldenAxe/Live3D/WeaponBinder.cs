using System;
using System.Numerics;

namespace GoldenAxe;

/// <summary>Places a static weapon or shield mesh into a Mixamo hand / forearm socket.</summary>
internal static class WeaponBinder
{
    public const float WeaponScale = 0.70f;

    /// <summary>
    /// Blender RightHand-local sword transform from ido_uncrossed_meta.json,
    /// converted from Blender Z-up bone space into the glTF Y-up hand frame.
    /// </summary>
    public static readonly Matrix4x4 IdoSwordHandLocal = BuildHandLocal(
        0.7f, -0.036f, 0.198026f, 0.470301f, 0.683651f, 0.150403f);
    public static readonly Matrix4x4 HeroAmazonSwordHandLocal = BuildHandLocal(
        0.7f, -0.03f, 0.183026f, 0.470301f, 0.683651f, 0.150403f);
    public static readonly Matrix4x4 ShaniAxeHandLocal = BuildHandLocal(
        0.56f, -0.03f, 0.182421f, 0.374641f, 0.546921f, 0.120323f);

    /// <summary>Closed-fist RightHand-local weapon seat for the v2 hero pipeline.</summary>
    public static Matrix4x4? HeroHandLocal(int palette) => palette switch
    {
        0x13 => IdoSwordHandLocal,
        0x14 => HeroAmazonSwordHandLocal,
        0x15 => ShaniAxeHandLocal,
        _ => null
    };

    public static void Transform(GltfPrimitive primitive, Matrix4x4 socket, Vector3 palmWorld, Vector3 bladeDir,
        float characterScale, bool shield, Span<float> positions, Span<float> normals)
    {
        Transform(primitive, socket, palmWorld, bladeDir, characterScale, shield, positions, normals, handLocal: (Matrix4x4?)null);
    }

    public static void Transform(GltfPrimitive primitive, Matrix4x4 socket, Vector3 palmWorld, Vector3 bladeDir,
        float characterScale, bool shield, Span<float> positions, Span<float> normals, bool handLocal)
    {
        Transform(primitive, socket, palmWorld, bladeDir, characterScale, shield, positions, normals,
            handLocal ? IdoSwordHandLocal : null);
    }

    public static void Transform(GltfPrimitive primitive, Matrix4x4 socket, Vector3 palmWorld, Vector3 bladeDir,
        float characterScale, bool shield, Span<float> positions, Span<float> normals, Matrix4x4? handLocal)
    {
        Apply(primitive, SocketTransform(primitive, socket, palmWorld, bladeDir, characterScale, shield, handLocal), positions, normals);
    }

    public static Matrix4x4 SocketTransform(GltfPrimitive primitive, Matrix4x4 socket, Vector3 palmWorld, Vector3 bladeDir,
        float characterScale, bool shield, bool handLocal) =>
        SocketTransform(primitive, socket, palmWorld, bladeDir, characterScale, shield,
            handLocal ? IdoSwordHandLocal : null);

    public static Matrix4x4 SocketTransform(GltfPrimitive primitive, Matrix4x4 socket, Vector3 palmWorld, Vector3 bladeDir,
        float characterScale, bool shield, Matrix4x4? handLocal)
    {
        var world = shield ? ShieldGrip(socket, palmWorld)
            : handLocal is Matrix4x4 local ? local * socket
            : WeaponGrip(primitive, palmWorld, bladeDir);
        return world * Matrix4x4.CreateScale(characterScale);
    }

    internal static void Apply(GltfPrimitive primitive, Matrix4x4 world, Span<float> positions, Span<float> normals)
    {
        var count = primitive.Positions.Length / 3;
        for (var i = 0; i < count; i++)
        {
            var src = new Vector3(primitive.Positions[i * 3], primitive.Positions[i * 3 + 1], primitive.Positions[i * 3 + 2]);
            var nrm = new Vector3(primitive.Normals[i * 3], primitive.Normals[i * 3 + 1], primitive.Normals[i * 3 + 2]);
            var p = Vector3.Transform(src, world);
            var n = Vector3.TransformNormal(nrm, world);
            if (n.LengthSquared() > 1e-8f)
                n = Vector3.Normalize(n);
            positions[i * 3] = p.X;
            positions[i * 3 + 1] = p.Y;
            positions[i * 3 + 2] = p.Z;
            normals[i * 3] = n.X;
            normals[i * 3 + 1] = n.Y;
            normals[i * 3 + 2] = n.Z;
        }
    }

    /// <summary>
    /// Meshy weapons run along +Y with the handle at -Y. Seat the leather-grip
    /// center (just below a detected crossguard, otherwise the handle centroid)
    /// in the palm and aim +Y out through the knuckles.
    /// </summary>
    private static Matrix4x4 WeaponGrip(GltfPrimitive primitive, Vector3 palmWorld, Vector3 bladeDir)
    {
        var handle = RightGripPoint(primitive);
        var oriented = Matrix4x4.CreateScale(WeaponScale) * AlignY(bladeDir, Vector3.UnitY);
        var handleLocal = Vector3.Transform(handle, oriented);
        return oriented * Matrix4x4.CreateTranslation(palmWorld - handleLocal);
    }

    /// <summary>Lay a dropped weapon on the dirt beside a frozen corpse.</summary>
    public static void DropBeside(GltfPrimitive primitive, float characterScale, bool shield, int facing,
        Span<float> positions, Span<float> normals)
    {
        Apply(primitive, DropTransform(primitive, characterScale, shield, facing), positions, normals);
    }

    public static Matrix4x4 DropTransform(GltfPrimitive primitive, float characterScale, bool shield, int facing)
    {
        var side = facing < 0 ? -10f : 10f;
        var scale = (shield ? 0.36f : WeaponScale) * characterScale;
        // A quarter turn around Z maps local X to vertical. Ground the lowest
        // vertex, then apply the arcade-space offset without scaling it again.
        if (primitive.MinX == null)
        {
            var minX = float.PositiveInfinity;
            for (var i = 0; i < primitive.Positions.Length; i += 3)
                minX = Math.Min(minX, primitive.Positions[i]);
            primitive.MinX = minX;
        }
        return Matrix4x4.CreateScale(scale) *
               Matrix4x4.CreateRotationZ(MathF.PI * 0.5f) *
               Matrix4x4.CreateRotationY(facing < 0 ? 0.4f : -0.4f) *
               Matrix4x4.CreateTranslation(shield ? -side : side, -primitive.MinX.Value * scale, 6f);
    }

    public static Vector3 RightGripPoint(GltfPrimitive primitive) =>
        primitive.GripPoint ??= MeasureGrip(primitive);

    private static Vector3 MeasureGrip(GltfPrimitive primitive)
    {
        Measure(primitive, out var minY, out var maxY, out var guardY, out var pommelY);
        if (guardY > pommelY + 0.04f)
        {
            // Leather sits between the pommel and the crossguard. The right fist
            // wraps the upper leather, just below the guard — never the pommel tip.
            var y = guardY - 0.045f;
            return CentroidNear(primitive, y, 0.035f);
        }
        var length = Math.Max(0.2f, maxY - minY);
        return HandleCentroid(primitive, minY, length);
    }

    /// <summary>Uncrossed Ido grip: right fist on the lower leather handle.</summary>
    public static Vector3 IdoRightGripPoint(GltfPrimitive primitive) =>
        CentroidNear(primitive, -0.685f, 0.04f);

    /// <summary>Uncrossed Ido grip: left fist on the upper leather handle.</summary>
    public static Vector3 IdoLeftGripPoint(GltfPrimitive primitive) =>
        CentroidNear(primitive, -0.525f, 0.04f);

    public static Vector3 LowerGripPoint(GltfPrimitive primitive)
    {
        Measure(primitive, out _, out _, out var guardY, out var pommelY);
        if (guardY > pommelY + 0.04f)
        {
            var y = pommelY + (guardY - pommelY) * 0.38f;
            return CentroidNear(primitive, y, 0.04f);
        }
        return RightGripPoint(primitive);
    }

    public static Vector3 GripWorld(GltfPrimitive primitive, Vector3 palmWorld, Vector3 bladeDir, Vector3 localPoint)
    {
        var world = WeaponGrip(primitive, palmWorld, bladeDir);
        return Vector3.Transform(localPoint, world);
    }

    private static Matrix4x4 ShieldGrip(Matrix4x4 socket, Vector3 palmWorld)
    {
        var oriented = Matrix4x4.CreateScale(0.36f) *
                       Matrix4x4.CreateRotationY(MathF.PI * 0.5f) *
                       socket;
        return SeatAt(oriented, Vector3.Zero, palmWorld);
    }

    private static Matrix4x4 SeatAt(Matrix4x4 oriented, Vector3 handlePoint, Vector3 palmWorld)
    {
        var handleLocal = Vector3.Transform(handlePoint, oriented);
        return oriented * Matrix4x4.CreateTranslation(palmWorld - handleLocal);
    }

    private static Matrix4x4 BuildHandLocal(float scale, float tx, float ty, float tz, float yawCos, float yawSin)
    {
        // blender_bone_head_local from the v2 hero metas. The recorded matrix
        // seats Blender weapon -Z at the lower leather grip in the right fist.
        // The exported glTF weapon uses -Y for that same grip, so convert glTF
        // (x, y, z) to Blender (x, -z, y) before applying the RightHand-local
        // transform. The loaded hand frame already matches the recorded fist
        // center, so no second basis change.
        var blender = new Matrix4x4(
            0f, yawCos, -yawSin, 0f,
            -scale, 0f, 0f, 0f,
            0f, yawSin, yawCos, 0f,
            tx, ty, tz, 1f);
        var gltfToBlenderSword = new Matrix4x4(
            1f, 0f, 0f, 0f,
            0f, 0f, 1f, 0f,
            0f, -1f, 0f, 0f,
            0f, 0f, 0f, 1f);
        return gltfToBlenderSword * blender;
    }

    private static Matrix4x4 AlignY(Vector3 bladeDir, Vector3 twistHint)
    {
        var y = bladeDir.LengthSquared() < 1e-8f ? Vector3.UnitZ : Vector3.Normalize(bladeDir);
        var hint = twistHint.LengthSquared() < 1e-8f ? Vector3.UnitY : Vector3.Normalize(twistHint);
        var x = Vector3.Cross(hint, y);
        if (x.LengthSquared() < 1e-6f)
            x = Vector3.Cross(Vector3.UnitX, y);
        x = Vector3.Normalize(x);
        var z = Vector3.Normalize(Vector3.Cross(x, y));
        x = Vector3.Normalize(Vector3.Cross(y, z));
        return new Matrix4x4(
            x.X, x.Y, x.Z, 0,
            y.X, y.Y, y.Z, 0,
            z.X, z.Y, z.Z, 0,
            0, 0, 0, 1);
    }

    private static void Measure(GltfPrimitive primitive, out float minY, out float maxY, out float guardY, out float pommelY)
    {
        minY = float.PositiveInfinity;
        maxY = float.NegativeInfinity;
        for (var i = 1; i < primitive.Positions.Length; i += 3)
        {
            var y = primitive.Positions[i];
            if (y < minY) minY = y;
            if (y > maxY) maxY = y;
        }
        pommelY = minY;
        guardY = float.NaN;
        var length = Math.Max(0.2f, maxY - minY);
        const int slices = 28;
        var spans = new float[slices];
        var counts = new int[slices];
        for (var i = 0; i < primitive.Positions.Length; i += 3)
        {
            var y = primitive.Positions[i + 1];
            var s = Math.Clamp((int)((y - minY) / length * slices), 0, slices - 1);
            spans[s] = Math.Max(spans[s], MathF.Abs(primitive.Positions[i]));
            counts[s]++;
        }
        var handleSpan = 0f;
        var handleN = 0;
        for (var s = 1; s <= 4; s++)
        {
            if (counts[s] == 0)
                continue;
            handleSpan += spans[s];
            handleN++;
        }
        handleSpan = handleN == 0 ? 0.08f : handleSpan / handleN;
        for (var s = 3; s < slices / 2; s++)
        {
            if (counts[s] < 8)
                continue;
            if (spans[s] > handleSpan * 2.1f)
            {
                guardY = minY + length * s / slices;
                break;
            }
        }
        if (float.IsNaN(guardY))
            guardY = minY;
    }

    private static Vector3 CentroidNear(GltfPrimitive primitive, float y, float radius)
    {
        double x = 0, yy = 0, z = 0;
        var n = 0;
        for (var i = 0; i < primitive.Positions.Length; i += 3)
        {
            if (MathF.Abs(primitive.Positions[i + 1] - y) > radius)
                continue;
            x += primitive.Positions[i];
            yy += primitive.Positions[i + 1];
            z += primitive.Positions[i + 2];
            n++;
        }
        return n == 0 ? new Vector3(0f, y, 0f) : new Vector3((float)(x / n), (float)(yy / n), (float)(z / n));
    }

    private static Vector3 HandleCentroid(GltfPrimitive primitive, float minY, float length)
    {
        double x = 0, y = 0, z = 0;
        var n = 0;
        var limit = minY + length * 0.18f;
        for (var i = 0; i < primitive.Positions.Length; i += 3)
        {
            if (primitive.Positions[i + 1] > limit)
                continue;
            x += primitive.Positions[i];
            y += primitive.Positions[i + 1];
            z += primitive.Positions[i + 2];
            n++;
        }
        return n == 0 ? new Vector3(0f, minY, 0f) : new Vector3((float)(x / n), (float)(y / n), (float)(z / n));
    }
}
