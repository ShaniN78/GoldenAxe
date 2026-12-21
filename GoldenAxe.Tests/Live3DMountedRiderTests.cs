using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using NUnit.Framework;
using SkiaSharp;

namespace GoldenAxe.Tests;

public class Live3DMountedRiderTests
{
    [TestCase(0, 0)]
    [TestCase(1, 0)]
    [TestCase(2, 1)]
    [TestCase(0, 2)]
    public void MountedHeroUsesRidingPoseAndHidesClassicAndHdRiderSprites(int character, int mountIndex)
    {
        ActorKind[] kinds = [ActorKind.Chicken, ActorKind.BlueDragon, ActorKind.RedDragon];
        int[] palettes = [0x23, 0x43, 0x44];
        var mountKind = kinds[mountIndex];
        var palette = palettes[mountIndex];
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data, character);
        var mount = MountHero(game, mountKind, palette);
        var snapshot = SceneExtractor.Extract(game, null);
        var rider = snapshot.Actors.First(a => a.Id == game.Hero.Id);
        var beast = snapshot.Actors.First(a => a.Id == mount.Id);

        Assert.That(rider.Mounted, Is.True);
        Assert.That(rider.Facing, Is.EqualTo(mount.Facing));
        Assert.That(rider.SeatLift, Is.EqualTo(Live3DMount.SeatLift(mountKind, ActorKind.Hero, game.Hero.Palette)).Within(0.01));
        Assert.That(rider.Y, Is.EqualTo(mount.Y - rider.SeatLift).Within(0.01));
        var (fx, fz) = ObliqueCamera.ArcadeForward(mount.Facing, mixamoOrDragon: true);
        var length = MathF.Sqrt(fx * fx + fz * fz);
        var offset = Live3DMount.SeatOffsetForward(mountKind);
        Assert.That(rider.X, Is.EqualTo(mount.X + offset * fx / length).Within(0.05));
        Assert.That(rider.Z, Is.EqualTo(mount.Z + offset * fz / length).Within(0.05));
        Assert.That(AnimationDriver.SelectClip(rider, game.Character.Moves), Is.EqualTo(Live3DClip.Ride));
        Assert.That(beast.Mounted, Is.False);

        var riderFrame = RiderFrame(data, mount);
        var visible = Draw(data, game, hide: null);
        Assert.That(visible.Log.Sprites.Any(s => s.FrameIndex == riderFrame), Is.True,
            "Classic/HD must still submit the mounted rider sprite");

