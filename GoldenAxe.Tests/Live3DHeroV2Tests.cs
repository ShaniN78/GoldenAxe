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

public class Live3DHeroV2Tests
{
    private static readonly string[] HeroV2Clips =
        ["Idle", "Walk", "Run", "Jump", "Attack", "JumpAttack", "Plunge", "Dash", "Magic", "Hurt", "Sleep"];

    [SetUp]
    public void ResetCamera() => Live3DCameraTuner.Reset();

    [Test]
    public void BackupHeroAndEnemyAmazonGlbsStayPinned()
    {
        var catalog = Catalog();
        AssertHash(catalog, "characters/gilius.glb", "232dcf9315ddb1738c6f17ddb935f8df31b119cac1c12cce6d41ad58d7b68d24");
        AssertHash(catalog, "characters/tyris.glb", "d0232f817626ad2c7340693968ce35671f3ac610960828dc5fff051d9ee9344e");
        AssertHash(catalog, "characters/amazon.glb", "c78aade21c22b74a96ff8679be92547661fe09b11898b67a2f8a2ba35125d67e");
        Assert.That(catalog.TryBind(ActorKind.Amazon, 0x63)?.Model, Is.EqualTo("characters/amazon.glb"));
        Assert.That(File.Exists(Path.Combine(AppContext.BaseDirectory, "Assets", "3D", "characters", "shani.glb")), Is.True);
        Assert.That(File.Exists(Path.Combine(AppContext.BaseDirectory, "Assets", "3D", "characters", "hero_amazon.glb")), Is.True);
    }

    [Test]
    public void ShaniAndHeroAmazonLoadWithV2ClipsAndFourKTextures()
    {
        var catalog = Catalog();
        Assert.That(catalog.TryBind(ActorKind.Hero, 0x15, "gilius")?.Model, Is.EqualTo("characters/shani.glb"));
        Assert.That(catalog.TryBind(ActorKind.Hero, 0x14, "tyris")?.Model, Is.EqualTo("characters/hero_amazon.glb"));
        Assert.That(catalog.TryBind(ActorKind.Hero, 0x15, "gilius")?.Weapon, Is.EqualTo("weapons/gilius_axe.glb"));
        Assert.That(catalog.TryBind(ActorKind.Hero, 0x14, "tyris")?.Weapon, Is.EqualTo("weapons/tyris_sword.glb"));
        AssertHash(catalog, "characters/shani.glb", "14c827af1c9d4bd4bea25094cf8a090750a75b7776eac2ed525815092ed070c5");
        AssertHash(catalog, "characters/hero_amazon.glb", "1306a871f4749cdb4a62513c52eb992c124607be8e077ceb36e97ea0c77aeb4e");

        foreach (var name in new[] { "characters/shani.glb", "characters/hero_amazon.glb" })
        {
            var bytes = catalog.TryReadModel(name);
            using var stream = new MemoryStream(bytes);
            var gltf = ModelRoot.ReadGLB(stream);
            var model = GltfModelCache.Decode(name, gltf);
            Assert.That(model.Skinned, Is.True, name);
            Assert.That(model.JointCount, Is.EqualTo(28), name);
            Assert.That(model.Texture.Width, Is.EqualTo(4096), name);
            Assert.That(model.Texture.Height, Is.EqualTo(4096), name);
            foreach (var primitive in model.Primitives)
            {
                Assert.That(primitive.BaseColorTexture.Width, Is.EqualTo(4096), name + " BaseColor");
                Assert.That(primitive.NormalTexture.Width, Is.EqualTo(4096), name + " Normal");
                Assert.That(primitive.MetallicRoughnessTexture.Width, Is.EqualTo(2048), name + " MetallicRoughness");
            }
            foreach (var clip in HeroV2Clips)
            {
                Assert.That(model.ClipIndex.ContainsKey(clip), Is.True, name + " missing " + clip);
                Assert.That(model.ClipDuration[clip], Is.GreaterThan(0.2f), name + " " + clip);
            }
        }
    }

