using System;
using System.Numerics;

namespace GoldenAxe;

/// <summary>Places a static weapon or shield mesh into a Mixamo hand / forearm socket.</summary>
internal static class WeaponBinder
{
    public static void Transform(GltfPrimitive primitive, Matrix4x4 socket, float characterScale, bool shield,
        Span<float> positions, Span<float> normals)
    {
        var grip = shield
            ? Matrix4x4.CreateScale(0.28f) * Matrix4x4.CreateRotationY(MathF.PI * 0.5f) * Matrix4x4.CreateTranslation(0.04f, 0.02f, 0.08f)
            : Matrix4x4.CreateScale(0.78f) * Matrix4x4.CreateRotationX(MathF.PI * 0.5f) * Matrix4x4.CreateRotationZ(-0.35f) *
              Matrix4x4.CreateTranslation(0.02f, 0.10f, 0.04f);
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
}
