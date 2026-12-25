using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using NUnit.Framework;
using SharpGLTF.Schema2;
using SkiaSharp;

namespace GoldenAxe.Tests;

public class Live3DPhase3BakedClipTests
{
    private static readonly string[] CombatClips =
        ["Idle", "Walk", "Run", "Jump", "Attack", "JumpAttack", "Dash", "Magic", "Hurt", "Sleep"];
    private static readonly string[] HeroV2Clips =
        ["Idle", "Walk", "Run", "Jump", "Attack", "JumpAttack", "Plunge", "Dash", "Magic", "Hurt", "Sleep"];
    private static readonly string[] VillagerClips = ["Idle", "Walk", "Run", "Cry", "Hurt", "Sleep"];
    private static readonly string[] MountClips = ["Idle", "Walk", "Run", "Attack", "Hurt"];

    private static readonly (string File, string[] Clips, int Joints, int Texture)[] Cast =
    [
        ("characters/ido.glb", HeroV2Clips, 28, 4096),
        ("characters/hero_amazon.glb", HeroV2Clips, 28, 4096),
        ("characters/shani.glb", HeroV2Clips, 28, 4096),
        ("characters/tyris.glb", CombatClips, 28, 1024),
        ("characters/gilius.glb", CombatClips, 28, 1024),
        ("characters/heninger.glb", CombatClips, 28, 1024),
        ("characters/longmoan.glb", CombatClips, 28, 1024),
        ("characters/amazon.glb", CombatClips, 28, 1024),
        ("characters/skeleton.glb", CombatClips, 28, 1024),
        ("characters/armored_skeleton.glb", CombatClips, 28, 1024),
        ("characters/knight.glb", CombatClips, 28, 1024),
        ("characters/bad_brother.glb", CombatClips, 28, 1024),
        ("characters/death_adder.glb", CombatClips, 28, 1024),
        ("characters/alex.glb", CombatClips, 28, 1024),
        ("characters/thief_gnome.glb", ["Idle", "Walk", "Run", "Jump", "Hurt", "Sleep"], 28, 1024),
        ("characters/villager_man.glb", VillagerClips, 28, 1024),
        ("characters/villager_woman.glb", VillagerClips, 28, 1024),
        ("characters/villager_boy.glb", VillagerClips, 28, 1024),
        ("characters/villager_girl.glb", VillagerClips, 28, 1024),
        ("characters/king.glb", VillagerClips, 28, 1024),
        ("characters/princess.glb", VillagerClips, 28, 1024),
        ("characters/chicken_leg.glb", MountClips, 18, 1024),
        ("characters/dragon.glb", MountClips, 75, 1024),
        ("characters/red_dragon.glb", MountClips, 22, 1024)
    ];

