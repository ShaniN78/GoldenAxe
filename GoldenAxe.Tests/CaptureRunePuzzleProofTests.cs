using System;
using System.IO;
using System.Runtime.InteropServices;
using NUnit.Framework;
using SkiaSharp;

namespace GoldenAxe.Tests;

[Explicit("Writes rune puzzle chest proof frames for the pull request.")]
public class CaptureRunePuzzleProofTests
{
    [TearDown]
    public void RestoreWorlds()
    {
        Stage1Environment3D.Enabled = true;
        Stage2Environment3D.Enabled = true;
        Stage3Environment3D.Enabled = true;
    }

    [Test]
    public void CaptureRuneChestPuzzleAndBirthdayProofFrames()
    {
        Live3DCameraTuner.Reset();
        Stage1Environment3D.Enabled = true;
        Stage2Environment3D.Enabled = true;
        Stage3Environment3D.Enabled = true;
        Directory.CreateDirectory("/opt/cursor/artifacts");

        var stage1World = ApproachChest(0);
        SavePresent(stage1World.data, stage1World.game, "/opt/cursor/artifacts/puzzle_chest_in_stage1.png", overlay: false);
        var stage1 = OpenChest(0, mastermindGuesses: 0, conduitTurns: 0);
        SavePresent(stage1.data, stage1.game, "/opt/cursor/artifacts/puzzle_lights_out_overlay.png", overlay: true);

        var stage2 = OpenChest(1, mastermindGuesses: 2, conduitTurns: 0);
        SavePresent(stage2.data, stage2.game, "/opt/cursor/artifacts/puzzle_mastermind_overlay.png", overlay: true);

        var stage3 = OpenChest(2, mastermindGuesses: 0, conduitTurns: 3);
        SavePresent(stage3.data, stage3.game, "/opt/cursor/artifacts/puzzle_conduit_overlay.png", overlay: true);

        stage3.game.RuneChests.ForceSolveForCapture();
        SavePresent(stage3.data, stage3.game, "/opt/cursor/artifacts/puzzle_happy_birthday_ido.png", overlay: true);

        Assert.That(File.Exists("/opt/cursor/artifacts/puzzle_chest_in_stage1.png"), Is.True);
        Assert.That(File.Exists("/opt/cursor/artifacts/puzzle_lights_out_overlay.png"), Is.True);
        Assert.That(File.Exists("/opt/cursor/artifacts/puzzle_mastermind_overlay.png"), Is.True);
        Assert.That(File.Exists("/opt/cursor/artifacts/puzzle_conduit_overlay.png"), Is.True);
        Assert.That(File.Exists("/opt/cursor/artifacts/puzzle_happy_birthday_ido.png"), Is.True);
    }

    [Test]
    public void CaptureSmallClosedAndOpenedStage1Frames()
    {
        Live3DCameraTuner.Reset();
        Stage1Environment3D.Enabled = true;
        Directory.CreateDirectory("/opt/cursor/artifacts");

        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        var chest = game.RuneChests.Chest;
        game.Hero.X = chest.X - 20;
        game.Hero.Z = chest.Z + 8;
        game.Hero.Y = game.Ground(game.Hero.X, game.Hero.Z);
        game.Hero.Facing = 1;
        game.Hero.SetState(FighterState.Idle, game.Hero.Moves.Idle);
        for (var i = 0; i < 28; i++)
            game.Tick(default);
        SavePresent(data, game, "/opt/cursor/artifacts/chest_small_closed_stage1.png", overlay: false);

        game.Hero.X = chest.X;
        game.Hero.Z = chest.Z + 6;
        game.Hero.Y = game.Ground(game.Hero.X, game.Hero.Z);
        game.Tick(new GameInput(Attack: true));
        game.Tick(default);
        Assert.That(game.PuzzleOverlayOpen, Is.True);
        var solution = LightsOutPuzzle.ShortestSolution(game.RuneChests.LightsOut.Lit);
        foreach (var tile in solution)
        {
            while (game.RuneChests.LightsOut.Cursor % 3 != tile % 3)
            {
                game.Tick(new GameInput(X: Math.Sign(tile % 3 - game.RuneChests.LightsOut.Cursor % 3)));
                game.Tick(default);
            }
            while (game.RuneChests.LightsOut.Cursor / 3 != tile / 3)
            {
                game.Tick(new GameInput(Z: Math.Sign(tile / 3 - game.RuneChests.LightsOut.Cursor / 3)));
                game.Tick(default);
            }
            game.Tick(new GameInput(Attack: true));
            game.Tick(default);
        }
        Assert.That(game.RuneChests.Chest.Solved, Is.True);
        for (var i = 0; i < RunePuzzleDirector.OpenDurationTicks + 8; i++)
            game.Tick(default);
        Assert.That(game.RuneChests.LidPhase, Is.EqualTo(RuneChestLidPhase.Opened));
        game.Hero.X = chest.X - 20;
        game.Hero.Z = chest.Z + 8;
        game.Hero.Y = game.Ground(game.Hero.X, game.Hero.Z);
        game.Hero.Facing = 1;
        game.Hero.SetState(FighterState.Idle, game.Hero.Moves.Idle);
        for (var i = 0; i < 8; i++)
            game.Tick(default);
        SavePresent(data, game, "/opt/cursor/artifacts/chest_small_opened_stage1.png", overlay: false);

        Assert.That(File.Exists("/opt/cursor/artifacts/chest_small_closed_stage1.png"), Is.True);
        Assert.That(File.Exists("/opt/cursor/artifacts/chest_small_opened_stage1.png"), Is.True);
    }

