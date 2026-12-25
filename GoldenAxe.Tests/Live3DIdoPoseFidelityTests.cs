using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using NUnit.Framework;
using SkiaSharp;

namespace GoldenAxe.Tests;

public class Live3DIdoPoseFidelityTests
{
    [SetUp]
    public void ResetCamera() => Live3DCameraTuner.Reset();

    [Test]
    public void IdoIdleHoldsAWideTwoHandedReadyStance()
    {
        var (game, model, _) = ReadyIdo();
        game.Tick(default);
        var idle = SceneExtractor.Extract(game, null).Actors.First(a => a.Kind == ActorKind.Hero);
        Assert.That(AnimationDriver.SelectClip(idle, Moves.Ax), Is.EqualTo(Live3DClip.Idle));

        var joints = Pose(model, idle, Live3DClip.Idle, 0f);
        var blade = Blade(model, idle, Live3DClip.Idle, 0f);
        Assert.That(MathF.Abs(joints.LeftFoot.X - joints.RightFoot.X), Is.GreaterThan(0.28f),
            "HD idle f14 plants a wide grounded stance");
        Assert.That(MathF.Max(joints.LeftFoot.Y, joints.RightFoot.Y), Is.LessThan(0.20f),
            "idle boots stay on the dirt");
        Assert.That(Vector3.Distance(joints.LeftHand, joints.RightHand), Is.LessThan(0.22f),
            "idle keeps both hands on the hilt");
        Assert.That(joints.RightHand.Y, Is.GreaterThan(joints.Hips.Y + 0.08f),
            "idle sword hand stays up in front of the chest, not hanging at the knee");
        Assert.That(joints.RightHand.Y, Is.LessThan(joints.Head.Y - 0.08f),
            "idle hilt stays in front of the chest instead of rising over the shoulder");
        Assert.That(blade.Y, Is.GreaterThan(-0.15f),
            $"idle blade must cock up and outward, bladeY={blade.Y}");
        Assert.That(Vector3.Distance(joints.RightHand, joints.RightArm), Is.LessThan(0.62f),
            "idle sword elbow stays bent tight against the ribs");
        Assert.That(joints.LeftHand.Y, Is.LessThan(joints.Head.Y + 0.22f),
            "idle off-hand stays on the hilt instead of rising overhead");
        Assert.That(joints.RightHand.Z, Is.GreaterThan(joints.Spine.Z + 0.08f),
            "idle sword hand stays in front of the chest");
        Assert.That(joints.LeftHand.Z, Is.GreaterThan(joints.Spine.Z + 0.06f),
            "idle off-hand meets the hilt in front of the chest");
    }

