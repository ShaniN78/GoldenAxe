using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using NUnit.Framework;
using SkiaSharp;

namespace GoldenAxe.Tests;

public class Live3DIdoAnatomyTests
{
    [SetUp]
    public void ResetCamera() => Live3DCameraTuner.Reset();

    [Test]
    public void IdoPlaysTheBakedWarriorClips()
    {
        var (game, model, _) = ReadyIdo();
        Assert.That(MixamoAnimator.HasBakedIdoClips(model), Is.True);
        game.Tick(default);
        var idle = SceneExtractor.Extract(game, null).Actors.First(a => a.Kind == ActorKind.Hero);
        Assert.That(MixamoAnimator.BakedIdoClipName(idle, Live3DClip.Idle), Is.EqualTo("Idle"));

        game.Hero.SetState(FighterState.Walking, Moves.Ax.Walk);
        var walk = SceneExtractor.Extract(game, null).Actors.First(a => a.Kind == ActorKind.Hero);
        Assert.That(MixamoAnimator.BakedIdoClipName(walk, Live3DClip.Walk), Is.EqualTo("Walk"));

        game.Hero.SetState(FighterState.Attacking, Moves.Ax.Attacks[0], attack: true);
        var attack = SceneExtractor.Extract(game, null).Actors.First(a => a.Kind == ActorKind.Hero);
        Assert.That(MixamoAnimator.BakedIdoClipName(attack, Live3DClip.Slash), Is.EqualTo("Attack"));

        game.Hero.SetState(FighterState.Attacking, Moves.Ax.JumpAttack, attack: true);
        var jumpAttack = SceneExtractor.Extract(game, null).Actors.First(a => a.Kind == ActorKind.Hero);
        Assert.That(MixamoAnimator.BakedIdoClipName(jumpAttack, Live3DClip.Slash), Is.EqualTo("JumpAttack"));

        var early = PoseHand(model, attack, 0.05f);
        var late = PoseHand(model, attack, 0.55f);
        Assert.That(Vector3.Distance(early, late), Is.GreaterThan(0.08f),
            "the baked Attack clip must move the sword hand across the swing");
    }

    private static Vector3 PoseHand(GltfModel model, ActorSnapshot actor, float time)
    {
        var instance = model.Template.CreateInstance();
        MixamoAnimator.Pose(instance, model, actor, Live3DClip.Slash, time, null, 0, 0);
        return MixamoAnimator.JointPosition(instance, "mixamorig:RightHand");
    }

    [Test]
    public void IdoIdleAndSwingKeepHumanHingesGripAndPlantedFeet()
    {
        var (game, model, binding) = ReadyIdo();
        game.Tick(default);
        var idle = SceneExtractor.Extract(game, null).Actors.First(a => a.Kind == ActorKind.Hero);
        AssertAnatomy(model, idle, Live3DClip.Idle, 0f, "idle");
        AssertGrip(model, binding, idle, Live3DClip.Idle, 0f, twoHanded: true, "idle");
        AssertFeetPlanted(model, idle, Live3DClip.Idle, 0f, "idle");

        game.Hero.SetState(FighterState.Attacking, Moves.Ax.Attacks[0], attack: true);
        var wind = SceneExtractor.Extract(game, null).Actors.First(a => a.Kind == ActorKind.Hero);
        AssertAnatomy(model, wind, Live3DClip.Slash, 0f, "swing wind-up");
        AssertGrip(model, binding, wind, Live3DClip.Slash, 0f, twoHanded: true, "swing wind-up");
        AssertFeetPlanted(model, wind, Live3DClip.Slash, 0f, "swing wind-up");

        game.TryGetAttack(Moves.Ax.Attacks[0], out var attack);
        while (game.Hero.Animation.Index < attack[2])
            game.Hero.Animation.Tick();
        var strike = SceneExtractor.Extract(game, null).Actors.First(a => a.Kind == ActorKind.Hero);
        AssertAnatomy(model, strike, Live3DClip.Slash, AnimationDriver.NormalizedTime(strike), "swing strike");
        AssertGrip(model, binding, strike, Live3DClip.Slash, AnimationDriver.NormalizedTime(strike), twoHanded: true, "swing strike");
        AssertFeetPlanted(model, strike, Live3DClip.Slash, AnimationDriver.NormalizedTime(strike), "swing strike");
    }