    private static (ArcadeData data, Game game) ApproachChest(int area)
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, area);
        var game = new Game(data);
        var chest = game.RuneChests.Chest;
        game.Hero.X = chest.X - 34;
        game.Hero.Z = chest.Z + 14;
        game.Hero.Y = game.Ground(game.Hero.X, game.Hero.Z);
        game.Hero.SetState(FighterState.Idle, game.Hero.Moves.Idle);
        for (var i = 0; i < 16; i++)
            game.Tick(default);
        return (data, game);
    }

    private static (ArcadeData data, Game game) OpenChest(int area, int mastermindGuesses, int conduitTurns)
    {
        var (data, game) = ApproachChest(area);
        var chest = game.RuneChests.Chest;
        game.Hero.X = chest.X;
        game.Hero.Z = chest.Z + 6;
        game.Hero.Y = game.Ground(game.Hero.X, game.Hero.Z);
        game.Tick(new GameInput(Attack: true));
        game.Tick(default);
        Assert.That(game.PuzzleOverlayOpen, Is.True);

        if (mastermindGuesses > 0)
        {
            game.RuneChests.Mastermind.Current[0] = RuneKind.Flame;
            game.RuneChests.Mastermind.Current[1] = RuneKind.Frost;
            game.RuneChests.Mastermind.Current[2] = RuneKind.Earth;
            game.RuneChests.Mastermind.Current[3] = RuneKind.Wind;
            game.Tick(new GameInput(Attack: true));
            game.Tick(default);
            game.RuneChests.Mastermind.Current[0] = RuneKind.Void;
            game.RuneChests.Mastermind.Current[1] = RuneKind.Wind;
            game.RuneChests.Mastermind.Current[2] = RuneKind.Earth;
            game.RuneChests.Mastermind.Current[3] = RuneKind.Frost;
            game.Tick(new GameInput(Attack: true));
            game.Tick(default);
        }

        for (var i = 0; i < conduitTurns; i++)
        {
            game.Tick(new GameInput(Attack: true));
            game.Tick(default);
            game.Tick(new GameInput(X: 1));
            game.Tick(default);
        }

        return (data, game);
    }

    private static void SavePresent(ArcadeData data, Game game, string path, bool overlay)
    {
        var hd = HdPresenter.CreateDefault();
        using var presenter = new Live3DPresenter(hd);
        Assert.That(presenter.TryInitialize(), Is.True, presenter.FallbackReason);
        var effects = new PresentationEffects();
        effects.Update(game, 1f / 60f, world3D: true);
        presenter.Lighting = effects.Rig;
        presenter.Particles = effects.Pool;
        var screen = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, data.Palette);
        var renderer = new ArcadeRenderer(data)
        {
            HideLive3DActor = actor => presenter.ShouldRender3D(actor, game),
            HdLog = new HdDrawLog { Catalog = hd.Catalog }
        };
        renderer.Draw(screen, game, effects: true);
        var classic = new int[ArcadeData.Width * ArcadeData.Height];
        screen.CopyToBgra(classic);
        var dest = new int[ArcadeData.Width * HdAssetKeys.Scale * ArcadeData.Height * HdAssetKeys.Scale];
        Assert.That(presenter.Present(classic, renderer.HdLog, game, dest), Is.True);
        effects.Composite(dest, ArcadeData.Width * HdAssetKeys.Scale, ArcadeData.Height * HdAssetKeys.Scale, game, world3D: true);
        if (overlay || game.RuneChests.PromptVisible)
            RunePuzzleOverlay.DrawPresented(dest, ArcadeData.Width * HdAssetKeys.Scale, ArcadeData.Height * HdAssetKeys.Scale, game);
        SaveBgra(path, dest, ArcadeData.Width * HdAssetKeys.Scale, ArcadeData.Height * HdAssetKeys.Scale);
    }

    private static void SaveBgra(string path, int[] pixels, int width, int height)
    {
        using var bmp = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        var bytes = new byte[pixels.Length * 4];
        Buffer.BlockCopy(pixels, 0, bytes, 0, bytes.Length);
        Marshal.Copy(bytes, 0, bmp.GetPixels(), bytes.Length);
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        using var fs = File.Create(path);
        data.SaveTo(fs);
    }
}