    [TestCase(2, 0x15, "gilius", "characters/shani.glb")]
    [TestCase(1, 0x14, "tyris", "characters/hero_amazon.glb")]
    public void V2HeroesPlayBakedPlungeOnDownAttackAndKeepClosedFistGrips(int character, int palette, string hero, string modelPath)
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data, character);
        game.Tick(default);
        var catalog = Catalog();
        var models = new GltfModelCache(catalog);
        var binding = catalog.TryBind(ActorKind.Hero, palette, hero);
        Assert.That(binding?.Model, Is.EqualTo(modelPath));
        var model = models.TryLoad(binding.Model);
        Assert.That(model, Is.Not.Null);

        var idle = SceneExtractor.Extract(game, null).Actors.First(a => a.Kind == ActorKind.Hero);
        Assert.That(MixamoAnimator.BakedClipName(model, idle, Live3DClip.Idle), Is.EqualTo("Idle"));
        AssertGrip(model, binding, idle, Live3DClip.Idle, 0f, "idle");

        game.Hero.SetState(FighterState.Attacking, game.Character.Moves.Attacks[0], attack: true);
        var attack = SceneExtractor.Extract(game, null).Actors.First(a => a.Kind == ActorKind.Hero);
        Assert.That(MixamoAnimator.BakedClipName(model, attack, Live3DClip.Slash), Is.EqualTo("Attack"));
        AssertGrip(model, binding, attack, Live3DClip.Slash, 0f, "attack");

        var plungeGame = new Game(data, character);
        Plunge(plungeGame);
        var plunge = SceneExtractor.Extract(plungeGame, null).Actors.First(a => a.Kind == ActorKind.Hero);
        Assert.That(plungeGame.Hero.Animation.Address, Is.EqualTo(plungeGame.Character.Plunge));
        Assert.That(AnimationDriver.SelectClip(plunge, plungeGame.Character.Moves), Is.EqualTo(Live3DClip.Plunge));
        Assert.That(MixamoAnimator.BakedClipName(model, plunge, Live3DClip.Plunge), Is.EqualTo("Plunge"),
            "Down + Attack must play the baked Plunge clip with no JumpAttack fallback");
        AssertGrip(model, binding, plunge, Live3DClip.Plunge, AnimationDriver.NormalizedTime(plunge), "plunge");
    }

    [Test, Explicit("Capture Stage 1 Live 3D proof frames for the v2 heroes.")]
    public void WriteHeroV2ProofPngs()
    {
        Directory.CreateDirectory("/opt/cursor/artifacts");
        CaptureHero(2, idlePath: "/opt/cursor/artifacts/shani_ingame.png",
            plungePath: "/opt/cursor/artifacts/shani_ingame_plunge.png");
        CaptureHero(1, idlePath: "/opt/cursor/artifacts/hero_amazon_ingame.png",
            plungePath: "/opt/cursor/artifacts/hero_amazon_ingame_plunge.png");
        ComposeSheet("/opt/cursor/artifacts/shani_ingame.png", "/opt/cursor/artifacts/shani_ingame_plunge.png",
            "/opt/cursor/artifacts/hero_amazon_ingame.png", "/opt/cursor/artifacts/hero_amazon_ingame_plunge.png",
            "/opt/cursor/artifacts/shani_ingame_idle_plunge.png");
        Assert.That(File.Exists("/opt/cursor/artifacts/shani_ingame_idle_plunge.png"), Is.True);
    }

    private static void CaptureHero(int character, string idlePath, string plungePath)
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var idle = new Game(data, character);
        idle.Tick(default);
        SavePresent(data, idle, idlePath);

        var plunge = new Game(data, character);
        Plunge(plunge);
        SavePresent(data, plunge, plungePath);
    }

    private static void Plunge(Game game)
    {
        var run = new GameInput(X: 1, Run: true);
        for (var tick = 0; tick < 12; tick++)
            game.Tick(run);
        game.Tick(run with { Jump = true });
        while (game.Hero.State == FighterState.Crouching)
            game.Tick(default);
        for (var tick = 0; tick < 15 && game.Hero.Animation.Address != game.Character.Plunge; tick++)
            game.Tick(new GameInput(Attack: true));
        Assert.That(game.Hero.Animation.Address, Is.EqualTo(game.Character.Plunge));
    }

    private static void AssertGrip(GltfModel model, Actor3DBinding binding, ActorSnapshot actor, Live3DClip clip,
        float time, string label)
    {
        var catalog = Catalog();
        var models = new GltfModelCache(catalog);
        var draw = new Live3DActorDraw(models);
        var posed = draw.Pose(model, binding, actor, clip, time, null, 0, 1, false);
        var weapon = models.TryLoad(binding.Weapon);
        var mesh = posed.Last(p => !p.Trail);
        var lower = Landmark(weapon, mesh, new Vector3(0f, -0.685f, 0f));
        var upper = Landmark(weapon, mesh, new Vector3(0f, -0.53f, 0f));
        var instance = model.Template.CreateInstance();
        MixamoAnimator.Pose(instance, model, actor, clip, time, null, 0, 1);
        var rightPalm = MixamoAnimator.PalmWorld(model, instance, "mixamorig:RightHand", "mixamorig:RightHandMiddle4");
        var leftPalm = MixamoAnimator.PalmWorld(model, instance, "mixamorig:LeftHand", "mixamorig:LeftHandMiddle4");
        Assert.That(Vector3.Distance(lower / model.Scale, rightPalm), Is.LessThan(0.08f),
            $"{label} lower leather grip must sit in the right fist, dist={Vector3.Distance(lower / model.Scale, rightPalm)}");
        Assert.That(Vector3.Distance(upper / model.Scale, leftPalm), Is.LessThan(0.14f),
            $"{label} left fist must lock on the upper leather handle, dist={Vector3.Distance(upper / model.Scale, leftPalm)}");
    }

    private static Vector3 Landmark(GltfModel weapon, PosedPrimitive posed, Vector3 local)
    {
        var src = weapon.Primitives[0];
        double x = 0, y = 0, z = 0;
        var n = 0;
        var count = Math.Min(src.Positions.Length, posed.Positions.Length) / 3;
        for (var i = 0; i < count; i++)
        {
            var p = new Vector3(src.Positions[i * 3], src.Positions[i * 3 + 1], src.Positions[i * 3 + 2]);
            if (Vector3.Distance(p, local) > 0.05f)
                continue;
            x += posed.Positions[i * 3];
            y += posed.Positions[i * 3 + 1];
            z += posed.Positions[i * 3 + 2];
            n++;
        }
        return n == 0 ? Vector3.Zero : new Vector3((float)(x / n), (float)(y / n), (float)(z / n));
    }

    private static void AssertHash(Assets3DCatalog catalog, string name, string expected)
    {
        var bytes = catalog.TryReadModel(name);
        Assert.That(bytes, Is.Not.Null.And.Not.Empty, name);
        Assert.That(Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), Is.EqualTo(expected), name);
    }

    private static Assets3DCatalog Catalog() =>
        new([Path.Combine(AppContext.BaseDirectory, "Assets", "3D")]);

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

    private static void ComposeSheet(string shaniIdle, string shaniPlunge, string amazonIdle, string amazonPlunge, string dest)
    {
        using var sheet = new SKBitmap(1280, 896, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var canvas = new SKCanvas(sheet);
        canvas.Clear(new SKColor(18, 16, 14));
        using var paint = new SKPaint { Color = SKColors.White, TextSize = 22, IsAntialias = true };
        DrawFit(canvas, shaniIdle, 16, 40, 616, 400);
        DrawFit(canvas, shaniPlunge, 648, 40, 616, 400);
        DrawFit(canvas, amazonIdle, 16, 472, 616, 400);
        DrawFit(canvas, amazonPlunge, 648, 472, 616, 400);
        canvas.DrawText("Shani Idle", 24, 28, paint);
        canvas.DrawText("Shani Plunge", 656, 28, paint);
        canvas.DrawText("Pop-Star Amazon Idle", 24, 460, paint);
        canvas.DrawText("Pop-Star Amazon Plunge", 656, 460, paint);
        using var img = SKImage.FromBitmap(sheet);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        using var fs = File.Create(dest);
        data.SaveTo(fs);
    }

    private static void DrawFit(SKCanvas canvas, string path, int x, int y, int w, int h)
    {
        using var bmp = SKBitmap.Decode(path);
        canvas.DrawBitmap(bmp, new SKRect(x, y, x + w, y + h));
    }

    private static void SaveBgra(string path, int[] pixels, int width, int height)
    {
        using var bmp = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        var bytes = new byte[pixels.Length * 4];
        System.Buffer.BlockCopy(pixels, 0, bytes, 0, bytes.Length);
        Marshal.Copy(bytes, 0, bmp.GetPixels(), bytes.Length);
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        using var fs = File.Create(path);
        data.SaveTo(fs);
    }
}