    [Test, Explicit("Generate Live 3D screenshot sheets under the NUnit work directory.")]
    public void WriteGripCloseupMultiview()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        using var sheet = new SKBitmap(1960, 560, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var canvas = new SKCanvas(sheet);
        canvas.Clear(new SKColor(18, 16, 14));
        using var paint = new SKPaint { Color = SKColors.White, TextSize = 22, IsAntialias = true };
        canvas.DrawText("Ido idle grip close-up", 24, 32, paint);
        var views = new (string Label, float Yaw)[] { ("Front", 8f), ("Side", 88f), ("3/4", 60f) };
        for (var i = 0; i < views.Length; i++)
        {
            Live3DCameraTuner.Reset();
            Live3DCameraTuner.SetYawDegrees(views[i].Yaw);
            var game = new Game(data);
            game.Tick(default);
            var path = TestArtifacts.Output($"grip_{views[i].Label.Replace('/', '_')}.png", "pose_fidelity");
            SavePresent(data, game, path);
            DrawCrop(canvas, path, 20 + i * 490, 52, 470, 460, 40, 300, 420, 420);
            canvas.DrawText(views[i].Label, 28 + i * 490, 540, paint);
        }
        DrawCrop(canvas, TestArtifacts.Output("grip_3_4.png", "pose_fidelity"), 1490, 52, 450, 460, 150, 340, 220, 240);
        canvas.DrawText("Hands", 1498, 540, paint);
        Live3DCameraTuner.Reset();
        SaveBitmap(sheet, TestArtifacts.Output("ido_grip_closeup_multiview.png"));
        Assert.That(File.Exists(TestArtifacts.Output("ido_grip_closeup_multiview.png")), Is.True);
    }

    private static void AssertAnatomy(GltfModel model, ActorSnapshot actor, Live3DClip clip, float time, string label)
    {
        var instance = model.Template.CreateInstance();
        MixamoAnimator.Pose(instance, model, actor, clip, time, null, 0, 1);
        var leftElbow = MixamoAnimator.SignedElbowFlex(instance, "mixamorig:LeftArm", "mixamorig:LeftForeArm", "mixamorig:LeftHand");
        var rightElbow = MixamoAnimator.SignedElbowFlex(instance, "mixamorig:RightArm", "mixamorig:RightForeArm", "mixamorig:RightHand");
        var leftKnee = MixamoAnimator.SignedKneeFlex(instance, "mixamorig:LeftUpLeg", "mixamorig:LeftLeg", "mixamorig:LeftFoot");
        var rightKnee = MixamoAnimator.SignedKneeFlex(instance, "mixamorig:RightUpLeg", "mixamorig:RightLeg", "mixamorig:RightFoot");
        Assert.That(leftElbow, Is.GreaterThan(-0.08f), $"{label} left elbow must not bend backwards, flex={leftElbow}");
        Assert.That(rightElbow, Is.GreaterThan(-0.08f), $"{label} right elbow must not bend backwards, flex={rightElbow}");
        Assert.That(leftKnee, Is.GreaterThan(-0.08f), $"{label} left knee must not bend backwards, flex={leftKnee}");
        Assert.That(rightKnee, Is.GreaterThan(-0.08f), $"{label} right knee must not bend backwards, flex={rightKnee}");

        var spine = MixamoAnimator.JointPosition(instance, "mixamorig:Spine2");
        var leftArm = MixamoAnimator.JointPosition(instance, "mixamorig:LeftArm");
        var rightArm = MixamoAnimator.JointPosition(instance, "mixamorig:RightArm");
        Assert.That(leftArm.X, Is.GreaterThan(spine.X + 0.08f),
            $"{label} left shoulder must stay outside the ribcage, leftArmX={leftArm.X} spineX={spine.X}");
        Assert.That(rightArm.X, Is.LessThan(spine.X - 0.08f),
            $"{label} right shoulder must stay outside the ribcage, rightArmX={rightArm.X} spineX={spine.X}");
        Assert.That(leftArm.Z, Is.GreaterThan(spine.Z - 0.20f),
            $"{label} left shoulder must not collapse behind the spine");
        Assert.That(rightArm.Z, Is.GreaterThan(spine.Z - 0.22f),
            $"{label} right shoulder must not collapse behind the spine");
    }

