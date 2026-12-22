using System;
using System.Numerics;

namespace GoldenAxe;

/// <summary>Places a static weapon or shield mesh into a Mixamo hand / forearm socket.</summary>
internal static class WeaponBinder
{
    public static void Transform(GltfPrimitive primitive, Matrix4x4 socket, Vector3 palmWorld, float characterScale, bool shield,
        Span<float> positions, Span<float> normals)
    {
        var grip = shield ? ShieldGrip(socket, palmWorld) : WeaponGrip(primitive, socket, palmWorld);
        var world = grip * socket;
        var count = primitive.Positions.Length / 3;
        for (var i = 0; i < count; i++)
        {
            var src = new Vector3(primitive.Positions[i * 3], primitive.Positions[i * 3 + 1], primitive.Positions[i * 3 + 2]);
            var nrm = new Vector3(primitive.Normals[i * 3], primitive.Normals[i * 3 + 1], primitive.Normals[i * 3 + 2]);
            var p = Vector3.Transform(src, world);
            var n = Vector3.TransformNormal(nrm, world);
            if (n.LengthSquared() > 1e-8f)
                n = Vector3.Normalize(n);
            positions[i * 3] = p.X * characterScale;
            positions[i * 3 + 1] = p.Y * characterScale;
            positions[i * 3 + 2] = p.Z * characterScale;
            normals[i * 3] = n.X;
            normals[i * 3 + 1] = n.Y;
            normals[i * 3 + 2] = n.Z;
        }
    }

    /// <summary>
    /// Meshy weapons are centred on the mesh origin and run along +Y, with the handle at -Y.
    /// Shift the handle into the palm, then rotate the blade/head out of the fist.
    /// </summary>
    private static Matrix4x4 WeaponGrip(GltfPrimitive primitive, Matrix4x4 socket, Vector3 palmWorld)
    {
        float minY = float.PositiveInfinity, maxY = float.NegativeInfinity;
        for (var i = 1; i < primitive.Positions.Length; i += 3)
        {
            var y = primitive.Positions[i];
            if (y < minY) minY = y;
            if (y > maxY) maxY = y;
        }
        var length = Math.Max(0.2f, maxY - minY);
        var handleY = minY + length * 0.16f;
        var oriented = Matrix4x4.CreateTranslation(0f, -handleY, 0f) *
                       Matrix4x4.CreateScale(0.70f) *
                       Matrix4x4.CreateRotationX(MathF.PI * 0.5f) *
                       Matrix4x4.CreateRotationZ(-1.05f) *
                       Matrix4x4.CreateRotationY(0.18f);
        return SeatHandle(oriented, HandleCentroid(primitive, minY, length), socket, palmWorld);
    }

    /// <summary>Lay a dropped weapon on the dirt beside a frozen corpse.</summary>
    public static void DropBeside(GltfPrimitive primitive, float characterScale, bool shield, int facing,
        Span<float> positions, Span<float> normals)
    {
        var side = facing < 0 ? -10f : 10f;
        var world = Matrix4x4.CreateScale(shield ? 0.36f : 0.70f) *
                    Matrix4x4.CreateRotationZ(MathF.PI * 0.5f) *
                    Matrix4x4.CreateRotationY(facing < 0 ? 0.4f : -0.4f) *
                    Matrix4x4.CreateTranslation(side, 1.2f, 6f);
        var count = primitive.Positions.Length / 3;
        for (var i = 0; i < count; i++)
        {
            var src = new Vector3(primitive.Positions[i * 3], primitive.Positions[i * 3 + 1], primitive.Positions[i * 3 + 2]);
            var nrm = new Vector3(primitive.Normals[i * 3], primitive.Normals[i * 3 + 1], primitive.Normals[i * 3 + 2]);
            var p = Vector3.Transform(src, world);
            var n = Vector3.TransformNormal(nrm, world);
            if (n.LengthSquared() > 1e-8f)
                n = Vector3.Normalize(n);
            positions[i * 3] = p.X * characterScale;
            positions[i * 3 + 1] = p.Y * characterScale;
            positions[i * 3 + 2] = p.Z * characterScale;
            normals[i * 3] = n.X;
            normals[i * 3 + 1] = n.Y;
            normals[i * 3 + 2] = n.Z;
        }
    }

    private static Matrix4x4 ShieldGrip(Matrix4x4 socket, Vector3 palmWorld)
    {
        var oriented = Matrix4x4.CreateScale(0.36f) *
                       Matrix4x4.CreateRotationY(MathF.PI * 0.5f);
        return SeatHandle(oriented, Vector3.Zero, socket, palmWorld);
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

    /// <summary>Keep the authored blade orientation, then slide the handle into the posed palm.</summary>
    private static Matrix4x4 SeatHandle(Matrix4x4 oriented, Vector3 handlePoint, Matrix4x4 socket, Vector3 palmWorld)
    {
        if (!Matrix4x4.Invert(socket, out var inverse))
            return oriented;
        var palmLocal = Vector3.Transform(palmWorld, inverse);
        var handleLocal = Vector3.Transform(handlePoint, oriented);
        var delta = palmLocal - handleLocal;
        return oriented * Matrix4x4.CreateTranslation(delta);
    }
}
