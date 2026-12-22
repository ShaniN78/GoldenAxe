using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using NUnit.Framework;
using SkiaSharp;

namespace GoldenAxe.Tests;

public class Live3DSwordSwingTests
{
    [SetUp]
    public void ResetCamera() => Live3DCameraTuner.Reset();

    [Test]
    public void IdoSwordSweepStartsBehindTheTorsoAndFinishesInFront()
    {
        var (game, model, binding, draw, weapon) = ReadyIdo();
        game.Hero.SetState(FighterState.Attacking, Moves.Ax.Attacks[0], attack: true);
        var start = SceneExtractor.Extract(game, null).Actors.First(a => a.Kind == ActorKind.Hero);
        Assert.That(AnimationDriver.NormalizedTime(start), Is.EqualTo(0f).Within(0.001f),
            "the skipped 60-tick ready hold must not push the 3D clip into mid-swing");

        var wind = BladeSample(game, model, binding, draw, weapon, start, 0f);
        game.Hero.Animation.Seek(2);
        var cockedSnap = SceneExtractor.Extract(game, null).Actors.First(a => a.Kind == ActorKind.Hero);
        var cocked = BladeSample(game, model, binding, draw, weapon, cockedSnap, AnimationDriver.NormalizedTime(cockedSnap));
        game.Hero.Animation.Seek(2);
        game.Hero.Animation.Tick();
        game.Hero.Animation.Tick();
        game.Hero.Animation.Tick();
        var midSnap = SceneExtractor.Extract(game, null).Actors.First(a => a.Kind == ActorKind.Hero);
        var mid = BladeSample(game, model, binding, draw, weapon, midSnap, AnimationDriver.NormalizedTime(midSnap));
        game.TryGetAttack(Moves.Ax.Attacks[0], out var attack);
        while (game.Hero.Animation.Index < attack[2])
            game.Hero.Animation.Tick();
        var strikeSnap = SceneExtractor.Extract(game, null).Actors.First(a => a.Kind == ActorKind.Hero);
        var strike = BladeSample(game, model, binding, draw, weapon, strikeSnap, AnimationDriver.NormalizedTime(strikeSnap));
        game.Hero.Animation.Seek(Math.Min(6, game.Hero.Animation.Steps.Length - 1));
        var followSnap = SceneExtractor.Extract(game, null).Actors.First(a => a.Kind == ActorKind.Hero);
        var follow = BladeSample(game, model, binding, draw, weapon, followSnap, AnimationDriver.NormalizedTime(followSnap));

        Assert.That(wind.Tip.Z, Is.LessThan(wind.Spine.Z - 3f),
            $"wind-up blade tip must sit behind the torso, tipZ={wind.Tip.Z} spineZ={wind.Spine.Z}");
        Assert.That(wind.Tip.Y, Is.GreaterThan(wind.Handle.Y + 5.8f),
            $"wind-up must cock the blade up behind the back, tipY={wind.Tip.Y} handleY={wind.Handle.Y}");
        Assert.That(cocked.Tip.Z, Is.LessThan(cocked.Spine.Z + 2f),
            $"HD frame 16 must still hold the sword behind the torso, tipZ={cocked.Tip.Z} spineZ={cocked.Spine.Z}");
        Assert.That(mid.Tip.Y, Is.InRange(mid.Spine.Y - 6f, mid.Spine.Y + 16f),
            $"mid-sweep must stay at chest/shoulder height, midY={mid.Tip.Y} spineY={mid.Spine.Y}");
        Assert.That(strike.Tip.Z, Is.GreaterThan(strike.Spine.Z + 8f),
            $"peak strike must extend the blade in front of the torso, tipZ={strike.Tip.Z} spineZ={strike.Spine.Z}");
        Assert.That(MathF.Abs(strike.Tip.Y - strike.Handle.Y), Is.LessThan(10f),
            $"peak strike blade must stay level at chest height, tipY={strike.Tip.Y} handleY={strike.Handle.Y}");
        Assert.That(strike.Tip.Y, Is.InRange(strike.Spine.Y - 6f, strike.Spine.Y + 10f),
            $"peak strike must stay at chest/shoulder height, tipY={strike.Tip.Y} spineY={strike.Spine.Y}");
        Assert.That(follow.Tip.Z, Is.GreaterThan(follow.Spine.Z + 12f),
            $"follow-through must keep the blade boldly in front, tipZ={follow.Tip.Z} spineZ={follow.Spine.Z}");
        Assert.That(MathF.Abs(follow.Tip.Y - follow.Handle.Y), Is.LessThan(12f),
            $"follow-through blade must stay level and pointing forward, tipY={follow.Tip.Y} handleY={follow.Handle.Y}");
        Assert.That(follow.Tip.Y, Is.InRange(follow.Spine.Y - 8f, follow.Spine.Y + 10f),
            $"follow-through must stay at chest height, tipY={follow.Tip.Y} spineY={follow.Spine.Y}");

        var sweep = 0f;
        Vector3? previous = null;
        for (var i = 0; i <= 20; i++)
        {
            var sample = BladeSample(game, model, binding, draw, weapon, start, i / 20f);
            var dir = sample.Tip - sample.Hips;
            if (previous is { } last)
                sweep += MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(last), Vector3.Normalize(dir)), -1f, 1f)) * 180f / MathF.PI;
            previous = dir;
        }
        Assert.That(sweep, Is.GreaterThan(150f),
            $"Ido sword tip must travel a wide back-to-front arc, sweep={sweep}");
        Assert.That(Vector3.Distance(wind.Handle, wind.Palm), Is.LessThan(0.85f),
            "wind-up grip must stay seated in the palm");
        Assert.That(Vector3.Distance(strike.Handle, strike.Palm), Is.LessThan(0.85f),
            "strike grip must stay seated in the palm");

        var idle = PoseJoints(model, start, Live3DClip.Idle, 0f);
        game.Hero.SetState(FighterState.Attacking, Moves.Ax.Attacks[0], attack: true);
        var attackStart = SceneExtractor.Extract(game, null).Actors.First(a => a.Kind == ActorKind.Hero);
        var windJoints = PoseJoints(model, attackStart, Live3DClip.Slash, 0f);
        Assert.That(MathF.Abs(windJoints.LeftFoot.X - windJoints.RightFoot.X),
            Is.GreaterThan(MathF.Abs(idle.LeftFoot.X - idle.RightFoot.X) + 0.12f),
            "attack stance must plant a wider stride than idle");
        AssertGroundedTwoHandGrip(windJoints, "wind-up");
        var midJoints = PoseJoints(model, midSnap, Live3DClip.Slash, AnimationDriver.NormalizedTime(midSnap));
        AssertGroundedTwoHandGrip(midJoints, "mid-sweep");
        var strikeJoints = PoseJoints(model, strikeSnap, Live3DClip.Slash, AnimationDriver.NormalizedTime(strikeSnap));
        Assert.That(MathF.Abs(strikeJoints.LeftHand.X - strike.Hips.X / model.Scale),
            Is.LessThan(0.62f),
            "strike off-hand must stay near the torso instead of a T-pose");
        AssertGroundedTwoHandGrip(strikeJoints, "strike");
        var followJoints = PoseJoints(model, followSnap, Live3DClip.Slash, AnimationDriver.NormalizedTime(followSnap));
        AssertGroundedTwoHandGrip(followJoints, "follow-through");

        foreach (var combo in new[] { 1, 2 })
        {
            game.Hero.SetState(FighterState.Attacking, Moves.Ax.Attacks[combo], attack: true);
            game.TryGetAttack(Moves.Ax.Attacks[combo], out var comboAttack);
            while (game.Hero.Animation.Index < comboAttack[2])
                game.Hero.Animation.Tick();
            var comboSnap = SceneExtractor.Extract(game, null).Actors.First(a => a.Kind == ActorKind.Hero);
            var comboJoints = PoseJoints(model, comboSnap, Live3DClip.Slash, AnimationDriver.NormalizedTime(comboSnap));
            AssertGroundedTwoHandGrip(comboJoints, $"combo {combo + 1}");
            Assert.That(comboJoints.LeftHand.Y, Is.LessThan(1.62f),
                $"combo {combo + 1} off-hand must stay on the hilt instead of rising overhead");
        }
    }

    private static void AssertGroundedTwoHandGrip(
        (Vector3 LeftHand, Vector3 RightHand, Vector3 LeftFoot, Vector3 RightFoot) joints, string phase)
    {
        Assert.That(Vector3.Distance(joints.LeftHand, joints.RightHand), Is.LessThan(0.22f),
            $"{phase} must keep both hands locked on the sword hilt");
        Assert.That(MathF.Abs(joints.LeftFoot.Y - joints.RightFoot.Y), Is.LessThan(0.04f),
            $"{phase} must keep both boots planted at the same height");
        Assert.That(MathF.Max(joints.LeftFoot.Y, joints.RightFoot.Y), Is.LessThan(0.18f),
            $"{phase} boots must stay planted on the dirt instead of lifting");
    }

    private static (Vector3 LeftHand, Vector3 RightHand, Vector3 LeftFoot, Vector3 RightFoot) PoseJoints(
        GltfModel model, ActorSnapshot snap, Live3DClip clip, float time)
    {
        var instance = model.Template.CreateInstance();
        MixamoAnimator.Pose(instance, model, snap, clip, time, null, 0, 0);
        return (
            MixamoAnimator.JointPosition(instance, "mixamorig:LeftHand"),
            MixamoAnimator.JointPosition(instance, "mixamorig:RightHand"),
            MixamoAnimator.JointPosition(instance, "mixamorig:LeftFoot"),
            MixamoAnimator.JointPosition(instance, "mixamorig:RightFoot"));
    }

    [Test]
    public void ActiveSlashDrawsAMetallicCrescentTrail()
    {
        var (game, model, binding, draw, _) = ReadyIdo();
        game.Hero.SetState(FighterState.Attacking, Moves.Ax.Attacks[0], attack: true);
        game.TryGetAttack(Moves.Ax.Attacks[0], out var attack);
        while (game.Hero.Animation.Index < attack[2])
            game.Hero.Animation.Tick();
        var snap = SceneExtractor.Extract(game, null).Actors.First(a => a.Kind == ActorKind.Hero);
        var posed = draw.Pose(model, binding, snap, Live3DClip.Slash, AnimationDriver.NormalizedTime(snap), null, 0, 0, false);
        Assert.That(posed.Any(p => p.Trail && p.Metal), Is.True,
            "an active Live 3D slash must emit a metallic crescent trail");
        Assert.That(posed.Last(p => p.Trail).Positions.Length, Is.GreaterThan(24));
    }

    [Test]
    public void SleepAndBadBrotherPosesStayIntact()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var camp = new Game(data, startInCamp: true);
        var catalog = Catalog();
        var models = new GltfModelCache(catalog);
        var draw = new Live3DActorDraw(models);
        var binding = catalog.TryBind(ActorKind.Hero, camp.Hero.Palette, camp.Character.MagicKey);
        var model = models.TryLoad(binding.Model);
        var sleeping = SceneExtractor.Extract(camp, null).Actors.First(a => a.Kind == ActorKind.Hero);
        Assert.That(AnimationDriver.SelectClip(sleeping, Moves.Ax), Is.EqualTo(Live3DClip.Sleep));
        var sleepPose = draw.Pose(model, binding, sleeping, Live3DClip.Sleep, 0, null, 0, camp.TickCount, false);
        Assert.That(sleepPose.Any(p => p.Trail), Is.False, "sleep must not draw a slash trail");
        var sleepBox = BodyBox(sleepPose[0]);
        Assert.That(sleepBox.MaxY, Is.LessThan(26f), "sleeping hero must stay flat on the dirt");

        var sleepInstance = model.Template.CreateInstance();
        MixamoAnimator.Pose(sleepInstance, model, sleeping, Live3DClip.Sleep, 0, null, 0, camp.TickCount);
        var hips = MixamoAnimator.JointPosition(sleepInstance, "mixamorig:Hips");
        var leftHand = MixamoAnimator.JointPosition(sleepInstance, "mixamorig:LeftHand");
        var rightHand = MixamoAnimator.JointPosition(sleepInstance, "mixamorig:RightHand");
        Assert.That(leftHand.Y, Is.LessThan(hips.Y + 0.10f));
        Assert.That(rightHand.Y, Is.LessThan(hips.Y + 0.10f));
        Assert.That(MathF.Abs(leftHand.Z - hips.Z), Is.LessThan(0.22f));
        Assert.That(MathF.Abs(rightHand.Z - hips.Z), Is.LessThan(0.22f));

        var laugh = new Game(data);
        laugh.Hero.Z = 4224;
        laugh.Hero.Y = laugh.Ground(laugh.Hero.X, laugh.Hero.Z);
        laugh.Spawn(new SpawnDefinition((int)laugh.Progress, (int)laugh.Hero.X + 80, (int)laugh.Hero.Z, 0, 0x282d4));
        laugh.Tick(default);
        var brother = laugh.Actors.Single(a => a.Kind == ActorKind.BadBrother);
        Assert.That(brother.State, Is.EqualTo(FighterState.Chuckling));
        var brotherBind = catalog.TryBind(ActorKind.BadBrother, brother.Palette);
        var brotherModel = models.TryLoad(brotherBind.Model);
        var laughing = SceneExtractor.Extract(laugh, null).Actors.First(a => a.Id == brother.Id);
        Assert.That(AnimationDriver.SelectClip(laughing, Moves.Brother), Is.EqualTo(Live3DClip.Laugh));
        var laughInstance = brotherModel.Template.CreateInstance();
        MixamoAnimator.Pose(laughInstance, brotherModel, laughing, Live3DClip.Laugh, 0, null, 0, 0);
        var idleInstance = brotherModel.Template.CreateInstance();
        brother.SetState(FighterState.Idle, Moves.Brother.Idle);
        var idle = SceneExtractor.Extract(laugh, null).Actors.First(a => a.Id == brother.Id);
        MixamoAnimator.Pose(idleInstance, brotherModel, idle, Live3DClip.Idle, 0, null, 0, 0);
        Assert.That(MixamoAnimator.JointPosition(laughInstance, "mixamorig:HeadTop_End").Z,
            Is.LessThan(MixamoAnimator.JointPosition(idleInstance, "mixamorig:HeadTop_End").Z - 0.12f),
            "Bad Brother laugh must still tip the head back");

        brother.Facing = -1;
        brother.SetState(FighterState.Attacking, Moves.Brother.Attacks[0], attack: true);
        laugh.TryGetAttack(Moves.Brother.Attacks[0], out var hammer);
        while (brother.Animation.Index < hammer[2])
            brother.Animation.Tick();
        var smash = SceneExtractor.Extract(laugh, null).Actors.First(a => a.Id == brother.Id);
        var smashPose = draw.Pose(brotherModel, brotherBind, smash, Live3DClip.Slash, AnimationDriver.NormalizedTime(smash), null, 0, 0, false);
        var hammerModel = models.TryLoad(brotherBind.Weapon);
        var handle = HandleCentroid(hammerModel, smashPose.Last(p => !p.Trail));
        var head = HeadCentroid(hammerModel, smashPose.Last(p => !p.Trail));
        Assert.That(head.Z, Is.GreaterThan(handle.Z + 6f),
            "Bad Brother smash must still drive the hammer head forward");
    }

    [Test]
    public void WriteSwordSwingVerificationPngs()
    {
        Live3DCameraTuner.Reset();
        Directory.CreateDirectory("/opt/cursor/artifacts");
        Directory.CreateDirectory("/tmp/ido_slash_poses");
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);

        var frames = new (string Label, int Hd, Action<Game> Setup)[]
        {
            ("wind", 15, g => g.Hero.SetState(FighterState.Attacking, Moves.Ax.Attacks[0], attack: true)),
            ("cocked", 16, g =>
            {
                g.Hero.SetState(FighterState.Attacking, Moves.Ax.Attacks[0], attack: true);
                g.Hero.Animation.Seek(2);
            }),
            ("mid", 16, g =>
            {
                g.Hero.SetState(FighterState.Attacking, Moves.Ax.Attacks[0], attack: true);
                g.Hero.Animation.Seek(2);
                g.Hero.Animation.Tick();
                g.Hero.Animation.Tick();
                g.Hero.Animation.Tick();
            }),
            ("strike", 17, g =>
            {
                g.Hero.SetState(FighterState.Attacking, Moves.Ax.Attacks[0], attack: true);
                g.TryGetAttack(Moves.Ax.Attacks[0], out var attack);
                while (g.Hero.Animation.Index < attack[2])
                    g.Hero.Animation.Tick();
            }),
            ("follow", 18, g =>
            {
                g.Hero.SetState(FighterState.Attacking, Moves.Ax.Attacks[0], attack: true);
                g.Hero.Animation.Seek(6);
            })
        };

        using var sequence = new SKBitmap(1500, 720, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using (var canvas = new SKCanvas(sequence))
        {
            canvas.Clear(new SKColor(18, 16, 14));
            using var paint = new SKPaint { Color = SKColors.White, TextSize = 22, IsAntialias = true };
            canvas.DrawText("HD Ido attack frames", 24, 32, paint);
            canvas.DrawText("Live 3D sword swing", 24, 372, paint);
            for (var i = 0; i < frames.Length; i++)
            {
                var game = new Game(data);
                game.Tick(default);
                frames[i].Setup(game);
                var path = $"/tmp/ido_slash_poses/{frames[i].Label}.png";
                SavePresent(data, game, path);
                DrawHdFrame(canvas, frames[i].Hd, 16 + i * 296, 48, 280, 300);
                DrawCrop(canvas, path, 16 + i * 296, 388, 280, 300, 70, 390, 300, 430);
            }
        }
        SaveBitmap(sequence, "/opt/cursor/artifacts/sword_swing_sequence.png");

        var fight = new Game(data);
        fight.Tick(default);
        var enemy = fight.Add(ActorKind.Heninger, Moves.Heninger, 0x1a, 16, fight.Hero.X + 46, fight.Hero.Z);
        enemy.Y = fight.Ground(enemy.X, enemy.Z);
        enemy.Facing = -1;
        fight.Hero.SetState(FighterState.Attacking, Moves.Ax.Attacks[0], attack: true);
        fight.TryGetAttack(Moves.Ax.Attacks[0], out var slash);
        while (fight.Hero.Animation.Index < slash[2])
            fight.Hero.Animation.Tick();
        fight.Actors.RemoveAll(a => a.Kind == ActorKind.Villager);
        SavePresent(data, fight, "/opt/cursor/artifacts/sword_swing_ingame.png");

        using var regression = new SKBitmap(1280, 448, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using (var canvas = new SKCanvas(regression))
        {
            canvas.Clear(new SKColor(18, 16, 14));
            var camp = new Game(data, startInCamp: true);
            for (var i = 0; i < 8; i++)
                camp.Tick(default);
            SavePresent(data, camp, "/tmp/ido_slash_poses/sleep.png");
            DrawCrop(canvas, "/tmp/ido_slash_poses/sleep.png", 8, 8, 624, 432, 180, 280, 900, 560);

            var smash = new Game(data);
            smash.Hero.X -= 36;
            var brother = smash.Add(ActorKind.BadBrother, Moves.Brother, 0x38, 32, smash.Hero.X + 70, smash.Hero.Z);
            brother.Y = smash.Ground(brother.X, brother.Z);
            brother.Facing = -1;
            brother.SetState(FighterState.Attacking, Moves.Brother.Attacks[0], attack: true);
            smash.TryGetAttack(Moves.Brother.Attacks[0], out var hammer);
            while (brother.Animation.Index < hammer[2])
                brother.Animation.Tick();
            smash.Actors.RemoveAll(a => a.Kind == ActorKind.Villager);
            SavePresent(data, smash, "/tmp/ido_slash_poses/boss.png");
            DrawCrop(canvas, "/tmp/ido_slash_poses/boss.png", 648, 8, 624, 432, 80, 280, 900, 560);
        }
        SaveBitmap(regression, "/opt/cursor/artifacts/regression_sleep_and_boss.png");

        Assert.That(File.Exists("/opt/cursor/artifacts/sword_swing_sequence.png"), Is.True);
        Assert.That(File.Exists("/opt/cursor/artifacts/sword_swing_ingame.png"), Is.True);
        Assert.That(File.Exists("/opt/cursor/artifacts/regression_sleep_and_boss.png"), Is.True);
    }

    private readonly record struct BladePose(Vector3 Tip, Vector3 Handle, Vector3 Palm, Vector3 Spine, Vector3 Hips);

    private static BladePose BladeSample(Game game, GltfModel model, Actor3DBinding binding, Live3DActorDraw draw,
        GltfModel weapon, ActorSnapshot snap, float time)
    {
        var posed = draw.Pose(model, binding, snap, Live3DClip.Slash, time, null, 0, 0, false);
        var mesh = posed.Last(p => !p.Trail);
        var instance = model.Template.CreateInstance();
        MixamoAnimator.Pose(instance, model, snap, Live3DClip.Slash, time, null, 0, 0);
        return new BladePose(
            Tip(weapon, mesh),
            HandleCentroid(weapon, mesh),
            MixamoAnimator.PalmWorld(model, instance, "mixamorig:RightHand", "mixamorig:RightHandMiddle4") * model.Scale,
            MixamoAnimator.JointPosition(instance, "mixamorig:Spine2") * model.Scale,
            MixamoAnimator.JointPosition(instance, "mixamorig:Hips") * model.Scale);
    }

    private static (Game Game, GltfModel Model, Actor3DBinding Binding, Live3DActorDraw Draw, GltfModel Weapon) ReadyIdo()
    {
        var game = new Game(new ArcadeData(ArcadeData.AssetDirectory, 0));
        var catalog = Catalog();
        var models = new GltfModelCache(catalog);
        var binding = catalog.TryBind(ActorKind.Hero, game.Hero.Palette, game.Character.MagicKey);
        return (game, models.TryLoad(binding.Model), binding, new Live3DActorDraw(models), models.TryLoad(binding.Weapon));
    }

    private static Assets3DCatalog Catalog() =>
        new([Path.Combine(AppContext.BaseDirectory, "Assets", "3D")]);

    private static Vector3 Tip(GltfModel weapon, PosedPrimitive posed)
    {
        var src = weapon.Primitives[0];
        MinMaxY(src, out var minY, out var maxY);
        var limit = maxY - Math.Max(0.2f, maxY - minY) * 0.18f;
        return Centroid(src, posed, y => y >= limit);
    }

    private static Vector3 HandleCentroid(GltfModel weapon, PosedPrimitive posed)
    {
        var src = weapon.Primitives[0];
        MinMaxY(src, out var minY, out var maxY);
        _ = minY;
        _ = maxY;
        var grip = WeaponBinder.RightGripPoint(src);
        return Centroid(src, posed, y => MathF.Abs(y - grip.Y) <= 0.05f);
    }

    private static Vector3 HeadCentroid(GltfModel weapon, PosedPrimitive posed) => Tip(weapon, posed);

    private static void MinMaxY(GltfPrimitive src, out float minY, out float maxY)
    {
        minY = float.PositiveInfinity;
        maxY = float.NegativeInfinity;
        for (var i = 1; i < src.Positions.Length; i += 3)
        {
            minY = Math.Min(minY, src.Positions[i]);
            maxY = Math.Max(maxY, src.Positions[i]);
        }
    }

    private static Vector3 Centroid(GltfPrimitive src, PosedPrimitive posed, Func<float, bool> keep)
    {
        double x = 0, y = 0, z = 0;
        var n = 0;
        var count = Math.Min(src.Positions.Length, posed.Positions.Length) / 3;
        for (var i = 0; i < count; i++)
        {
            if (!keep(src.Positions[i * 3 + 1]))
                continue;
            x += posed.Positions[i * 3];
            y += posed.Positions[i * 3 + 1];
            z += posed.Positions[i * 3 + 2];
            n++;
        }
        return n == 0 ? Vector3.Zero : new Vector3((float)(x / n), (float)(y / n), (float)(z / n));
    }

    private static (float MinY, float MaxY) BodyBox(PosedPrimitive body)
    {
        var minY = float.PositiveInfinity;
        var maxY = float.NegativeInfinity;
        for (var i = 1; i < body.Positions.Length; i += 3)
        {
            minY = Math.Min(minY, body.Positions[i]);
            maxY = Math.Max(maxY, body.Positions[i]);
        }
        return (minY, maxY);
    }

    private static void DrawHdFrame(SKCanvas canvas, int frame, int x, int y, int w, int h)
    {
        var sheet = SKBitmap.Decode(Path.Combine(AppContext.BaseDirectory, "Assets", "HD", "heroes", "ido", "ido.png"));
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Assets", "HD", "heroes", "ido", "sheet.json"));
        var ids = System.Text.Json.JsonDocument.Parse(json).RootElement.GetProperty("frames");
        var index = 0;
        foreach (var id in ids.EnumerateArray())
        {
            if (id.GetInt32() == frame)
                break;
            index++;
        }
        const int cellW = 288, cellH = 320, cols = 10;
        var src = new SKRect((index % cols) * cellW, (index / cols) * cellH, (index % cols) * cellW + cellW, (index / cols) * cellH + cellH);
        canvas.DrawBitmap(sheet, src, new SKRect(x, y, x + w, y + h));
        sheet.Dispose();
    }

    private static void DrawCrop(SKCanvas canvas, string path, int x, int y, int w, int h,
        int sx = 280, int sy = 300, int sw = 520, int sh = 420)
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