    private static void AssertGrip(GltfModel model, Actor3DBinding binding, ActorSnapshot actor, Live3DClip clip,
        float time, bool twoHanded, string label)
    {
        var catalog = Catalog();
        var models = new GltfModelCache(catalog);
        var draw = new Live3DActorDraw(models);
        var posed = draw.Pose(model, binding, actor, clip, time, null, 0, 1, false);
        var weapon = models.TryLoad(binding.Weapon);
        var mesh = posed.Last(p => !p.Trail);
        var lower = Landmark(weapon, mesh, new Vector3(0f, -0.685f, 0f));
        var upper = Landmark(weapon, mesh, new Vector3(0f, -0.525f, 0f));
        var instance = model.Template.CreateInstance();
        MixamoAnimator.Pose(instance, model, actor, clip, time, null, 0, 1);
        var rightPalm = MixamoAnimator.PalmWorld(model, instance, "mixamorig:RightHand", "mixamorig:RightHandMiddle4");
        var leftPalm = MixamoAnimator.PalmWorld(model, instance, "mixamorig:LeftHand", "mixamorig:LeftHandMiddle4");
        Assert.That(Vector3.Distance(lower / model.Scale, rightPalm), Is.LessThan(0.035f),
            $"{label} lower leather grip must sit in the right fist, dist={Vector3.Distance(lower / model.Scale, rightPalm)}");
        if (twoHanded)
        {
            Assert.That(Vector3.Distance(upper / model.Scale, leftPalm), Is.LessThan(0.11f),
                $"{label} left fist must lock on the upper leather handle, dist={Vector3.Distance(upper / model.Scale, leftPalm)}");
        }
    }

    private static void AssertFeetPlanted(GltfModel model, ActorSnapshot actor, Live3DClip clip, float time, string label)
    {
        var instance = model.Template.CreateInstance();
        MixamoAnimator.Pose(instance, model, actor, clip, time, null, 0, 1);
        var left = MixamoAnimator.JointPosition(instance, "mixamorig:LeftFoot");
        var right = MixamoAnimator.JointPosition(instance, "mixamorig:RightFoot");
        Assert.That(MathF.Abs(left.Y - right.Y), Is.LessThan(0.05f),
            $"{label} both boots must sit at the same ground height");
        Assert.That(MathF.Max(left.Y, right.Y), Is.LessThan(0.20f),
            $"{label} both boots must stay planted on the dirt");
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

    private static (Game Game, GltfModel Model, Actor3DBinding Binding) ReadyIdo()
    {
        var game = new Game(new ArcadeData(ArcadeData.AssetDirectory, 0));
        var catalog = Catalog();
        var models = new GltfModelCache(catalog);
        var binding = catalog.TryBind(ActorKind.Hero, game.Hero.Palette, game.Character.MagicKey);
        return (game, models.TryLoad(binding.Model), binding);
    }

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
        Buffer.BlockCopy(pixels, 0, bytes, 0, bytes.Length);
        Marshal.Copy(bytes, 0, bmp.GetPixels(), bytes.Length);
        SaveBitmap(bmp, path);
    }
}