        var hidden = Draw(data, game, hide: actor => actor.Kind == ActorKind.Hero || actor.IsMount);
        Assert.That(hidden.Log.Sprites.Any(s => s.FrameIndex == riderFrame), Is.False,
            "Live 3D must hide the classic/HD rider overlay");
        Assert.That(hidden.Bgra.SequenceEqual(visible.Bgra), Is.False);
    }

    [Test]
    public void MountedEnemyRiderIsSubmittedAsA3DRidingActor()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        var amazon = game.Add(ActorKind.Amazon, Moves.Amazon, 0x63, 16, game.Hero.X + 40, game.Hero.Z);
        var dragon = game.Add(ActorKind.BlueDragon, Moves.AmazonDragon, 0x43, 16, amazon.X, amazon.Z);
        amazon.Y = dragon.Y = game.Ground(amazon.X, amazon.Z);
        amazon.Mount = dragon;
        dragon.Rider = amazon;
        amazon.Facing = dragon.Facing = -1;

        var snapshot = SceneExtractor.Extract(game, null);
        var rider = snapshot.Actors.First(a => a.Id == amazon.Id);
        Assert.That(rider.Mounted, Is.True);
        Assert.That(rider.Facing, Is.EqualTo(-1));
        Assert.That(AnimationDriver.SelectClip(rider, Moves.Amazon), Is.EqualTo(Live3DClip.Ride));

        var catalog = Catalog();
        Assert.That(catalog.TryBind(ActorKind.Amazon, amazon.Palette)?.Model, Is.EqualTo("characters/amazon.glb"));
        var models = new GltfModelCache(catalog);
        var software = new Software3DRasterizer(catalog, models);
        Assert.That(software.TryRender(snapshot, game), Is.True);
        Assert.That(Live3DCoverage.ActorHasPixels(software.Readback, Software3DRasterizer.Width, Software3DRasterizer.Height,
            rider, snapshot), Is.True, "3D Amazon rider must shade pixels on the mount");
    }

    [Test]
    public void Live3DMountedHeroKeepsSeatThroughJumpAndReturnsToFootPoseOnDismount()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        var chicken = MountHero(game, ActorKind.Chicken, 0x23);
        game.Tick(new GameInput(Jump: true));
        Assert.That(game.Hero.Mount, Is.SameAs(chicken));
        var jumping = SceneExtractor.Extract(game, null).Actors.First(a => a.Id == game.Hero.Id);
        Assert.That(jumping.Mounted, Is.True);
        Assert.That(AnimationDriver.SelectClip(jumping, Moves.Ax), Is.EqualTo(Live3DClip.Ride));
        Assert.That(jumping.Y, Is.EqualTo(chicken.Y - jumping.SeatLift).Within(0.01));
        Assert.That(jumping.Mounted, Is.True);

        chicken.Rider = null;
        game.Hero.Mount = null;
        game.Hero.Y = game.Ground(game.Hero.X, game.Hero.Z);
        game.Hero.SetState(FighterState.Idle, Moves.Ax.Idle);
        var dismounted = SceneExtractor.Extract(game, null).Actors.First(a => a.Id == game.Hero.Id);
        Assert.That(dismounted.Mounted, Is.False);
        Assert.That(dismounted.SeatLift, Is.EqualTo(0));
        Assert.That(AnimationDriver.SelectClip(dismounted, Moves.Ax), Is.EqualTo(Live3DClip.Idle));
    }

    [Test]
    public void Live3DPresenterSuppressesMountedRiderSpritesAfterDrawingThe3DPair()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        var chicken = MountHero(game, ActorKind.Chicken, 0x23);
        game.Tick(default);

        var presenter = new Live3DPresenter(HdPresenter.CreateDefault());
        Assert.That(presenter.TryInitialize(), Is.True);
        var screen = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, data.Palette);
        var renderer = new ArcadeRenderer(data);
        var log = new HdDrawLog { Catalog = HdPresenter.CreateDefault().Catalog };
        renderer.HdLog = log;
        renderer.HideLive3DActor = actor => presenter.ShouldRender3D(actor, game);
        renderer.Draw(screen, game, effects: false);
        var classic = new int[ArcadeData.Width * ArcadeData.Height];
        screen.CopyToBgra(classic);
        var dest = new int[ArcadeData.Width * HdAssetKeys.Scale * ArcadeData.Height * HdAssetKeys.Scale];
        Assert.That(presenter.Present(classic, log, game, dest), Is.True);
        Assert.That(presenter.ShouldSuppressSprite(game.Hero, game), Is.True);
        Assert.That(presenter.ShouldSuppressSprite(chicken, game), Is.True);
        Assert.That(presenter.NeedsSpriteRestore(game), Is.False);

        renderer.HideLive3DActor = actor => presenter.ShouldSuppressSprite(actor, game);
        log.Clear();
        renderer.Draw(screen, game, effects: false);
        Assert.That(log.Sprites.Any(s => s.FrameIndex == RiderFrame(data, chicken)), Is.False);
        presenter.Dispose();
    }

    [Test]
    public void ClassicAndHdMountedDrawsKeepTheRiderSprite()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        var chicken = MountHero(game, ActorKind.Chicken, 0x23);
        var drawn = Draw(data, game, hide: null, effects: true);
        Assert.That(drawn.Log.Sprites.Any(s => s.FrameIndex == RiderFrame(data, chicken)), Is.True);

        var hd = HdPresenter.CreateDefault();
        var dest = new int[ArcadeData.Width * HdAssetKeys.Scale * ArcadeData.Height * HdAssetKeys.Scale];
        hd.Present(drawn.Bgra, ArcadeData.Width, ArcadeData.Height, drawn.Log, dest);
        Assert.That(dest.Any(p => ((p >> 24) & 255) == 255), Is.True);
    }

    [Test]
    public void Stage1Live3DShowsIdoSeatedOnTheChickenLeg()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        MountHero(game, ActorKind.Chicken, 0x23);
        game.Tick(default);

        var presenter = new Live3DPresenter(HdPresenter.CreateDefault());
        Assert.That(presenter.TryInitialize(), Is.True);
        var screen = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, data.Palette);
        var renderer = new ArcadeRenderer(data);
        var log = new HdDrawLog { Catalog = HdPresenter.CreateDefault().Catalog };
        renderer.HdLog = log;
        renderer.HideLive3DActor = actor => presenter.ShouldRender3D(actor, game);
        renderer.Draw(screen, game, effects: true);
        var classic = new int[ArcadeData.Width * ArcadeData.Height];
        screen.CopyToBgra(classic);
        var dest = new int[ArcadeData.Width * HdAssetKeys.Scale * ArcadeData.Height * HdAssetKeys.Scale];
        Assert.That(presenter.Present(classic, log, game, dest), Is.True);
        if (presenter.NeedsSpriteRestore(game))
        {
            renderer.HideLive3DActor = actor => presenter.ShouldSuppressSprite(actor, game);
            log.Clear();
            renderer.Draw(screen, game, effects: true);
            screen.CopyToBgra(classic);
            Assert.That(presenter.Present(classic, log, game, dest), Is.True);
        }

        var snapshot = SceneExtractor.Extract(game, log);
        var rider = snapshot.Actors.First(a => a.Kind == ActorKind.Hero);
        Assert.That(rider.Mounted, Is.True);
        Assert.That(AnimationDriver.SelectClip(rider, Moves.Ax), Is.EqualTo(Live3DClip.Ride));
        Assert.That(log.Sprites.Any(s => s.FrameIndex == RiderFrame(data, game.Hero.Mount)), Is.False);

        Directory.CreateDirectory("/opt/cursor/artifacts");
        SaveBgra("/opt/cursor/artifacts/stage1_mounted_ido_chickenleg.png", dest,
            ArcadeData.Width * HdAssetKeys.Scale, ArcadeData.Height * HdAssetKeys.Scale);
        presenter.Dispose();
    }

    private static Fighter MountHero(Game game, ActorKind mountKind, int palette)
    {
        var hero = game.Hero;
        var moves = mountKind == ActorKind.Chicken ? game.Character.MountedMoves : game.Character.RidingMoves(mountKind);
        var mount = game.Add(mountKind, moves, palette, 99, hero.X, hero.Z);
        mount.Y = game.Ground(mount.X, mount.Z);
        hero.Mount = mount;
        mount.Rider = hero;
        hero.X = mount.X;
        hero.Y = mount.Y;
        hero.Z = mount.Z;
        hero.Facing = mount.Facing = 1;
        return mount;
    }

    private static int RiderFrame(ArcadeData data, Fighter mount)
    {
        Assert.That(data.Riders.TryGetValue(mount.Animation.Address, out var riders), Is.True);
        return riders[Math.Min(mount.Animation.Index, riders.Length - 1)][0];
    }

    private static Assets3DCatalog Catalog() =>
        new([Path.Combine(AppContext.BaseDirectory, "Assets", "3D")]);

    private static (int[] Bgra, HdDrawLog Log) Draw(ArcadeData data, Game game, Func<Fighter, bool> hide, bool effects = false)
    {
        var screen = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, data.Palette);
        var renderer = new ArcadeRenderer(data) { HideLive3DActor = hide };
        var log = new HdDrawLog { Catalog = HdPresenter.CreateDefault().Catalog };
        renderer.HdLog = log;
        renderer.Draw(screen, game, effects);
        var bgra = new int[ArcadeData.Width * ArcadeData.Height];
        screen.CopyToBgra(bgra);
        return (bgra, log);
    }

    private static void SaveBgra(string path, int[] pixels, int width, int height)
    {
        using var bmp = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        var bytes = new byte[pixels.Length * 4];
        Buffer.BlockCopy(pixels, 0, bytes, 0, bytes.Length);
        Marshal.Copy(bytes, 0, bmp.GetPixels(), bytes.Length);
        using var img = SKImage.FromBitmap(bmp);
        using var dataPng = img.Encode(SKEncodedImageFormat.Png, 100);
        using var fs = File.Create(path);
        dataPng.SaveTo(fs);
    }
}
