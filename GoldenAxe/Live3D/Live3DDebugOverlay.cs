using System;

namespace GoldenAxe;

/// <summary>Draws arcade foot anchors, ground baselines and hitboxes onto the 1280×896 Live 3D frame.</summary>
internal static class Live3DDebugOverlay
{
    public static void Draw(Span<int> frame, int width, int height, SceneSnapshot snapshot, Game game)
    {
        if (snapshot == null || game == null)
            return;
        var scale = HdAssetKeys.Scale;
        foreach (var actor in snapshot.Actors)
        {
            var (sx, sy) = ObliqueCamera.Project(actor.X, actor.Z, actor.Y, snapshot.CameraX, snapshot.CameraY);
            sx += snapshot.SceneShake.X;
            sy += snapshot.SceneShake.Y;
            Cross(frame, width, height, (int)Math.Round(sx * scale), (int)Math.Round(sy * scale), Pack(0, 255, 80));

            var (gx, gy) = ObliqueCamera.Project(actor.X, actor.Z, actor.Ground, snapshot.CameraX, snapshot.CameraY);
            gx += snapshot.SceneShake.X;
            gy += snapshot.SceneShake.Y;
            HLine(frame, width, height, (int)Math.Round((gx - 12) * scale), (int)Math.Round((gx + 12) * scale),
                (int)Math.Round(gy * scale), Pack(80, 180, 255));

            var body = actor.Body;
            if (body is { Length: >= 4 } && body[1] > body[0] && body[3] > body[2])
            {
                var left = (int)Math.Round((sx + body[0] * actor.Facing) * scale);
                var right = (int)Math.Round((sx + body[1] * actor.Facing) * scale);
                if (left > right)
                    (left, right) = (right, left);
                var top = (int)Math.Round((sy + body[2]) * scale);
                var bottom = (int)Math.Round((sy + body[3]) * scale);
                Rect(frame, width, height, left, top, right, bottom, Pack(255, 220, 40));
            }

            if (actor.AttackContactStep >= 0 && actor.AnimationIndex == actor.AttackContactStep &&
                actor.AttackRight > actor.AttackLeft && actor.AttackBottom > actor.AttackTop)
            {
                var left = (int)Math.Round((sx + actor.AttackLeft * actor.Facing) * scale);
                var right = (int)Math.Round((sx + actor.AttackRight * actor.Facing) * scale);
                if (left > right)
                    (left, right) = (right, left);
                var top = (int)Math.Round((sy + actor.AttackTop) * scale);
                var bottom = (int)Math.Round((sy + actor.AttackBottom) * scale);
                Rect(frame, width, height, left, top, right, bottom, Pack(255, 60, 60));
            }
        }
    }

    private static void Cross(Span<int> frame, int width, int height, int x, int y, int color)
    {
        for (var i = -6; i <= 6; i++)
        {
            Plot(frame, width, height, x + i, y, color);
            Plot(frame, width, height, x, y + i, color);
        }
    }

    private static void HLine(Span<int> frame, int width, int height, int x0, int x1, int y, int color)
    {
        if (x0 > x1)
            (x0, x1) = (x1, x0);
        for (var x = x0; x <= x1; x++)
            Plot(frame, width, height, x, y, color);
    }

    private static void Rect(Span<int> frame, int width, int height, int left, int top, int right, int bottom, int color)
    {
        for (var x = left; x <= right; x++)
        {
            Plot(frame, width, height, x, top, color);
            Plot(frame, width, height, x, bottom, color);
        }
        for (var y = top; y <= bottom; y++)
        {
            Plot(frame, width, height, left, y, color);
            Plot(frame, width, height, right, y, color);
        }
    }

    private static void Plot(Span<int> frame, int width, int height, int x, int y, int color)
    {
        if ((uint)x >= (uint)width || (uint)y >= (uint)height)
            return;
        frame[y * width + x] = color;
    }

    private static int Pack(int r, int g, int b) => b | (g << 8) | (r << 16) | unchecked((int)0xff000000);
}

internal readonly record struct AttackBox(int Left, int Right, int Top, int Bottom);