    [Test]
    public void EveryTrackedHumanoidAndMountLoadsWithBakedClipsAndGroundedBounds()
    {
        var catalog = Catalog();
        Assert.That(catalog.TryBind(ActorKind.RedDragon, 0x44)?.Model, Is.EqualTo("characters/red_dragon.glb"));
        Assert.That(catalog.TryBind(ActorKind.BlueDragon, 0x43)?.Model, Is.EqualTo("characters/dragon.glb"));

        var idoBytes = catalog.TryReadModel("characters/ido.glb");
        Assert.That(Convert.ToHexString(SHA256.HashData(idoBytes)).ToLowerInvariant(),
            Is.EqualTo("d3823e2df62dfcd5009a9416dd87689216c5efd2c9ee460280539cc95c3deabb"));

        foreach (var (file, clips, joints, texture) in Cast)
        {
            var bytes = catalog.TryReadModel(file);
            Assert.That(bytes, Is.Not.Null.And.Not.Empty, file);
            using var stream = new MemoryStream(bytes);
            var gltf = ModelRoot.ReadGLB(stream);
            var model = GltfModelCache.Decode(file, gltf);
            Assert.That(model.Primitives, Is.Not.Empty, file);
            Assert.That(model.Skinned, Is.True, file);
            Assert.That(model.FacesPlusZ, Is.True, file);
            Assert.That(model.JointCount, Is.EqualTo(joints), file);
            Assert.That(model.Texture, Is.Not.Null, file + " missing baseColorTexture");
            Assert.That(model.Texture.Width, Is.EqualTo(texture), file);
            Assert.That(model.Texture.Height, Is.EqualTo(texture), file);
            foreach (var clip in clips)
            {
                Assert.That(model.ClipIndex.ContainsKey(clip), Is.True, file + " missing " + clip);
                Assert.That(model.ClipDuration[clip], Is.GreaterThan(0.2f), file + " " + clip);
            }

            var minY = float.PositiveInfinity;
            var maxY = float.NegativeInfinity;
            foreach (var primitive in model.Primitives)
            {
                for (var i = 1; i < primitive.Positions.Length; i += 3)
                {
                    minY = Math.Min(minY, primitive.Positions[i]);
                    maxY = Math.Max(maxY, primitive.Positions[i]);
                }
            }
            Assert.That(minY, Is.GreaterThan(-0.05f).And.LessThan(0.08f), file + " rest pose must sit on the dirt, minY=" + minY);
            Assert.That(maxY, Is.GreaterThan(0.8f), file + " rest pose must have a readable height, maxY=" + maxY);
        }
    }

    [Test]
    public void AnimationStatesRouteToTheBakedClipNames()
    {
        var catalog = Catalog();
        var models = new GltfModelCache(catalog);
        var tyris = models.TryLoad("characters/tyris.glb");
        var villager = models.TryLoad("characters/villager_man.glb");
        var chicken = models.TryLoad("characters/chicken_leg.glb");
        var dragon = models.TryLoad("characters/dragon.glb");
        var red = models.TryLoad("characters/red_dragon.glb");
        var thief = models.TryLoad("characters/thief_gnome.glb");

        var idle = Actor(ActorKind.Hero, 0x14, FighterState.Idle);
        Assert.That(MixamoAnimator.BakedClipName(tyris, idle, Live3DClip.Idle), Is.EqualTo("Idle"));
        Assert.That(MixamoAnimator.BakedClipName(tyris, idle, Live3DClip.Walk), Is.EqualTo("Walk"));
        Assert.That(MixamoAnimator.BakedClipName(tyris, idle, Live3DClip.Run), Is.EqualTo("Run"));
        Assert.That(MixamoAnimator.BakedClipName(tyris, idle, Live3DClip.Slash), Is.EqualTo("Attack"));
        Assert.That(MixamoAnimator.BakedClipName(tyris, idle, Live3DClip.Sleep), Is.EqualTo("Sleep"));

        var crying = Actor(ActorKind.Villager, 0x42, FighterState.Idle, 0xa1ae);
        Assert.That(MixamoAnimator.BakedClipName(villager, crying, Live3DClip.Knockdown), Is.EqualTo("Cry"));
        var fleeing = Actor(ActorKind.Villager, 0x4d, FighterState.Fleeing);
        Assert.That(MixamoAnimator.BakedClipName(villager, fleeing, Live3DClip.Run), Is.EqualTo("Run"));

        var chickenAttack = Actor(ActorKind.Chicken, 0x23, FighterState.Attacking);
        Assert.That(MixamoAnimator.BakedClipName(chicken, chickenAttack, Live3DClip.Slash), Is.EqualTo("Attack"));
        var dragonAttack = Actor(ActorKind.BlueDragon, 0x43, FighterState.Attacking);
        Assert.That(MixamoAnimator.BakedClipName(dragon, dragonAttack, Live3DClip.Slash), Is.EqualTo("Attack"));
        var redAttack = Actor(ActorKind.RedDragon, 0x44, FighterState.Attacking);
        Assert.That(MixamoAnimator.BakedClipName(red, redAttack, Live3DClip.Slash), Is.EqualTo("Attack"));
        Assert.That(MixamoAnimator.BakedClipName(thief, Actor(ActorKind.Thief, 0x3c, FighterState.Idle), Live3DClip.Slash),
            Is.EqualTo("Idle"), "thief has no Attack clip, so Slash falls back to Idle");
    }

