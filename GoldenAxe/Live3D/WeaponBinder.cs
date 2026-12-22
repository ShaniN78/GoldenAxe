using System;
using System.Numerics;

namespace GoldenAxe;

/// <summary>Places a static weapon or shield mesh into a Mixamo hand / forearm socket.</summary>
internal static class WeaponBinder
{
    public static void Transform(GltfPrimitive primitive, Matrix4x4 socket, float characterScale, bool shield,
        Span<float> positions, Span<float> normals)
    {
        var grip = shield ? ShieldGrip() : WeaponGrip(primitive);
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
    private static Matrix4x4 WeaponGrip(GltfPrimitive primitive)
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
        return Matrix4x4.CreateTranslation(0f, -handleY, 0f) *
               Matrix4x4.CreateScale(0.70f) *
               Matrix4x4.CreateRotationX(MathF.PI * 0.5f) *
               Matrix4x4.CreateRotationZ(-1.05f) *
               Matrix4x4.CreateRotationY(0.18f) *
               Matrix4x4.CreateTranslation(0.01f, 0.06f, 0.03f);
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

    private static Matrix4x4 ShieldGrip() =>
        Matrix4x4.CreateScale(0.36f) *
        Matrix4x4.CreateRotationY(MathF.PI * 0.5f) *
        Matrix4x4.CreateTranslation(0.05f, 0.02f, 0.10f);
}
