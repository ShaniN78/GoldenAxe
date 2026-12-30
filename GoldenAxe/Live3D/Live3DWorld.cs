namespace GoldenAxe;

/// <summary>Opaque Live 3D worlds that replace the 2D stage backdrop.</summary>
internal static class Live3DWorld
{
    public static bool IsActive(Game game) =>
        Stage1Environment3D.IsActive(game) || CampEnvironment3D.IsActive(game) || Stage2Environment3D.IsActive(game) || Stage3Environment3D.IsActive(game);

    public static bool IsActive(SceneSnapshot snapshot) =>
        Stage1Environment3D.IsActive(snapshot) || CampEnvironment3D.IsActive(snapshot) || Stage2Environment3D.IsActive(snapshot) || Stage3Environment3D.IsActive(snapshot);

    public static float FloorY(Game game, SceneSnapshot snapshot)
    {
        if (CampEnvironment3D.IsActive(game))
            return CampEnvironment3D.FloorY(game);
        if (CampEnvironment3D.IsActive(snapshot) && snapshot.Campfires.Count > 0)
            return (float)snapshot.Campfires[0].Ground;
        if (Stage2Environment3D.IsActive(game) || Stage2Environment3D.IsActive(snapshot))
            return Stage2Environment3D.FloorY;
        if (Stage3Environment3D.IsActive(game) || Stage3Environment3D.IsActive(snapshot))
            return Stage3Environment3D.FloorY;
        return Stage1Environment3D.FloorY;
    }
}
