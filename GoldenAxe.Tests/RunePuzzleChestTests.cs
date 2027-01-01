using System;
using System.IO;
using System.Linq;
using System.Numerics;
using NUnit.Framework;

namespace GoldenAxe.Tests;

public class RunePuzzleChestTests
{
    [Test]
    public void LightsOutToggleFlipsSelfAndOrthogonalNeighbors()
    {
        var puzzle = new LightsOutPuzzle();
        puzzle.Reset();
        var before = (bool[])puzzle.Lit.Clone();
        puzzle.Activate(4);
        Assert.That(puzzle.Lit[4], Is.EqualTo(!before[4]));
        Assert.That(puzzle.Lit[1], Is.EqualTo(!before[1]));
        Assert.That(puzzle.Lit[3], Is.EqualTo(!before[3]));
        Assert.That(puzzle.Lit[5], Is.EqualTo(!before[5]));
        Assert.That(puzzle.Lit[7], Is.EqualTo(!before[7]));
        Assert.That(puzzle.Lit[0], Is.EqualTo(before[0]));
        Assert.That(puzzle.Moves, Is.EqualTo(1));
    }

    [Test]
    public void LightsOutScrambleIsSolvableAndResetRestoresIt()
    {
        var puzzle = new LightsOutPuzzle();
        Assert.That(puzzle.Solved, Is.False);
        var solution = LightsOutPuzzle.ShortestSolution(puzzle.Lit);
        Assert.That(solution, Is.Not.Null.And.Not.Empty);
        Assert.That(solution.Length, Is.EqualTo(4));
        foreach (var tile in solution)
            puzzle.Activate(tile);
        Assert.That(puzzle.Solved, Is.True);
        puzzle.Reset();
        Assert.That(puzzle.Solved, Is.False);
        Assert.That(puzzle.Moves, Is.Zero);
        Assert.That(LightsOutPuzzle.IsSolvableFromScramble(), Is.True);
    }

    [Test]
    public void MastermindScoresGoldAndSilverAndWinsOrResets()
    {
        RuneKind[] secret = [RuneKind.Flame, RuneKind.Frost, RuneKind.Earth, RuneKind.Wind];
        Assert.That(MastermindPuzzle.Score(secret, secret), Is.EqualTo((4, 0)));
        Assert.That(MastermindPuzzle.Score(secret, [RuneKind.Frost, RuneKind.Flame, RuneKind.Wind, RuneKind.Earth]),
            Is.EqualTo((0, 4)));
        Assert.That(MastermindPuzzle.Score(secret, [RuneKind.Flame, RuneKind.Earth, RuneKind.Frost, RuneKind.Void]),
            Is.EqualTo((1, 2)));

        var puzzle = new MastermindPuzzle(7);
        Assert.That(puzzle.Secret.Distinct().Count(), Is.EqualTo(4));
        puzzle.Current[0] = puzzle.Secret[0];
        puzzle.Current[1] = puzzle.Secret[1];
        puzzle.Current[2] = puzzle.Secret[2];
        puzzle.Current[3] = puzzle.Secret[3];
        Assert.That(puzzle.Submit(), Is.True);
        Assert.That(puzzle.Solved, Is.True);

        puzzle.Reset(7);
        Assert.That(puzzle.Solved, Is.False);
        Assert.That(puzzle.History, Is.Empty);
        for (var i = 0; i < MastermindPuzzle.MaxAttempts; i++)
        {
            puzzle.Current[0] = RuneKind.Flame;
            puzzle.Current[1] = RuneKind.Frost;
            puzzle.Current[2] = RuneKind.Earth;
            puzzle.Current[3] = RuneKind.Wind;
            if (puzzle.Secret.SequenceEqual(puzzle.Current))
                puzzle.Current[3] = RuneKind.Void;
            puzzle.Submit();
        }
        Assert.That(puzzle.OutOfTries || puzzle.Solved, Is.True);
        puzzle.Reset(7);
        Assert.That(puzzle.OutOfTries, Is.False);
        Assert.That(puzzle.History, Is.Empty);
    }