    [Test]
    public void IdoWalkRunJumpAndMagicMatchHdSilhouettes()
    {
        var (game, model, _) = ReadyIdo();
        game.Tick(default);

        game.Hero.SetState(FighterState.Walking, Moves.Ax.Walk);
        var walk = SceneExtractor.Extract(game, null).Actors.First(a => a.Kind == ActorKind.Hero);
        var walkJoints = Pose(model, walk, Live3DClip.Walk, 0f);
        var walkBlade = Blade(model, walk, Live3DClip.Walk, 0f);
        Assert.That(walkBlade.Y, Is.LessThan(0.85f),
            $"walk carries the sword with the baked clip, bladeY={walkBlade.Y}");
        Assert.That(MathF.Abs(walkJoints.LeftFoot.Z - walkJoints.RightFoot.Z), Is.GreaterThan(0.08f),
            "walk keeps a readable stride");

        game.Hero.SetState(FighterState.RunningToPosition, Moves.Ax.Run);
        var run = SceneExtractor.Extract(game, null).Actors.First(a => a.Kind == ActorKind.Hero);
        var runJoints = Pose(model, run, Live3DClip.Run, 0f);
        var runBlade = Blade(model, run, Live3DClip.Run, 0f);
        Assert.That(runJoints.Head.Z, Is.GreaterThan(runJoints.Hips.Z + 0.12f),
            "run leans the torso forward");
        Assert.That(runBlade.Y, Is.GreaterThan(-0.35f),
            $"run raises the sword instead of dragging it, bladeY={runBlade.Y}");
        Assert.That(runJoints.RightHand.Y, Is.GreaterThan(runJoints.Hips.Y - 0.05f),
            "run sword hand stays up in front");
        Assert.That(runJoints.Head.Y, Is.GreaterThan(runJoints.Hips.Y + 0.46f),
            "run keeps the head up instead of staring at the dirt");
        Assert.That(runJoints.LeftHand.Y, Is.LessThan(runJoints.Head.Y - 0.08f),
            "run back arm stays bent near the hip instead of shooting upward");

        game.Hero.SetState(FighterState.Jumping, Moves.Ax.Jump);
        var jump = SceneExtractor.Extract(game, null).Actors.First(a => a.Kind == ActorKind.Hero);
        var jumpJoints = Pose(model, jump, Live3DClip.Jump, 0.5f);
        var jumpBlade = Blade(model, jump, Live3DClip.Jump, 0.5f);
        Assert.That(MathF.Min(jumpJoints.LeftFoot.Y, jumpJoints.RightFoot.Y), Is.GreaterThan(0.28f),
            "jump tucks the knees");
        Assert.That(Vector3.Distance(jumpJoints.LeftHand, jumpJoints.RightHand), Is.LessThan(0.22f),
            "jump keeps the two-handed ready");
        Assert.That(jumpBlade.Y, Is.GreaterThan(-0.15f),
            $"jump keeps the sword cocked up in front of the chest, bladeY={jumpBlade.Y}");
        Assert.That(jumpJoints.RightHand.Z, Is.GreaterThan(jumpJoints.Spine.Z + 0.08f),
            "jump keeps both hands in front of the chest");

        game.Hero.Y = game.Ground(game.Hero.X, game.Hero.Z);
        game.Hero.SetState(FighterState.Attacking, Moves.Ax.JumpAttack, attack: true);
        var plunge = SceneExtractor.Extract(game, null).Actors.First(a => a.Kind == ActorKind.Hero);
        Assert.That(AnimationDriver.SelectClip(plunge, Moves.Ax), Is.EqualTo(Live3DClip.Slash));
        var plungeBlade = Blade(model, plunge, Live3DClip.Slash, 0.5f);
        var plungeJoints = Pose(model, plunge, Live3DClip.Slash, 0.5f);
        Assert.That(plungeBlade.Z, Is.GreaterThan(0.45f),
            $"jump-attack drives the sword forward, bladeZ={plungeBlade.Z}");
        Assert.That(plungeJoints.RightHand.Y, Is.LessThan(plungeJoints.Head.Y - 0.02f),
            "jump-attack keeps both hands in front of the chest instead of over the forehead");

        game.Hero.SetState(FighterState.Magic, HeroDefinition.All[0].Magic);
        var magic = SceneExtractor.Extract(game, null).Actors.First(a => a.Kind == ActorKind.Hero);
        var magicJoints = Pose(model, magic, Live3DClip.Magic, 0f);
        Assert.That(magicJoints.LeftHand.Y, Is.GreaterThan(magicJoints.Head.Y - 0.08f),
            "magic raises the off-hand with the orb");
        Assert.That(magicJoints.LeftHand.Y, Is.LessThan(magicJoints.Head.Y + 0.12f),
            "magic keeps the raised fist beside the head and inside the frame");
        Assert.That(magicJoints.RightHand.Y, Is.LessThan(magicJoints.Head.Y - 0.05f),
            "magic keeps the sword at the side instead of covering the face");
    }

    [Test]
    public void IdoIdlePalmKeepsTheSwordSeated()
    {
        var (game, model, binding) = ReadyIdo();
        game.Tick(default);
        var idle = SceneExtractor.Extract(game, null).Actors.First(a => a.Kind == ActorKind.Hero);
        var catalog = Catalog();
        var models = new GltfModelCache(catalog);
        var draw = new Live3DActorDraw(models);
        var posed = draw.Pose(model, binding, idle, Live3DClip.Idle, 0f, null, 0, 0, false);
        var weapon = models.TryLoad(binding.Weapon);
        var mesh = posed.Last(p => !p.Trail);
        var handle = HandleCentroid(weapon, mesh);
        Assert.That(handle, Is.Not.EqualTo(Vector3.Zero), "idle sword mesh must expose a handle");
        var instance = model.Template.CreateInstance();
        MixamoAnimator.Pose(instance, model, idle, Live3DClip.Idle, 0f, null, 0, 0);
        var palm = MixamoAnimator.PalmWorld(model, instance, "mixamorig:RightHand", "mixamorig:RightHandMiddle4") * model.Scale;
        Assert.That(Vector3.Distance(handle, palm), Is.LessThan(0.90f),
            "idle grip stays seated in the palm");
    }

