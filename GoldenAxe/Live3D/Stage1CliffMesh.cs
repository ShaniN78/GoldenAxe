using System;
using System.Collections.Generic;

namespace GoldenAxe;

/// <summary>
/// Builds a 48-unit stone cliff from Stage 1 HeightMap cells where ground == 4816.
/// Positions are arcade X, height above the 4864 floor, arcade Z.
/// </summary>
internal static class Stage1CliffMesh
{
    public readonly record struct Mesh(float[] Positions, float[] Normals, float[] Uvs, uint[] Indices, bool Face);

    public static Mesh Top { get; } = Build(face: false);
    public static Mesh Faces { get; } = Build(face: true);

    public static bool HasGeometry => Top.Indices.Length > 0 && Faces.Indices.Length > 0;

    public static bool CoversOnlyCliffCells()
    {
        Stage1HeightField.CliffBounds(out var minX, out var maxX, out _, out _);
        if (minX > maxX)
            return false;
        foreach (var mesh in new[] { Top, Faces })
        {
            for (var i = 0; i < mesh.Positions.Length; i += 3)
            {
                var x = mesh.Positions[i];
                if (x < minX - 0.1f || x > maxX + 8.1f)
                    return false;
            }
        }
        return true;
    }

    public static bool BossArenaHasNoCliff()
    {
        foreach (var mesh in new[] { Top, Faces })
        {
            for (var i = 0; i < mesh.Positions.Length; i += 3)
            {
                if (mesh.Positions[i] > 5208.05f)
                    return false;
            }
        }
        return Stage1HeightField.BossArenaIsFlat();
    }

    private static Mesh Build(bool face)
    {
        var positions = new List<float>(4096);
        var normals = new List<float>(4096);
        var uvs = new List<float>(4096);
        var indices = new List<uint>(4096);
        const int cell = Stage1HeightField.Cell;
        var top = (float)Stage1HeightField.CliffHeight;

        for (var column = 0; column < 256; column++)
        {
            var x0 = 4096 + column * cell;
            var x1 = x0 + cell;
            for (var row = 0; row < 64; row++)
            {
                var z0 = 3968 + row * cell;
                var z1 = z0 + cell;
                if (!Stage1HeightField.IsCliff(x0 + 0.5, z0 + 0.5))
                    continue;

                if (!face)
                {
                    AddQuad(positions, normals, uvs, indices,
                        x0, top, z0, x1, top, z0, x1, top, z1, x0, top, z1,
                        0, 1, 0);
                    continue;
                }

                if (!Stage1HeightField.IsCliff(x0 + 0.5, z1 + 0.5))
                    AddQuad(positions, normals, uvs, indices,
                        x0, 0, z1, x1, 0, z1, x1, top, z1, x0, top, z1,
                        0, 0, 1);
                if (!Stage1HeightField.IsCliff(x0 + 0.5, z0 - 0.5))
                    AddQuad(positions, normals, uvs, indices,
                        x1, 0, z0, x0, 0, z0, x0, top, z0, x1, top, z0,
                        0, 0, -1);
                if (!Stage1HeightField.IsCliff(x1 + 0.5, z0 + 0.5))
                    AddQuad(positions, normals, uvs, indices,
                        x1, 0, z1, x1, 0, z0, x1, top, z0, x1, top, z1,
                        1, 0, 0);
                if (!Stage1HeightField.IsCliff(x0 - 0.5, z0 + 0.5))
                    AddQuad(positions, normals, uvs, indices,
                        x0, 0, z0, x0, 0, z1, x0, top, z1, x0, top, z0,
                        -1, 0, 0);
            }
        }

        return new Mesh(positions.ToArray(), normals.ToArray(), uvs.ToArray(), indices.ToArray(), face);
    }

    private static void AddQuad(List<float> positions, List<float> normals, List<float> uvs, List<uint> indices,
        float x0, float y0, float z0, float x1, float y1, float z1, float x2, float y2, float z2, float x3, float y3, float z3,
        float nx, float ny, float nz)
    {
        var baseIndex = (uint)(positions.Count / 3);
        const float uvScale = ArcadeFloorMaps.WorldTile;
        void Vert(float x, float y, float z)
        {
            positions.Add(x); positions.Add(y); positions.Add(z);
            normals.Add(nx); normals.Add(ny); normals.Add(nz);
            if (MathF.Abs(ny) > 0.5f)
            {
                uvs.Add((x - 4096f) / uvScale);
                uvs.Add((z - 3968f) / uvScale);
            }
            else if (MathF.Abs(nx) > 0.5f)
            {
                uvs.Add((z - 3968f) / uvScale);
                uvs.Add(y / uvScale);
            }
            else
            {
                uvs.Add((x - 4096f) / uvScale);
                uvs.Add(y / uvScale);
            }
        }
        Vert(x0, y0, z0);
        Vert(x1, y1, z1);
        Vert(x2, y2, z2);
        Vert(x3, y3, z3);
        indices.Add(baseIndex);
        indices.Add(baseIndex + 1);
        indices.Add(baseIndex + 2);
        indices.Add(baseIndex);
        indices.Add(baseIndex + 2);
        indices.Add(baseIndex + 3);
    }
}