    [Test]
    public void ConduitRotationAndBfsPowerTheSealWhenAligned()
    {
        var puzzle = new ConduitPuzzle(11);
        Assert.That(puzzle.Solved, Is.False, "the generated board starts scrambled");
        for (var i = 0; i < ConduitPuzzle.Cells; i++)
            puzzle.Tiles[i] = puzzle.SolvedTiles[i];
        puzzle.Propagate();
        Assert.That(puzzle.Powered[puzzle.SourceRow * ConduitPuzzle.Size], Is.True);
        Assert.That(puzzle.SealPowered, Is.True);
        Assert.That(puzzle.Solved, Is.True);

        puzzle.Reset(11);
        var before = puzzle.Tiles[puzzle.Cursor];
        puzzle.RotateCursor();
        Assert.That(puzzle.Tiles[puzzle.Cursor], Is.EqualTo(ConduitPuzzle.RotateClockwise(before)));
        puzzle.Reset(11);
        Assert.That(puzzle.Solved, Is.False);
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    public void ChestsSitOnWalkableHeightMapCells(int area)
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, area);
        var game = new Game(data);
        var chest = game.RuneChests.Chest;
        Assert.That(chest, Is.Not.Null);
        Assert.That(chest.AreaIndex, Is.EqualTo(area));
        Assert.That(RunePuzzleDirector.IsWalkableSpot(game, chest.X, chest.Z), Is.True);
        Assert.That(game.Ground(chest.X, chest.Z), Is.GreaterThan(3840).And.LessThan(5248));
        if (area == 2)
        {
            Assert.That(chest.X, Is.LessThan(Stage3HeightField.JumpGapMinX).Or.GreaterThan(4944));
            Assert.That(Stage3HeightField.IsPit(chest.X, chest.Z), Is.False);
        }
    }

    [Test]
    public void StageChestsDoNotAppearInCampOrLaterStages()
    {
        var camp = new Game(new ArcadeData(ArcadeData.AssetDirectory, 0), startInCamp: true);
        Assert.That(camp.RuneChests.Chest, Is.Null);
        var stage4 = new Game(new ArcadeData(ArcadeData.AssetDirectory, 3));
        Assert.That(stage4.RuneChests.Chest, Is.Null);
    }

    [Test]
    public void OpeningAChestPausesCombatAndClosingGrantsInvulnerability()
    {
        var game = new Game(new ArcadeData(ArcadeData.AssetDirectory, 0));
        PlaceHero(game, game.RuneChests.Chest);
        var tick = game.TickCount;
        game.Tick(new GameInput(Attack: true));
        Assert.That(game.PuzzleOverlayOpen, Is.True);
        game.Tick(new GameInput(X: 1));
        Assert.That(game.TickCount, Is.EqualTo(tick), "combat stays paused while the overlay is open");
        game.Tick(new GameInput(Magic: true));
        Assert.That(game.PuzzleOverlayOpen, Is.False);
        Assert.That(game.Hero.Invulnerable, Is.GreaterThanOrEqualTo(RunePuzzleDirector.ExitInvulnerableTicks - 1));
    }

    [Test]
    public void StageOneAndTwoRewardsGrantOnePotionWithoutDoubleClaiming()
    {
        foreach (var area in new[] { 0, 1 })
        {
            var game = new Game(new ArcadeData(ArcadeData.AssetDirectory, area));
            var before = game.Potions;
            game.RuneChests.ForceOpen(game.Hero);
            game.RuneChests.GrantReward();
            game.RuneChests.Chest.Solved = true;
            Assert.That(game.Potions, Is.EqualTo(before + 1));
            game.RuneChests.GrantReward();
            Assert.That(game.Potions, Is.EqualTo(before + 1));
        }
    }

    [Test]
    public void StageThreeBirthdayRewardRefillsHealthAndMagicOnce()
    {
        var game = new Game(new ArcadeData(ArcadeData.AssetDirectory, 2));
        game.Hero.Health = 8;
        game.Potions = 1;
        game.SyncPlayer1Resources();
        game.RuneChests.ForceSolveForCapture();
        Assert.That(game.RuneChests.BirthdayVisible, Is.True);
        Assert.That(RunePuzzleDirector.BirthdayTitle, Is.EqualTo("HAPPY BIRTHDAY IDO!"));
        Assert.That(game.Hero.Health, Is.EqualTo(game.HeroHealthLimit));
        Assert.That(game.Potions, Is.EqualTo(game.Character.PotionCapacity));
        game.Hero.Health = 10;
        game.Potions = 2;
        game.RuneChests.GrantReward();
        Assert.That(game.Hero.Health, Is.EqualTo(10), "birthday gift cannot be claimed twice");
        Assert.That(game.Potions, Is.EqualTo(2));
    }

    [Test]
    public void ChestModelIsRegisteredBesideTheOtherLive3DProps()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", "3D", "props", "rune_puzzle_chest.glb");
        Assert.That(File.Exists(path), Is.True);
        var catalog = Assets3DCatalog.CreateDefault();
        Assert.That(catalog.TryResolveModel(RunePuzzleDirector.ModelPath), Is.Not.Null);
        var manifest = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Assets", "3D", "manifest.json"));
        Assert.That(manifest, Does.Contain("props/rune_puzzle_chest.glb"));
    }

    [Test]
    public void ChestRenderScaleIsTwentyFivePercentOfThePreviousArcadeHeight()
    {
        Assert.That(RunePuzzleDirector.RenderScale, Is.EqualTo(0.25f));
        Assert.That(RunePuzzleDirector.UnscaledHeightArcade,
            Is.EqualTo(RunePuzzleDirector.HeightMeters * RunePuzzleDirector.ArcadeUnitsPerMeter).Within(0.0001f));
        Assert.That(RunePuzzleDirector.HeightArcade,
            Is.EqualTo(RunePuzzleDirector.UnscaledHeightArcade * 0.25f).Within(0.0001f));
        Assert.That(RunePuzzleDirector.HeightArcade, Is.LessThan(Stage1Environment3D.HeroHeightArcade * 0.3f),
            "the compact chest stays well below Ido");
        Assert.That(RunePuzzleDirector.ClassicPromptLift, Is.EqualTo(18));
        Assert.That(RunePuzzleDirector.HdPromptLift, Is.EqualTo(52f));
        Assert.That(RunePuzzleDirector.ClassicShimmerRadius, Is.EqualTo(2));
        Assert.That(RunePuzzleDirector.InteractRangeX, Is.EqualTo(38));
        Assert.That(RunePuzzleDirector.InteractRangeZ, Is.EqualTo(22));
    }

    [Test]
    public void RiggedChestGlbCarriesChestRigSkinAndLidClips()
    {
        var cache = new GltfModelCache(Assets3DCatalog.CreateDefault());
        var model = cache.TryLoad(RunePuzzleDirector.ModelPath);
        Assert.That(model, Is.Not.Null);
        Assert.That(model.Skinned, Is.True, "the chest must load through the skinned glTF path");
        Assert.That(model.JointCount, Is.GreaterThanOrEqualTo(2));
        Assert.That(model.ClipIndex.ContainsKey(RunePuzzleDirector.ClosedClip), Is.True);
        Assert.That(model.ClipIndex.ContainsKey(RunePuzzleDirector.OpenClip), Is.True);
        Assert.That(model.ClipIndex.ContainsKey(RunePuzzleDirector.OpenedClip), Is.True);
        Assert.That(model.ClipDuration[RunePuzzleDirector.OpenClip], Is.EqualTo(0.8f).Within(0.02f));
        Assert.That(model.Primitives.Any(p => p.Joints != null && p.Weights != null), Is.True);
    }

    [Test]
    public void OpenClipSwingsTheLidBoneAndOpenedPoseHoldsIt()
    {
        var cache = new GltfModelCache(Assets3DCatalog.CreateDefault());
        var model = cache.TryLoad(RunePuzzleDirector.ModelPath);
        var pose = new RuneChestAnimator(model);
        pose.Apply(RunePuzzleDirector.ClosedClip, 0f);
        var closed = SkinLidSample(model, pose);
        pose.Apply(RunePuzzleDirector.OpenClip, 0.4f);
        var mid = SkinLidSample(model, pose);
        pose.Apply(RunePuzzleDirector.OpenedClip, 0f);
        var opened = SkinLidSample(model, pose);
        Assert.That(Vector3.Distance(closed, mid), Is.GreaterThan(0.05f), "the lid mesh swings during Open");
        Assert.That(Vector3.Distance(closed, opened), Is.GreaterThan(0.08f), "Opened holds the swung lid");
        Assert.That(opened.Z, Is.LessThan(closed.Z - 0.04f), "the lid swings backward around the rear hinge");
    }

    [Test]
    public void ChestLidStaysClosedUntilSolvedThenOpensOverPointEightSecondsAndHolds()
    {
        var game = new Game(new ArcadeData(ArcadeData.AssetDirectory, 0));
        Assert.That(game.RuneChests.LidPhase, Is.EqualTo(RuneChestLidPhase.Closed));
        Assert.That(game.RuneChests.LidClip, Is.EqualTo(RunePuzzleDirector.ClosedClip));

        game.RuneChests.ForceSolveForCapture();
        Assert.That(game.RuneChests.Chest.Solved, Is.True);
        Assert.That(game.RuneChests.LidPhase, Is.EqualTo(RuneChestLidPhase.Opening));
        Assert.That(game.RuneChests.LidClip, Is.EqualTo(RunePuzzleDirector.OpenClip));
        Assert.That(game.RuneChests.LidClipTime, Is.EqualTo(0f).Within(0.0001f));

        var halfTicks = RunePuzzleDirector.OpenDurationTicks / 2;
        for (var i = 0; i < halfTicks; i++)
            game.Tick(default);
        Assert.That(game.RuneChests.LidPhase, Is.EqualTo(RuneChestLidPhase.Opening));
        Assert.That(game.RuneChests.LidClip, Is.EqualTo(RunePuzzleDirector.OpenClip));
        Assert.That(game.RuneChests.LidClipTime, Is.EqualTo(0.4f).Within(0.02f));

        for (var i = 0; i < RunePuzzleDirector.OpenDurationTicks; i++)
            game.Tick(default);
        Assert.That(game.RuneChests.LidPhase, Is.EqualTo(RuneChestLidPhase.Opened));
        Assert.That(game.RuneChests.LidClip, Is.EqualTo(RunePuzzleDirector.OpenedClip));

        for (var i = 0; i < 30; i++)
            game.Tick(default);
        Assert.That(game.RuneChests.LidPhase, Is.EqualTo(RuneChestLidPhase.Opened));
        Assert.That(game.RuneChests.LidClip, Is.EqualTo(RunePuzzleDirector.OpenedClip));
        Assert.That(game.RuneChests.LidClip, Is.Not.EqualTo(RunePuzzleDirector.ClosedClip),
            "a solved chest never returns to the closed lid");
    }

    [Test]
    public void SolvingLightsOutStartsTheOpenClipWhenThePlayfieldReturns()
    {
        var game = new Game(new ArcadeData(ArcadeData.AssetDirectory, 0));
        PlaceHero(game, game.RuneChests.Chest);
        game.Tick(new GameInput(Attack: true));
        Assert.That(game.PuzzleOverlayOpen, Is.True);
        Assert.That(game.RuneChests.LidPhase, Is.EqualTo(RuneChestLidPhase.Closed));

        var solution = LightsOutPuzzle.ShortestSolution(game.RuneChests.LightsOut.Lit);
        Assert.That(solution, Is.Not.Null.And.Not.Empty);
        foreach (var tile in solution)
        {
            MoveLightsOutCursor(game, tile);
            game.Tick(new GameInput(Attack: true));
            game.Tick(default);
        }

        Assert.That(game.RuneChests.Chest.Solved, Is.True);
        Assert.That(game.PuzzleOverlayOpen, Is.False);
        Assert.That(game.RuneChests.LidPhase, Is.EqualTo(RuneChestLidPhase.Opening));
        Assert.That(game.RuneChests.LidClip, Is.EqualTo(RunePuzzleDirector.OpenClip));
    }

    private static Vector3 SkinLidSample(GltfModel model, RuneChestAnimator pose)
    {
        var bones = pose.Bones();
        GltfPrimitive lid = null;
        var best = -1;
        var bestWeight = 0f;
        foreach (var primitive in model.Primitives)
        {
            var count = primitive.Positions.Length / 3;
            for (var i = 0; i < count; i++)
            {
                for (var k = 0; k < 4; k++)
                {
                    if (primitive.Joints[i * 4 + k] != 1)
                        continue;
                    var weight = primitive.Weights[i * 4 + k];
                    if (weight > bestWeight)
                    {
                        bestWeight = weight;
                        best = i;
                        lid = primitive;
                    }
                }
            }
        }
        Assert.That(lid, Is.Not.Null, "the GLB skins lid vertices to ChestLid");
        var positions = new float[lid.Positions.Length];
        var normals = new float[lid.Normals.Length];
        GltfModelCache.Skin(lid, bones, positions, normals);
        return new Vector3(positions[best * 3], positions[best * 3 + 1], positions[best * 3 + 2]);
    }

    private static void MoveLightsOutCursor(Game game, int tile)
    {
        var puzzle = game.RuneChests.LightsOut;
        while (puzzle.Cursor % 3 != tile % 3)
        {
            game.Tick(new GameInput(X: Math.Sign(tile % 3 - puzzle.Cursor % 3)));
            game.Tick(default);
        }
        while (puzzle.Cursor / 3 != tile / 3)
        {
            game.Tick(new GameInput(Z: Math.Sign(tile / 3 - puzzle.Cursor / 3)));
            game.Tick(default);
        }
    }

    private static void PlaceHero(Game game, RuneChest chest)
    {
        game.Hero.X = chest.X;
        game.Hero.Z = chest.Z + 8;
        game.Hero.Y = game.Ground(game.Hero.X, game.Hero.Z);
        game.Hero.SetState(FighterState.Idle, game.Hero.Moves.Idle);
    }
}