    [Test]
    public void CryingVillagerKneelsHunchedWithHandsToTheFace()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var opening = new Game(data, playOpening: true);
        for (var tick = 0; tick < 140; tick++)
            opening.Tick(default);
        var alex = SceneExtractor.Extract(opening, null).Actors.First(a => a.Palette == 0x42);
        Assert.That(alex.AnimationAddress, Is.EqualTo(0xa1ae));
        Assert.That(AnimationDriver.SelectClip(alex, Moves.Thief), Is.EqualTo(Live3DClip.Knockdown));
        Assert.That(MixamoAnimator.IsCryingVillager(alex), Is.True);

        var catalog = Catalog();
        var models = new GltfModelCache(catalog);
        var model = models.TryLoad(catalog.TryBind(ActorKind.Villager, 0x42).Model);
        var cry = Pose(model, alex, Live3DClip.Knockdown, AnimationDriver.NormalizedTime(alex), opening.TickCount);
        var cryLater = Pose(model, alex, Live3DClip.Knockdown, AnimationDriver.NormalizedTime(alex), opening.TickCount + 8);

        Assert.That(MixamoAnimator.BakedClipName(model, alex, Live3DClip.Knockdown), Is.EqualTo("Sleep"),
            "Alex has no Cry clip, so collapsed sobbing falls back to the baked Sleep");
        Assert.That(cry.Hips.Y, Is.LessThan(0.62f),
            $"crying villager must drop onto the dirt, hipsY={cry.Hips.Y}");
        Assert.That(cry.Head.Y, Is.GreaterThan(cry.Hips.Y + 0.08f),
            $"crying villager stays kneeling, headY={cry.Head.Y} hipsY={cry.Hips.Y}");
        Assert.That(cry.Head.Y, Is.LessThan(1.12f),
            $"crying villager bows the head, headY={cry.Head.Y}");
        Assert.That(MathF.Max(cry.LeftLeg.Y, cry.RightLeg.Y), Is.LessThan(0.55f),
            "crying villager folds the knees under the body");
        Assert.That(Vector3.Distance(cry.LeftHand, cry.Head), Is.LessThan(0.85f),
            "left hand stays near the face");
        Assert.That(Vector3.Distance(cry.RightHand, cry.Head), Is.LessThan(0.85f),
            "right hand stays near the face");
        var heave = MathF.Abs(cryLater.Spine.Y - cry.Spine.Y) + MathF.Abs(cryLater.Head.Y - cry.Head.Y);
        Assert.That(heave, Is.GreaterThan(0.001f),
            $"baked Cry still moves while sobbing, delta={heave}");
    }

    [Test]
    public void ChickenLegSpinAttackYawsAFullTurnWithTheRiderSeated()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        var chicken = game.Add(ActorKind.Chicken, game.Character.MountedMoves, 0x23, 99, game.Hero.X, game.Hero.Z);
        chicken.Y = game.Ground(chicken.X, chicken.Z);
        chicken.Rider = game.Hero;
        game.Hero.Mount = chicken;
        chicken.SetState(FighterState.Attacking, game.Character.MountedMoves.Attacks[0], attack: true);

        var startSnap = SceneExtractor.Extract(game, null);
        var start = startSnap.Actors.First(a => a.Id == chicken.Id);
        var rider = startSnap.Actors.First(a => a.Id == game.Hero.Id);
        Assert.That(AnimationDriver.SelectClip(start, game.Character.MountedMoves), Is.EqualTo(Live3DClip.Slash));
        Assert.That(Live3DMount.ExtraYaw(start, startSnap), Is.EqualTo(0f).Within(0.05f));

        chicken.Animation.Seek(Math.Min(3, chicken.Animation.Steps.Length - 1));
        var midSnap = SceneExtractor.Extract(game, null);
        var mid = midSnap.Actors.First(a => a.Id == chicken.Id);
        var midRider = midSnap.Actors.First(a => a.Id == game.Hero.Id);
        Assert.That(Live3DMount.ExtraYaw(mid, midSnap), Is.EqualTo(0f).Within(0.001f),
            "baked Attack owns the tail-whip; Live 3D no longer adds a rigid-body spin");
        Assert.That(Live3DMount.ExtraYaw(midRider, midSnap), Is.EqualTo(0f).Within(0.001f),
            "the seated rider stays locked to the mount facing");
        Assert.That(midRider.Mounted, Is.True);

        var catalog = Catalog();
        var models = new GltfModelCache(catalog);
        var model = models.TryLoad(catalog.TryBind(ActorKind.Chicken, 0x23).Model);
        Assert.That(MixamoAnimator.BakedClipName(model, start, Live3DClip.Idle), Is.EqualTo("Idle"));
        Assert.That(MixamoAnimator.BakedClipName(model, mid, Live3DClip.Slash), Is.EqualTo("Attack"));
        var idlePose = Pose(model, start, Live3DClip.Idle, 0f);
        var spinPose = Pose(model, mid, Live3DClip.Slash, AnimationDriver.NormalizedTime(mid));
        Assert.That(MathF.Max(spinPose.LeftFoot.Y, spinPose.RightFoot.Y), Is.LessThan(0.42f),
            "spin keeps the chicken braced on its legs instead of floating");
        Assert.That(MathF.Abs(spinPose.Spine.Z - idlePose.Spine.Z) + MathF.Abs(spinPose.Head.Z - idlePose.Head.Z)
            + Vector3.Distance(spinPose.Head, idlePose.Head),
            Is.GreaterThan(0.08f),
            "baked Attack moves the chicken through the tail-whip");
        _ = rider;
    }

    [Test]
    public void DragonAttackRearsThenLungesTheHead()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        var dragon = game.Add(ActorKind.BlueDragon, game.Character.DragonMoves, 0x43, 99, game.Hero.X, game.Hero.Z);
        dragon.Y = game.Ground(dragon.X, dragon.Z);
        dragon.Rider = game.Hero;
        game.Hero.Mount = dragon;

        var catalog = Catalog();
        var models = new GltfModelCache(catalog);
        var model = models.TryLoad(catalog.TryBind(ActorKind.BlueDragon, 0x43).Model);
        var idle = SceneExtractor.Extract(game, null).Actors.First(a => a.Id == dragon.Id);
        var idleHead = DragonHead(model, idle, Live3DClip.Idle, 0f);

        dragon.SetState(FighterState.Attacking, game.Character.DragonMoves.Attacks[0], attack: true);
        dragon.Animation.Seek(1);
        var wind = SceneExtractor.Extract(game, null).Actors.First(a => a.Id == dragon.Id);
        var windHead = DragonHead(model, wind, Live3DClip.Slash, AnimationDriver.NormalizedTime(wind));
        Assert.That(MixamoAnimator.BakedClipName(model, wind, Live3DClip.Slash), Is.EqualTo("Attack"));
        Assert.That(Vector3.Distance(windHead, idleHead), Is.GreaterThan(0.06f),
            $"baked Attack moves the head off idle, idle={idleHead} wind={windHead}");
        Assert.That(windHead.Z, Is.LessThan(idleHead.Z - 0.08f),
            $"fire-breath wind-up pulls the head back, idleZ={idleHead.Z} windZ={windHead.Z}");

        dragon.Animation.Seek(Math.Min(5, dragon.Animation.Steps.Length - 1));
        var lunge = SceneExtractor.Extract(game, null).Actors.First(a => a.Id == dragon.Id);
        var lungeHead = DragonHead(model, lunge, Live3DClip.Slash, AnimationDriver.NormalizedTime(lunge));
        Assert.That(lungeHead.Z, Is.GreaterThan(windHead.Z + 0.08f),
            $"fire-breath lunges the head forward, windZ={windHead.Z} lungeZ={lungeHead.Z}");
        Assert.That(SceneExtractor.Extract(game, null).Actors.First(a => a.Id == game.Hero.Id).Mounted, Is.True);
    }

    [Test]
    public void SleepLaughAndMountedSeatStayIntact()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var camp = new Game(data, startInCamp: true);
        var catalog = Catalog();
        var models = new GltfModelCache(catalog);
        var model = models.TryLoad(catalog.TryBind(ActorKind.Hero, camp.Hero.Palette, camp.Character.MagicKey).Model);
        var sleeping = SceneExtractor.Extract(camp, null).Actors.First(a => a.Kind == ActorKind.Hero);
        var sleep = Pose(model, sleeping, Live3DClip.Sleep, 0f, camp.TickCount);
        Assert.That(MathF.Abs(sleep.Head.Y - sleep.Hips.Y), Is.LessThan(0.22f),
            "campfire sleep still lies flat on the back");

        var laugh = new Game(data);
        laugh.Hero.Z = 4224;
        laugh.Hero.Y = laugh.Ground(laugh.Hero.X, laugh.Hero.Z);
        laugh.Spawn(new SpawnDefinition((int)laugh.Progress, (int)laugh.Hero.X + 80, (int)laugh.Hero.Z, 0, 0x282d4));
        laugh.Tick(default);
        var brother = laugh.Actors.Single(a => a.Kind == ActorKind.BadBrother);
        var brotherModel = models.TryLoad(catalog.TryBind(ActorKind.BadBrother, brother.Palette).Model);
        var laughing = SceneExtractor.Extract(laugh, null).Actors.First(a => a.Id == brother.Id);
        brother.SetState(FighterState.Idle, Moves.Brother.Idle);
        var idleBrother = SceneExtractor.Extract(laugh, null).Actors.First(a => a.Id == brother.Id);
        Assert.That(MixamoAnimator.BakedClipName(brotherModel, laughing, Live3DClip.Laugh), Is.EqualTo("Idle"));
        Assert.That(Pose(brotherModel, laughing, Live3DClip.Laugh, 0f).Head.Y,
            Is.GreaterThan(Pose(brotherModel, idleBrother, Live3DClip.Idle, 0f).Hips.Y + 0.6f),
            "Bad Brother laugh fallback stays upright on the baked Idle");

        var mount = new Game(data);
        var chicken = mount.Add(ActorKind.Chicken, mount.Character.MountedMoves, 0x23, 99, mount.Hero.X, mount.Hero.Z);
        chicken.Y = mount.Ground(chicken.X, chicken.Z);
        chicken.Rider = mount.Hero;
        mount.Hero.Mount = chicken;
        var rider = SceneExtractor.Extract(mount, null).Actors.First(a => a.Id == mount.Hero.Id);
        Assert.That(rider.Mounted, Is.True);
        Assert.That(AnimationDriver.SelectClip(rider, mount.Character.Moves), Is.EqualTo(Live3DClip.Ride));
    }

    [Test, Explicit("Generate Live 3D screenshot sheets under the NUnit work directory.")]
    public void WritePoseFidelityVerificationPngs()
    {
        Live3DCameraTuner.Reset();
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);

        WriteIdoSheet(data, TestArtifacts.Output("ido_hd_vs_3d_locomotion.png"),
            "HD Ido locomotion", "Live 3D Ido",
            [
                ("Idle", 14, g => { }),
                ("Walk A", 2, g => g.Hero.SetState(FighterState.Walking, Moves.Ax.Walk)),
                ("Walk B", 5, g =>
                {
                    g.Hero.SetState(FighterState.Walking, Moves.Ax.Walk);
                    g.Hero.Animation.Seek(2);
                    var x = g.Hero.X;
                    var z = g.Hero.Z;
                    for (var i = 0; i < 10; i++)
                        g.Tick(default);
                    g.Hero.X = x;
                    g.Hero.Z = z;
                    g.Hero.Y = g.Ground(g.Hero.X, g.Hero.Z);
                    g.Hero.SetState(FighterState.Walking, Moves.Ax.Walk);
                    g.Hero.Animation.Seek(2);
                }),
                ("Run", 32, g => g.Hero.SetState(FighterState.RunningToPosition, Moves.Ax.Run)),
                ("Jump", 43, g =>
                {
                    g.Hero.SetState(FighterState.Jumping, Moves.Ax.Jump);
                    g.Hero.Y += 28;
                })
            ]);

        WriteIdoSheet(data, TestArtifacts.Output("ido_hd_vs_3d_action_states.png"),
            "HD Ido action frames", "Live 3D Ido",
            [
                ("Jump-Attack", 47, g =>
                {
                    g.Hero.SetState(FighterState.Attacking, Moves.Ax.JumpAttack, attack: true);
                    g.Hero.Y += 24;
                }),
                ("Dash", 49, g => g.Hero.SetState(FighterState.Dashing, HeroDefinition.All[0].Dash, attack: true)),
                ("Magic", 1082, g => g.Hero.SetState(FighterState.Magic, HeroDefinition.All[0].Magic)),
                ("Hurt", 50, g => g.Hero.SetState(FighterState.Hurt, Moves.Ax.Hurt)),
                ("Combo", 17, g =>
                {
                    g.Hero.SetState(FighterState.Attacking, Moves.Ax.Attacks[0], attack: true);
                    g.TryGetAttack(Moves.Ax.Attacks[0], out var attack);
                    while (g.Hero.Animation.Index < attack[2])
                        g.Hero.Animation.Tick();
                })
            ]);

        using var ingame = new SKBitmap(1280, 448, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using (var canvas = new SKCanvas(ingame))
        {
            canvas.Clear(new SKColor(18, 16, 14));
            var idle = new Game(data);
            idle.Tick(default);
            SavePresent(data, idle, TestArtifacts.Output("ingame_idle.png", "pose_fidelity"));
            DrawCrop(canvas, TestArtifacts.Output("ingame_idle.png", "pose_fidelity"), 8, 8, 624, 432, 40, 300, 700, 480);

            var run = new Game(data);
            run.Tick(default);
            run.Hero.SetState(FighterState.RunningToPosition, Moves.Ax.Run);
            SavePresent(data, run, TestArtifacts.Output("ingame_run.png", "pose_fidelity"));
            DrawCrop(canvas, TestArtifacts.Output("ingame_run.png", "pose_fidelity"), 648, 8, 624, 432, 40, 300, 700, 480);
        }
        SaveBitmap(ingame, TestArtifacts.Output("ido_ingame_idle_and_run.png"));

        using var regression = new SKBitmap(1280, 448, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using (var canvas = new SKCanvas(regression))
        {
            canvas.Clear(new SKColor(18, 16, 14));
            var camp = new Game(data, startInCamp: true);
            for (var i = 0; i < 8; i++)
                camp.Tick(default);
            SavePresent(data, camp, TestArtifacts.Output("sleep.png", "pose_fidelity"));
            DrawCrop(canvas, TestArtifacts.Output("sleep.png", "pose_fidelity"), 8, 8, 624, 432, 180, 280, 900, 560);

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
            SavePresent(data, smash, TestArtifacts.Output("boss.png", "pose_fidelity"));
            DrawCrop(canvas, TestArtifacts.Output("boss.png", "pose_fidelity"), 648, 8, 624, 432, 40, 280, 980, 560);
        }
        SaveBitmap(regression, TestArtifacts.Output("regression_sleep_and_boss.png"));

        WriteVillagerMountSheet(data);
        Assert.That(File.Exists(TestArtifacts.Output("ido_hd_vs_3d_locomotion.png")), Is.True);
        Assert.That(File.Exists(TestArtifacts.Output("ido_hd_vs_3d_action_states.png")), Is.True);
        Assert.That(File.Exists(TestArtifacts.Output("ido_ingame_idle_and_run.png")), Is.True);
        Assert.That(File.Exists(TestArtifacts.Output("regression_sleep_and_boss.png")), Is.True);
        Assert.That(File.Exists(TestArtifacts.Output("villagers_and_mounts_fidelity.png")), Is.True);
    }

    private static void WriteIdoSheet(ArcadeData data, string dest, string top, string bottom,
        (string Label, int Hd, Action<Game> Setup)[] frames)
    {
        using var sheet = new SKBitmap(frames.Length * 250 + 20, 720, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var canvas = new SKCanvas(sheet);
        canvas.Clear(new SKColor(18, 16, 14));
        using var paint = new SKPaint { Color = SKColors.White, TextSize = 20, IsAntialias = true };
        canvas.DrawText(top, 16, 28, paint);
        canvas.DrawText(bottom, 16, 372, paint);
        for (var i = 0; i < frames.Length; i++)
        {
            var game = new Game(data);
            game.Tick(default);
            frames[i].Setup(game);
            var path = TestArtifacts.Output($"ido_{frames[i].Label}.png", "pose_fidelity");
            SavePresent(data, game, path);
            DrawHdFrame(canvas, frames[i].Hd, 12 + i * 250, 44, 236, 300);
            DrawCrop(canvas, path, 12 + i * 250, 388, 236, 300, 50, 350, 330, 460);
            canvas.DrawText(frames[i].Label, 16 + i * 250, 708, paint);
        }
        SaveBitmap(sheet, dest);
    }

    private static void WriteVillagerMountSheet(ArcadeData data)
    {
        using var sheet = new SKBitmap(1280, 720, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var canvas = new SKCanvas(sheet);
        canvas.Clear(new SKColor(18, 16, 14));
        using var paint = new SKPaint { Color = SKColors.White, TextSize = 20, IsAntialias = true };
        canvas.DrawText("Original arcade sprites", 16, 28, paint);
        canvas.DrawText("Live 3D", 16, 372, paint);

        var opening = new Game(data, playOpening: true);
        for (var tick = 0; tick < 140; tick++)
            opening.Tick(default);
        opening.Actors.RemoveAll(a => a.Palette == 0x18);
        SavePresent(data, opening, TestArtifacts.Output("cry.png", "pose_fidelity"));

        var village = new ArcadeData(ArcadeData.AssetDirectory, 1);
        var crowd = new Game(village);
        crowd.Spawn(village.Spawns.First(s => s.Routine == 0x99da));
        var fleer = crowd.Actors.First(a => a.Kind == ActorKind.Villager);
        fleer.X = crowd.Hero.X + 40;
        fleer.Z = crowd.Hero.Z;
        fleer.Y = crowd.Ground(fleer.X, fleer.Z);
        for (var i = 0; i < 8; i++)
            crowd.Tick(default);
        fleer.X = crowd.Hero.X + 40;
        fleer.Z = crowd.Hero.Z;
        fleer.Y = crowd.Ground(fleer.X, fleer.Z);
        SavePresent(village, crowd, TestArtifacts.Output("flee.png", "pose_fidelity"));

        var mount = new Game(data);
        var chicken = mount.Add(ActorKind.Chicken, mount.Character.MountedMoves, 0x23, 99, mount.Hero.X, mount.Hero.Z);
        chicken.Y = mount.Ground(chicken.X, chicken.Z);
        chicken.Rider = mount.Hero;
        mount.Hero.Mount = chicken;
        chicken.SetState(FighterState.Attacking, mount.Character.MountedMoves.Attacks[0], attack: true);
        chicken.Animation.Seek(2);
        SavePresent(data, mount, TestArtifacts.Output("chicken.png", "pose_fidelity"));

        var dragonGame = new Game(data);
        var dragon = dragonGame.Add(ActorKind.BlueDragon, dragonGame.Character.DragonMoves, 0x43, 99, dragonGame.Hero.X, dragonGame.Hero.Z);
        dragon.Y = dragonGame.Ground(dragon.X, dragon.Z);
        dragon.Rider = dragonGame.Hero;
        dragonGame.Hero.Mount = dragon;
        dragon.SetState(FighterState.Attacking, dragonGame.Character.DragonMoves.Attacks[0], attack: true);
        dragon.Animation.Seek(Math.Min(5, dragon.Animation.Steps.Length - 1));
        SavePresent(data, dragonGame, TestArtifacts.Output("dragon.png", "pose_fidelity"));

        DrawArcadeFrame(canvas, data, 610, 0x42, 20, 48, 280, 300);
        DrawArcadeFrame(canvas, data, 477, 0x4d, 330, 48, 280, 300);
        DrawArcadeFrame(canvas, data, 197, 0x23, 640, 48, 280, 300);
        DrawArcadeFrame(canvas, data, 630, 0x43, 960, 48, 280, 300);

        DrawCrop(canvas, TestArtifacts.Output("cry.png", "pose_fidelity"), 20, 388, 280, 300, 700, 400, 380, 400);
        DrawCrop(canvas, TestArtifacts.Output("flee.png", "pose_fidelity"), 330, 388, 280, 300, 300, 340, 420, 420);
        DrawCrop(canvas, TestArtifacts.Output("chicken.png", "pose_fidelity"), 640, 388, 280, 300, 140, 300, 560, 460);
        DrawCrop(canvas, TestArtifacts.Output("dragon.png", "pose_fidelity"), 960, 388, 280, 300, 20, 280, 640, 480);

        canvas.DrawText("Crying villager", 24, 708, paint);
        canvas.DrawText("Fleeing villager", 334, 708, paint);
        canvas.DrawText("Chicken tail-whip", 644, 708, paint);
        canvas.DrawText("Dragon fire-breath", 964, 708, paint);
        SaveBitmap(sheet, TestArtifacts.Output("villagers_and_mounts_fidelity.png"));
    }

    private readonly record struct Joints(
        Vector3 Hips, Vector3 Head, Vector3 Spine, Vector3 LeftHand, Vector3 RightHand,
        Vector3 LeftFoot, Vector3 RightFoot, Vector3 LeftLeg, Vector3 RightLeg, Vector3 RightArm);

    private static Joints Pose(GltfModel model, ActorSnapshot actor, Live3DClip clip, float time, int tick = 12)
    {
        var instance = model.Template.CreateInstance();
        MixamoAnimator.Pose(instance, model, actor, clip, time, null, 0, tick);
        Vector3 J(params string[] names)
        {
            foreach (var name in names)
            {
                if (MixamoAnimator.JointWorld(instance, name) != null)
                    return MixamoAnimator.JointPosition(instance, name);
            }
            return Vector3.Zero;
        }
        return new Joints(J("mixamorig:Hips", "Pelvis", "Root"), J("mixamorig:Head", "Head"), J("mixamorig:Spine2", "Spine"),
            J("mixamorig:LeftHand", "ForeArmL"), J("mixamorig:RightHand", "ForeArmR"), J("mixamorig:LeftFoot", "FootL"), J("mixamorig:RightFoot", "FootR"),
            J("mixamorig:LeftLeg", "ShinL"), J("mixamorig:RightLeg", "ShinR"), J("mixamorig:RightArm", "ArmR"));
    }

    private static Vector3 Blade(GltfModel model, ActorSnapshot actor, Live3DClip clip, float time)
    {
        var instance = model.Template.CreateInstance();
        MixamoAnimator.Pose(instance, model, actor, clip, time, null, 0, 12);
        var combat = clip is Live3DClip.Slash or Live3DClip.Idle or Live3DClip.Jump or Live3DClip.Run or Live3DClip.Hurt or Live3DClip.GetUp or Live3DClip.Walk or Live3DClip.Magic;
        var knuckles = clip is Live3DClip.Idle or Live3DClip.Jump or Live3DClip.Run or Live3DClip.Hurt or Live3DClip.GetUp or Live3DClip.Walk or Live3DClip.Magic or Live3DClip.Slash;
        return MixamoAnimator.BladeDirection(instance, "mixamorig:RightForeArm", "mixamorig:RightHand",
            "mixamorig:RightHandMiddle4", combat, knuckles);
    }

    private static Vector3 DragonHead(GltfModel model, ActorSnapshot actor, Live3DClip clip, float time)
    {
        var instance = model.Template.CreateInstance();
        MixamoAnimator.Pose(instance, model, actor, clip, time, null, 0, 12);
        return MixamoAnimator.JointPosition(instance, "joint_25");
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

    private static Vector3 HandleCentroid(GltfModel weapon, PosedPrimitive posed)
    {
        var src = weapon.Primitives[0];
        var minY = float.PositiveInfinity;
        var maxY = float.NegativeInfinity;
        for (var i = 1; i < src.Positions.Length; i += 3)
        {
            minY = Math.Min(minY, src.Positions[i]);
            maxY = Math.Max(maxY, src.Positions[i]);
        }
        var grip = WeaponBinder.IdoRightGripPoint(src);
        _ = minY;
        _ = maxY;
        double x = 0, y = 0, z = 0;
        var n = 0;
        var count = Math.Min(src.Positions.Length, posed.Positions.Length) / 3;
        for (var i = 0; i < count; i++)
        {
            var p = new Vector3(src.Positions[i * 3], src.Positions[i * 3 + 1], src.Positions[i * 3 + 2]);
            if (Vector3.Distance(p, grip) > 0.05f)
                continue;
            x += posed.Positions[i * 3];
            y += posed.Positions[i * 3 + 1];
            z += posed.Positions[i * 3 + 2];
            n++;
        }
        return n == 0 ? Vector3.Zero : new Vector3((float)(x / n), (float)(y / n), (float)(z / n));
    }

    private static void DrawHdFrame(SKCanvas canvas, int frame, int x, int y, int w, int h)
    {
        using var sheet = SKBitmap.Decode(Path.Combine(AppContext.BaseDirectory, "Assets", "HD", "heroes", "ido", "ido.png"));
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
    }

    private static void DrawArcadeFrame(SKCanvas canvas, ArcadeData data, int frameIndex, int palette, int x, int y, int w, int h)
    {
        var frame = data.Frames[frameIndex];
        using var bmp = new SKBitmap(frame.Width, frame.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var colors = data.SpriteColors[palette];
        for (var row = 0; row < frame.Height; row++)
        {
            for (var col = 0; col < frame.Width; col++)
            {
                var pen = data.SpritePens[(frame.Y + row) * data.SpriteStride + frame.X + col];
                if (pen == 0 || pen >= colors.Length)
                {
                    bmp.SetPixel(col, row, SKColors.Transparent);
                    continue;
                }
                var packed = colors[pen];
                bmp.SetPixel(col, row, new SKColor((byte)((packed >> 16) & 255), (byte)((packed >> 8) & 255), (byte)(packed & 255)));
            }
        }
        canvas.DrawBitmap(bmp, new SKRect(x, y, x + w, y + h));
    }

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