    [Test, Explicit("Generate Live 3D screenshot sheets under the NUnit work directory.")]
    public void WritePhase3ShowcasePngs()
    {
        Live3DCameraTuner.Reset();
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);

        using var idoSheet = new SKBitmap(1600, 720, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var idoCanvas = new SKCanvas(idoSheet);
        idoCanvas.Clear(new SKColor(18, 16, 14));
        using var paint = new SKPaint { Color = SKColors.White, TextSize = 22, IsAntialias = true };
        idoCanvas.DrawText("Ido Live 3D — uncrossed left-hand grip", 24, 32, paint);

        var idleRight = new Game(data);
        idleRight.Tick(default);
        idleRight.Hero.Facing = 1;
        SavePresent(data, idleRight, TestArtifacts.Output("ido_right.png", "phase3"));
        DrawCrop(idoCanvas, TestArtifacts.Output("ido_right.png", "phase3"), 20, 52, 500, 620, 150, 390, 280, 340);
        idoCanvas.DrawText("Facing right", 28, 700, paint);

        var idleLeft = new Game(data);
        idleLeft.Tick(default);
        idleLeft.Hero.Facing = -1;
        SavePresent(data, idleLeft, TestArtifacts.Output("ido_left.png", "phase3"));
        DrawCrop(idoCanvas, TestArtifacts.Output("ido_left.png", "phase3"), 540, 52, 500, 620, 150, 390, 280, 340);
        idoCanvas.DrawText("Facing left", 548, 700, paint);

        Live3DCameraTuner.SetYawDegrees(8f);
        var close = new Game(data);
        close.Tick(default);
        SavePresent(data, close, TestArtifacts.Output("ido_close.png", "phase3"));
        DrawCrop(idoCanvas, TestArtifacts.Output("ido_close.png", "phase3"), 1060, 52, 510, 620, 220, 430, 180, 180);
        idoCanvas.DrawText("Grip close-up", 1068, 700, paint);
        Live3DCameraTuner.Reset();
        SaveBitmap(idoSheet, TestArtifacts.Output("phase3_ido_left_grip.png"));

        using var cast = new SKBitmap(1920, 1080, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var castCanvas = new SKCanvas(cast);
        castCanvas.Clear(new SKColor(18, 16, 14));
        castCanvas.DrawText("Phase 3 baked cast and mounts", 24, 32, paint);

        var idoGame = new Game(data);
        idoGame.Tick(default);
        SavePresent(data, idoGame, TestArtifacts.Output("hero_ido.png", "phase3"));
        var tyrisData = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var tyrisGame = new Game(tyrisData, 1);
        tyrisGame.Tick(default);
        SavePresent(tyrisData, tyrisGame, TestArtifacts.Output("hero_tyris.png", "phase3"));
        var giliusData = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var giliusGame = new Game(giliusData, 2);
        giliusGame.Tick(default);
        SavePresent(giliusData, giliusGame, TestArtifacts.Output("hero_gilius.png", "phase3"));
        DrawCrop(castCanvas, TestArtifacts.Output("hero_ido.png", "phase3"), 20, 52, 150, 300, 150, 390, 280, 340);
        DrawCrop(castCanvas, TestArtifacts.Output("hero_tyris.png", "phase3"), 175, 52, 150, 300, 150, 390, 280, 340);
        DrawCrop(castCanvas, TestArtifacts.Output("hero_gilius.png", "phase3"), 330, 52, 150, 300, 150, 390, 280, 340);
        castCanvas.DrawText("Ido / Tyris / Gilius", 28, 370, paint);

        var foes = new Game(data);
        foes.Tick(default);
        Place(foes, ActorKind.Skeleton, Moves.Skeleton, 0x71, 50);
        Place(foes, ActorKind.BadBrother, Moves.Brother, 0x38, 110);
        Place(foes, ActorKind.DeathAdder, Moves.DeathAdder, 0x50, 180);
        SavePresent(data, foes, TestArtifacts.Output("foes.png", "phase3"));
        DrawCrop(castCanvas, TestArtifacts.Output("foes.png", "phase3"), 500, 52, 460, 300, 150, 380, 900, 360);
        castCanvas.DrawText("Skeleton / Bad Brother / Death Adder", 508, 370, paint);

        var opening = new Game(data, playOpening: true);
        for (var tick = 0; tick < 140; tick++)
            opening.Tick(default);
        SavePresent(data, opening, TestArtifacts.Output("cry.png", "phase3"));
        DrawCrop(castCanvas, TestArtifacts.Output("cry.png", "phase3"), 980, 52, 440, 300, 680, 430, 420, 300);
        castCanvas.DrawText("Crying villager", 988, 370, paint);

        var village = new ArcadeData(ArcadeData.AssetDirectory, 1);
        var flee = new Game(village);
        flee.Tick(default);
        Place(flee, ActorKind.Villager, Moves.Thief, 0x4d, 50);
        Place(flee, ActorKind.Villager, Moves.Thief, 0x4e, 100);
        foreach (var villager in flee.Actors.Where(a => a.Kind == ActorKind.Villager))
            villager.SetState(FighterState.Fleeing, Moves.Thief.Run);
        SavePresent(village, flee, TestArtifacts.Output("flee.png", "phase3"));
        DrawCrop(castCanvas, TestArtifacts.Output("flee.png", "phase3"), 1440, 52, 450, 300, 150, 380, 520, 360);
        castCanvas.DrawText("Fleeing villagers", 1448, 370, paint);

        var chickenGame = new Game(data);
        chickenGame.Tick(default);
        var chicken = chickenGame.Add(ActorKind.Chicken, chickenGame.Character.MountedMoves, 0x23, 99, chickenGame.Hero.X + 40, chickenGame.Hero.Z);
        chicken.Y = chickenGame.Ground(chicken.X, chicken.Z);
        chicken.Rider = chickenGame.Hero;
        chickenGame.Hero.Mount = chicken;
        chicken.SetState(FighterState.Attacking, chickenGame.Character.MountedMoves.Attacks[0], attack: true);
        chicken.Animation.Seek(Math.Min(3, chicken.Animation.Steps.Length - 1));
        SavePresent(data, chickenGame, TestArtifacts.Output("chicken.png", "phase3"));
        DrawCrop(castCanvas, TestArtifacts.Output("chicken.png", "phase3"), 20, 400, 600, 620, 180, 300, 520, 460);
        castCanvas.DrawText("Chicken Leg tail-whip", 28, 1048, paint);

        var blueGame = new Game(data);
        blueGame.Tick(default);
        var blue = blueGame.Add(ActorKind.BlueDragon, blueGame.Character.DragonMoves, 0x43, 99, blueGame.Hero.X + 50, blueGame.Hero.Z);
        blue.Y = blueGame.Ground(blue.X, blue.Z);
        blue.Rider = blueGame.Hero;
        blueGame.Hero.Mount = blue;
        blue.SetState(FighterState.Attacking, blueGame.Character.DragonMoves.Attacks[0], attack: true);
        blue.Animation.Seek(Math.Min(4, blue.Animation.Steps.Length - 1));
        SavePresent(data, blueGame, TestArtifacts.Output("blue.png", "phase3"));
        DrawCrop(castCanvas, TestArtifacts.Output("blue.png", "phase3"), 650, 400, 600, 620, 160, 280, 560, 500);
        castCanvas.DrawText("Blue Dragon fire-breath", 658, 1048, paint);

        var redGame = new Game(data);
        redGame.Tick(default);
        var red = redGame.Add(ActorKind.RedDragon, Moves.HeningerRedDragon, 0x44, 99, redGame.Hero.X + 50, redGame.Hero.Z);
        red.Y = redGame.Ground(red.X, red.Z);
        red.SetState(FighterState.Attacking, redGame.Character.RedDragonMoves.Attacks[0], attack: true);
        red.Animation.Seek(Math.Min(4, red.Animation.Steps.Length - 1));
        SavePresent(data, redGame, TestArtifacts.Output("red.png", "phase3"));
        DrawCrop(castCanvas, TestArtifacts.Output("red.png", "phase3"), 1280, 400, 610, 620, 160, 280, 560, 500);
        castCanvas.DrawText("Red Dragon fire-breath", 1288, 1048, paint);

        SaveBitmap(cast, TestArtifacts.Output("phase3_cast_and_mounts_showcase.png"));
        Assert.That(File.Exists(TestArtifacts.Output("phase3_ido_left_grip.png")), Is.True);
        Assert.That(File.Exists(TestArtifacts.Output("phase3_cast_and_mounts_showcase.png")), Is.True);
    }

    private static void Place(Game game, ActorKind kind, Moves moves, int palette, float dx)
    {
        var actor = game.Add(kind, moves, palette, 16, game.Hero.X + dx, game.Hero.Z);
        actor.Y = game.Ground(actor.X, actor.Z);
    }

    private static ActorSnapshot Actor(ActorKind kind, int palette, FighterState state, int address = 0) =>
        new(1, kind, palette, state, 0, 0, 0, 0, 1, address, 0, 0, 1, [1], [0], 0, true, -1, 0, 0, 0, 0);

    private static Assets3DCatalog Catalog() =>
        new([Path.Combine(AppContext.BaseDirectory, "Assets", "3D")]);

    private static void DrawCrop(SKCanvas canvas, string path, int x, int y, int w, int h, int sx, int sy, int sw, int sh)
    {
        using var bmp = SKBitmap.Decode(path);
        canvas.DrawBitmap(bmp, new SKRect(sx, sy, sx + sw, sy + sh), new SKRect(x, y, x + w, y + h));
    }

    private static void SavePresent(ArcadeData data, Game game, string path)
    {
        var presenter = new Live3DPresenter(HdPresenter.CreateDefault());
        Assert.That(presenter.TryInitialize(), Is.True);
        var screen = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, data.Palette);
        var renderer = new ArcadeRenderer(data)
        {
            HideLive3DActor = actor => presenter.ShouldRender3D(actor, game)
        };
        var log = new HdDrawLog { Catalog = HdPresenter.CreateDefault().Catalog };
        renderer.HdLog = log;
        renderer.Draw(screen, game, effects: true);
        var classic = new int[ArcadeData.Width * ArcadeData.Height];
        screen.CopyToBgra(classic);
        var dest = new int[ArcadeData.Width * HdAssetKeys.Scale * ArcadeData.Height * HdAssetKeys.Scale];
        Assert.That(presenter.Present(classic, log, game, dest), Is.True);
        SaveBgra(path, dest, ArcadeData.Width * HdAssetKeys.Scale, ArcadeData.Height * HdAssetKeys.Scale);
        presenter.Dispose();
    }

    private static void SaveBitmap(SKBitmap bmp, string path)
    {
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        using var fs = File.Create(path);
        data.SaveTo(fs);
    }

    private static void SaveBgra(string path, int[] pixels, int width, int height)
    {
        using var bmp = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        var bytes = new byte[pixels.Length * 4];
        System.Buffer.BlockCopy(pixels, 0, bytes, 0, bytes.Length);
        Marshal.Copy(bytes, 0, bmp.GetPixels(), bytes.Length);
        SaveBitmap(bmp, path);
    }
}
