using System.Collections.Generic;

namespace GoldenAxe;

internal readonly record struct ActorSnapshot(
    int Id,
    ActorKind Kind,
    int Palette,
    FighterState State,
    double X, double Z, double Y, double Ground,
    int Facing,
    int AnimationAddress,
    int AnimationIndex,
    int StepTicks,
    int ScriptTicks,
    int[] StepDurations,
    int[] Body,
    int Flash,
    bool Alive,
    int AttackContactStep,
    int AttackLeft, int AttackRight, int AttackTop, int AttackBottom,
    bool Mounted = false, bool Stone = false, float SeatLift = 0,
    int MountId = 0, int PetrifiedTick = 0,
    int HeldById = 0, bool CombatKnockback = false, bool ThrowFlight = false,
    bool OverheadHold = false);

internal sealed class SceneSnapshot
{
    public int TickCount { get; init; }
    public double CameraX { get; init; }
    public double CameraY { get; init; }
    public int AreaIndex { get; init; }
    public bool IsCamp { get; init; }
    public (int X, int Y) SceneShake { get; init; }
    public List<ActorSnapshot> Actors { get; } = [];
    public List<PickupSnapshot> Pickups { get; } = [];
    public List<CampfireSnapshot> Campfires { get; } = [];
    public RuneChestSnapshot? Chest { get; set; }
}

internal readonly record struct RuneChestSnapshot(
    double X, double Z, double Ground, bool Solved, bool Birthday, int Tick,
    string Clip, float ClipTime, int OpenTicks, bool Burst);

internal readonly record struct PickupSnapshot(
    int Id, ActorKind Kind, double X, double Z, double Y, double Ground, double DrawY);

internal readonly record struct CampfireSnapshot(
    int Id, double X, double Z, double Y, double Ground);
