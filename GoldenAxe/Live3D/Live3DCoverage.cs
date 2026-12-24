using System;

namespace GoldenAxe;

/// <summary>Counts shaded Live 3D pixels that landed on each actor's projected body.</summary>
internal static class Live3DCoverage
{
    public static bool ActorHasPixels(ReadOnlySpan<int> live3D, int width, int height, ActorSnapshot actor,
        SceneSnapshot snapshot, int minOpaque = 24, ReadOnlySpan<int> environment = default)
    {
        if (live3D.Length < width * height || snapshot == null)
            return false;
        var scale = HdAssetKeys.Scale;
        var (sx, sy) = ObliqueCamera.Project(actor.X, actor.Z, actor.Y, snapshot.CameraX, snapshot.CameraY);
        sx += snapshot.SceneShake.X;
        sy += snapshot.SceneShake.Y;
        int left, right, top, bottom;
        var body = actor.Body;
        if (actor.Mounted)
        {
            left = (int)Math.Floor((sx - 32) * scale);
            right = (int)Math.Ceiling((sx + 32) * scale);
            top = (int)Math.Floor((sy - 58) * scale);
            bottom = (int)Math.Ceiling((sy + 18) * scale);
        }
        else if (body is { Length: >= 4 } && body[1] > body[0] && body[3] > body[2])
        {
            var edge0 = sx + body[0] * actor.Facing;
            var edge1 = sx + body[1] * actor.Facing;
            left = (int)Math.Floor((Math.Min(edge0, edge1) - 8) * scale);
            right = (int)Math.Ceiling((Math.Max(edge0, edge1) + 8) * scale);
            top = (int)Math.Floor((sy + body[2] - 12) * scale);
            bottom = (int)Math.Ceiling((sy + body[3] + 6) * scale);
        }
        else
        {
            left = (int)Math.Floor((sx - 28) * scale);
            right = (int)Math.Ceiling((sx + 28) * scale);
            top = (int)Math.Floor((sy - 56) * scale);
            bottom = (int)Math.Ceiling((sy + 8) * scale);
        }

        left = Math.Clamp(left, 0, width - 1);
        right = Math.Clamp(right, 0, width - 1);
        top = Math.Clamp(top, 0, height - 1);
        bottom = Math.Clamp(bottom, 0, height - 1);
        if (right < left || bottom < top)
            return false;

        var opaque = 0;
        var againstWorld = environment.Length >= width * height;
        for (var y = top; y <= bottom; y++)
        {
            var row = y * width;
            for (var x = left; x <= right; x++)
            {
                var pixel = live3D[row + x];
                if (((pixel >> 24) & 255) < 250)
                    continue;
                if (againstWorld && !DiffersFromWorld(pixel, environment[row + x]))
                    continue;
                if (++opaque >= minOpaque)
                    return true;
            }
        }
        return false;
    }

    private static bool DiffersFromWorld(int pixel, int world)
    {
        if (pixel == world)
            return false;
        var dr = Math.Abs((pixel & 255) - (world & 255));
        var dg = Math.Abs(((pixel >> 8) & 255) - ((world >> 8) & 255));
        var db = Math.Abs(((pixel >> 16) & 255) - ((world >> 16) & 255));
        return dr + dg + db > 18;
    }

    public static bool ActorOnScreen(ActorSnapshot actor, SceneSnapshot snapshot)
    {
        var (sx, sy) = ObliqueCamera.Project(actor.X, actor.Z, actor.Y, snapshot.CameraX, snapshot.CameraY);
        sx += snapshot.SceneShake.X;
        sy += snapshot.SceneShake.Y;
        var body = actor.Body;
        double left, right, top, bottom;
        if (body is { Length: >= 4 } && body[1] > body[0] && body[3] > body[2])
        {
            var edge0 = sx + body[0] * actor.Facing;
            var edge1 = sx + body[1] * actor.Facing;
            left = Math.Min(edge0, edge1);
            right = Math.Max(edge0, edge1);
            top = sy + body[2];
            bottom = sy + body[3];
        }
        else
        {
            left = sx - 24;
            right = sx + 24;
            top = sy - 52;
            bottom = sy + 6;
        }
        return right >= 0 && left <= ArcadeData.Width && bottom >= 0 && top <= ArcadeData.Height;
    }
}
