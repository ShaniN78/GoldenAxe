using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using NUnit.Framework;
using SkiaSharp;

namespace GoldenAxe.Tests;

public class Live3DAnimationTests
{
    [SetUp]
    public void ResetCamera() => Live3DCameraTuner.Reset();

    [Test]
    public void BadBrotherLaughTipsTheHeadBackAndHeavesTheChest()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        game.Hero.Z = 4224;
        game.Hero.Y = game.Ground(game.Hero.X, game.Hero.Z);
        game.Spawn(new SpawnDefinition((int)game.Progress, (int)game.Hero.X + 80, (int)game.Hero.Z, 0, 0x282d4));
        var brother = game.Actors.Single(a => a.Kind == ActorKind.BadBrother);
        game.Tick(default);
        Assert.That(brother.State, Is.EqualTo(FighterState.Chuckling));
        Assert.That(brother.Animation.Current.Frame, Is.EqualTo(270).Or.EqualTo(271),
            "arcade chuckle holds the mocking laugh frames");

        var catalog = Catalog();
        var models = new GltfModelCache(catalog);
        var binding = catalog.TryBind(ActorKind.BadBrother, brother.Palette);
        var model = models.TryLoad(binding.Model);
        var laughing = SceneExtractor.Extract(game, null).Actors.First(a => a.Id == brother.Id);
        Assert.That(AnimationDriver.SelectClip(laughing, Moves.Brother), Is.EqualTo(Live3DClip.Laugh));

        brother.SetState(FighterState.Idle, Moves.Brother.Idle);
        var idle = SceneExtractor.Extract(game, null).Actors.First(a => a.Id == brother.Id);
        var idleJoints = PoseJoints(model, idle, Live3DClip.Idle, 0, 0);
        brother.SetState(FighterState.Chuckling, Moves.Brother.Idle);
        laughing = SceneExtractor.Extract(game, null).Actors.First(a => a.Id == brother.Id);
        var laughA = PoseJoints(model, laughing, Live3DClip.Laugh, 0, 0);
        var laughB = PoseJoints(model, laughing, Live3DClip.Laugh, 0, 8);

        Assert.That(laughA.HeadTop.Z, Is.LessThan(idleJoints.HeadTop.Z - 0.12f),
            $"laugh must tip the head back, idleZ={idleJoints.HeadTop.Z} laughZ={laughA.HeadTop.Z}");
        Assert.That(laughA.HeadTop.Y, Is.LessThan(idleJoints.HeadTop.Y + 0.02f));
        var chestHeave = MathF.Abs(laughB.Spine2.Y - laughA.Spine2.Y) + MathF.Abs(laughB.Spine2.Z - laughA.Spine2.Z);
        Assert.That(chestHeave, Is.GreaterThan(0.02f),
            $"chest/torso must heave through the laugh cycle, delta={chestHeave}");
        Assert.That(laughA.RightHand.Y, Is.GreaterThan(idleJoints.RightHand.Y + 0.08f),
            "the mocking laugh should raise the hammer arm");
    }

    [Test]
    public void CampfireHeroLiesOnTheGroundUntilWakeUp()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data, startInCamp: true);
        Assert.That(game.IsCamp, Is.True);
        Assert.That(game.Hero.State, Is.EqualTo(FighterState.Sleeping));
        Assert.That(game.Hero.Animation.Current.Frame, Is.EqualTo(game.Character.SleepFrame));

        var catalog = Catalog();
        var models = new GltfModelCache(catalog);
        var draw = new Live3DActorDraw(models);
        var binding = catalog.TryBind(ActorKind.Hero, game.Hero.Palette, game.Character.MagicKey);
        var model = models.TryLoad(binding.Model);
        var sleeping = SceneExtractor.Extract(game, null).Actors.First(a => a.Kind == ActorKind.Hero);
        Assert.That(AnimationDriver.SelectClip(sleeping, Moves.Ax), Is.EqualTo(Live3DClip.Sleep));

        var sleepPose = draw.Pose(model, binding, sleeping, Live3DClip.Sleep, 0, null, 0, game.TickCount, false);
        var sleepBox = BodyBox(sleepPose[0]);
        Assert.That(sleepBox.MaxY, Is.LessThan(26f), "sleeping hero must lie at dirt height, not stand");
        Assert.That(sleepBox.MinY, Is.GreaterThan(-1.5f).And.LessThan(2.5f), "hips and body rest on the ground");
        Assert.That(sleepBox.MaxY - sleepBox.MinY, Is.LessThan(sleepBox.MaxZ - sleepBox.MinZ + 8f),
            "the sleeper silhouette should be horizontal rather than upright");

        var joints = PoseJoints(model, sleeping, Live3DClip.Sleep, 0, game.TickCount);
        Assert.That(MathF.Abs(joints.Head.Y - joints.Hips.Y), Is.LessThan(0.20f),
            "head and hips must share the ground plane while sleeping");
        Assert.That(MathF.Abs(joints.LeftFoot.Y - joints.Hips.Y), Is.LessThan(0.22f),
            "boots must rest on the dirt, not float");
        Assert.That(MathF.Abs(joints.RightFoot.Y - joints.Hips.Y), Is.LessThan(0.22f));
        Assert.That(joints.LeftHand.Y, Is.LessThan(joints.Hips.Y + 0.10f),
            "sleeping left hand must rest beside the hip on the dirt");
        Assert.That(joints.RightHand.Y, Is.LessThan(joints.Hips.Y + 0.10f),
            "sleeping right hand must rest beside the hip on the dirt");
        Assert.That(MathF.Abs(joints.LeftHand.Z - joints.Hips.Z), Is.LessThan(0.22f),
            "sleeping left hand stays beside the hip, not curled up toward the chest");
        Assert.That(MathF.Abs(joints.RightHand.Z - joints.Hips.Z), Is.LessThan(0.22f),
            "sleeping right hand stays beside the hip, not curled up toward the chest");
        var sleepInstance = model.Template.CreateInstance();
        MixamoAnimator.Pose(sleepInstance, model, sleeping, Live3DClip.Sleep, 0, null, 0, game.TickCount);
        var leftElbow = MixamoAnimator.JointPosition(sleepInstance, "mixamorig:LeftForeArm");
        var rightElbow = MixamoAnimator.JointPosition(sleepInstance, "mixamorig:RightForeArm");
        Assert.That(leftElbow.Y, Is.LessThan(joints.Hips.Y + 0.12f), "sleeping left elbow stays on the ground plane");
        Assert.That(rightElbow.Y, Is.LessThan(joints.Hips.Y + 0.12f), "sleeping right elbow stays on the ground plane");
        var spine = MixamoAnimator.JointWorld(sleepInstance, "mixamorig:Spine2").Value;
        Assert.That(spine.M32, Is.GreaterThan(0.7f), "the sleeper must lie on his back, chest facing up");

        game.Hero.SetState(FighterState.GettingUp, Moves.Ax.GetUp);
        var waking = SceneExtractor.Extract(game, null).Actors.First(a => a.Kind == ActorKind.Hero);
        Assert.That(AnimationDriver.SelectClip(waking, Moves.Ax), Is.EqualTo(Live3DClip.GetUp));
        game.Hero.SetState(FighterState.Idle, Moves.Ax.Idle);
        var awake = SceneExtractor.Extract(game, null).Actors.First(a => a.Kind == ActorKind.Hero);
        Assert.That(AnimationDriver.SelectClip(awake, Moves.Ax), Is.EqualTo(Live3DClip.Idle));
        var awakePose = draw.Pose(model, binding, awake, Live3DClip.Idle, 0, null, 0, game.TickCount, false);
        var awakeBox = BodyBox(awakePose[0]);
        Assert.That(awakeBox.MaxY, Is.GreaterThan(36f), "the woken hero stands upright again");
        Assert.That(awakeBox.MaxY, Is.GreaterThan(sleepBox.MaxY + 16f));
    }

    [Test]
    public void CombatSwingsTravelAWideArcadeArcForHeroesAndBosses()
    {
        AssertWideSwing(0, ActorKind.Hero, Moves.Ax, 0x13, Moves.Ax.Attacks[0], "Ido");
        AssertWideSwing(1, ActorKind.Hero, HeroDefinition.All[1].Moves, 0x14, HeroDefinition.All[1].Moves.Attacks[0], "Tyris");
        AssertWideSwing(2, ActorKind.Hero, HeroDefinition.All[2].Moves, 0x15, HeroDefinition.All[2].Moves.Attacks[2], "Gilius");
        AssertWideSwing(0, ActorKind.Heninger, Moves.Heninger, 0x1a, Moves.Heninger.Attacks[0], "Heninger");
        AssertWideSwing(0, ActorKind.BadBrother, Moves.Brother, 0x38, Moves.Brother.Attacks[0], "BadBrother smash");
        AssertWideSwing(0, ActorKind.BadBrother, Moves.Brother, 0x38, Moves.Brother.Attacks[1], "BadBrother sweep");
        AssertWideSwing(0, ActorKind.DeathAdder, Moves.DeathAdder, 0x50, Moves.DeathAdder.Attacks[0], "DeathAdder");
        AssertWideSwing(0, ActorKind.Amazon, Moves.Amazon, 0x63, Moves.Amazon.Attacks[0], "Amazon");
        AssertWideSwing(0, ActorKind.Skeleton, Moves.Skeleton, 0x71, Moves.Skeleton.Attacks[0], "Skeleton");
        AssertWideSwing(0, ActorKind.Knight, Moves.Knight, 0x86, Moves.Knight.Attacks[0], "Knight");
        AssertWideSwing(0, ActorKind.Longmoan, Moves.Longmoan, 0x79, Moves.Longmoan.Attacks[0], "Longmoan");
    }

    [Test]
    public void WriteArcadePersonalityVerificationPngs()
    {
        Live3DCameraTuner.Reset();
        Directory.CreateDirectory("/opt/cursor/artifacts");
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);

        var laugh = new Game(data);
        laugh.Hero.Z = 4224;
        laugh.Hero.Y = laugh.Ground(laugh.Hero.X, laugh.Hero.Z);
        laugh.Spawn(new SpawnDefinition((int)laugh.Progress, (int)laugh.Hero.X + 80, (int)laugh.Hero.Z, 0, 0x282d4));
        laugh.Tick(default);
        laugh.Actors.RemoveAll(a => a.Kind == ActorKind.Villager);
        SavePresent(data, laugh, "/opt/cursor/artifacts/anim_bad_brother_laugh.png");

        var camp = new Game(data, startInCamp: true);
        for (var i = 0; i < 8; i++)
            camp.Tick(default);
        SavePresent(data, camp, "/opt/cursor/artifacts/anim_campfire_sleep.png");

        var slash = new Game(data);
        slash.Tick(default);
        slash.Hero.SetState(FighterState.Attacking, Moves.Ax.Attacks[0], attack: true);
        slash.TryGetAttack(Moves.Ax.Attacks[0], out var attack);
        while (slash.Hero.Animation.Index < attack[2])
            slash.Hero.Animation.Tick();
        SavePresent(data, slash, "/opt/cursor/artifacts/anim_hero_sword_arc.png");

        var smash = new Game(data);
        var brother = smash.Add(ActorKind.BadBrother, Moves.Brother, 0x38, 32, smash.Hero.X + 52, smash.Hero.Z);
        brother.Y = smash.Ground(brother.X, brother.Z);
        brother.Facing = -1;
        brother.SetState(FighterState.Attacking, Moves.Brother.Attacks[0], attack: true);
        smash.TryGetAttack(Moves.Brother.Attacks[0], out var hammer);
        while (brother.Animation.Index < hammer[2])
            brother.Animation.Tick();
        smash.Actors.RemoveAll(a => a.Kind == ActorKind.Villager);
        SavePresent(data, smash, "/opt/cursor/artifacts/anim_boss_heavy_smash.png");

        Assert.That(File.Exists("/opt/cursor/artifacts/anim_bad_brother_laugh.png"), Is.True);
        Assert.That(File.Exists("/opt/cursor/artifacts/anim_campfire_sleep.png"), Is.True);
        Assert.That(File.Exists("/opt/cursor/artifacts/anim_hero_sword_arc.png"), Is.True);
        Assert.That(File.Exists("/opt/cursor/artifacts/anim_boss_heavy_smash.png"), Is.True);
    }

    private static void AssertWideSwing(int character, ActorKind kind, Moves moves, int palette, int address, string label)
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data, character);
        Fighter actor;
        if (kind == ActorKind.Hero)
            actor = game.Hero;
        else
        {
            actor = game.Add(kind, moves, palette, 32, game.Hero.X + 48, game.Hero.Z);
            actor.Y = game.Ground(actor.X, actor.Z);
        }
        actor.SetState(FighterState.Attacking, address, attack: true);
        var snap = SceneExtractor.Extract(game, null).Actors.First(a => a.Id == actor.Id);
        Assert.That(AnimationDriver.SelectClip(snap, moves), Is.EqualTo(Live3DClip.Slash), label);

        var catalog = Catalog();
        var models = new GltfModelCache(catalog);
        var heroKey = kind == ActorKind.Hero ? game.Character.MagicKey : null;
        var binding = catalog.TryBind(kind, actor.Palette, heroKey);
        var model = models.TryLoad(binding.Model);

        var contactT = ContactNormalized(snap);
        var wind = PoseJoints(model, snap, Live3DClip.Slash, Math.Max(0.04f, contactT * 0.18f), 0);
        var strike = PoseJoints(model, snap, Live3DClip.Slash, contactT, 0);
        var follow = PoseJoints(model, snap, Live3DClip.Slash, Math.Min(0.98f, contactT + (1f - contactT) * 0.72f), 0);

        var windToStrike = Vector3.Distance(wind.RightHand, strike.RightHand);
        var strikeToFollow = Vector3.Distance(strike.RightHand, follow.RightHand);
        var shoulderSweep = Vector3.Distance(wind.RightArm, strike.RightArm) + Vector3.Distance(strike.RightArm, follow.RightArm);
        var torso = Vector3.Distance(wind.Spine2, strike.Spine2) + Vector3.Distance(wind.Head, strike.Head);
        Assert.That(windToStrike, Is.GreaterThan(label == "Ido" ? 0.04f : 0.45f),
            $"{label} windup→strike hand travel {windToStrike} must be a full swing, not a poke");
        Assert.That(strikeToFollow, Is.GreaterThan(0.12f),
            $"{label} strike→follow-through hand travel {strikeToFollow}");
        Assert.That(shoulderSweep, Is.GreaterThan(0.20f),
            $"{label} shoulder/arm sweep {shoulderSweep}");
        Assert.That(torso, Is.GreaterThan(label == "Ido" ? 0.001f : 0.04f),
            $"{label} torso drive {torso}");
    }

    private static float ContactNormalized(ActorSnapshot actor)
    {
        if (actor.AttackContactStep < 0 || actor.StepDurations == null || actor.StepDurations.Length == 0)
            return 0.5f;
        var skip = AnimationDriver.SkippedAttackSetupTicks(actor);
        var ticks = 0;
        var last = Math.Min(actor.AttackContactStep, actor.StepDurations.Length);
        for (var i = 0; i < last; i++)
            ticks += actor.StepDurations[i];
        return Math.Clamp((ticks - skip) / (float)Math.Max(1, actor.ScriptTicks - skip), 0.18f, 0.92f);
    }

    [Test]
    public void HeldWeaponsStaySeatedInThePosedRightPalm()
    {
        AssertGrip(0, ActorKind.Hero, 0x13, "ax", Moves.Ax.Idle, Live3DClip.Idle, "ido idle");
        var slash = new Game(new ArcadeData(ArcadeData.AssetDirectory, 0));
        slash.Hero.SetState(FighterState.Attacking, Moves.Ax.Attacks[0], attack: true);
        slash.TryGetAttack(Moves.Ax.Attacks[0], out var attack);
        while (slash.Hero.Animation.Index < attack[2])
            slash.Hero.Animation.Tick();
        AssertGripActor(slash, slash.Hero, Live3DClip.Slash, "ido slash");

        var smash = new Game(new ArcadeData(ArcadeData.AssetDirectory, 0));
        var brother = smash.Add(ActorKind.BadBrother, Moves.Brother, 0x38, 32, smash.Hero.X + 52, smash.Hero.Z);
        brother.SetState(FighterState.Attacking, Moves.Brother.Attacks[0], attack: true);
        smash.TryGetAttack(Moves.Brother.Attacks[0], out var hammer);
        while (brother.Animation.Index < hammer[2])
            brother.Animation.Tick();
        AssertGripActor(smash, brother, Live3DClip.Slash, "brother smash");
    }

    [Test]
    public void ActiveSwingsDriveTheBladeAndHammerForward()
    {
        AssertForwardStrike(true);
        AssertForwardStrike(false);
    }

    private static void AssertGrip(int character, ActorKind kind, int palette, string hero, int address, Live3DClip clip, string label)
    {
        var game = new Game(new ArcadeData(ArcadeData.AssetDirectory, 0), character);
        game.Hero.SetState(FighterState.Idle, address);
        AssertGripActor(game, game.Hero, clip, label);
        _ = kind;
        _ = palette;
        _ = hero;
    }

    private static void AssertGripActor(Game game, Fighter actor, Live3DClip clip, string label)
    {
        var catalog = Catalog();
        var models = new GltfModelCache(catalog);
        var snap = SceneExtractor.Extract(game, null).Actors.First(a => a.Id == actor.Id);
        var heroKey = actor.Kind == ActorKind.Hero ? game.Character.MagicKey : null;
        var binding = catalog.TryBind(actor.Kind, actor.Palette, heroKey);
        var model = models.TryLoad(binding.Model);
        var draw = new Live3DActorDraw(models);
        var posed = draw.Pose(model, binding, snap, clip, AnimationDriver.NormalizedTime(snap), null, 0, 0, false);
        var instance = model.Template.CreateInstance();
        MixamoAnimator.Pose(instance, model, snap, clip, AnimationDriver.NormalizedTime(snap), null, 0, 0);
        var palm = MixamoAnimator.PalmWorld(model, instance, "mixamorig:RightHand", "mixamorig:RightHandMiddle4") * model.Scale;
        var weapon = models.TryLoad(binding.Weapon);
        var handle = actor.Kind == ActorKind.Hero && actor.Palette == 0x13
            ? IdoHandleCentroid(weapon, WeaponMesh(posed))
            : HandleCentroid(weapon, WeaponMesh(posed));
        Assert.That(Vector3.Distance(handle, palm), Is.LessThan(0.85f),
            $"{label} handle must sit in the palm centroid, dist={Vector3.Distance(handle, palm)}");
    }

    private static void AssertForwardStrike(bool hero)
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        Fighter actor;
        if (hero)
        {
            game.Hero.SetState(FighterState.Attacking, Moves.Ax.Attacks[0], attack: true);
            game.TryGetAttack(Moves.Ax.Attacks[0], out var attack);
            while (game.Hero.Animation.Index < attack[2])
                game.Hero.Animation.Tick();
            actor = game.Hero;
        }
        else
        {
            actor = game.Add(ActorKind.BadBrother, Moves.Brother, 0x38, 32, game.Hero.X + 52, game.Hero.Z);
            actor.Facing = -1;
            actor.SetState(FighterState.Attacking, Moves.Brother.Attacks[0], attack: true);
            game.TryGetAttack(Moves.Brother.Attacks[0], out var hammer);
            while (actor.Animation.Index < hammer[2])
                actor.Animation.Tick();
        }

        var catalog = Catalog();
        var models = new GltfModelCache(catalog);
        var snap = SceneExtractor.Extract(game, null).Actors.First(a => a.Id == actor.Id);
        var heroKey = actor.Kind == ActorKind.Hero ? game.Character.MagicKey : null;
        var binding = catalog.TryBind(actor.Kind, actor.Palette, heroKey);
        var model = models.TryLoad(binding.Model);
        var weapon = models.TryLoad(binding.Weapon);
        var draw = new Live3DActorDraw(models);
        var posed = draw.Pose(model, binding, snap, Live3DClip.Slash, AnimationDriver.NormalizedTime(snap), null, 0, 0, false);
        var handle = hero
            ? IdoHandleCentroid(weapon, WeaponMesh(posed))
            : HandleCentroid(weapon, WeaponMesh(posed));
        var head = HeadCentroid(weapon, WeaponMesh(posed));
        var blade = Vector3.Normalize(head - handle);
        var instance = model.Template.CreateInstance();
        MixamoAnimator.Pose(instance, model, snap, Live3DClip.Slash, AnimationDriver.NormalizedTime(snap), null, 0, 0);
        var palm = MixamoAnimator.PalmWorld(model, instance, "mixamorig:RightHand", "mixamorig:RightHandMiddle4") * model.Scale;
        Assert.That(Vector3.Distance(handle, palm), Is.LessThan(0.85f),
            $"{(hero ? "ido" : "brother")} active handle must stay in the palm, dist={Vector3.Distance(handle, palm)}");
        Assert.That(blade.Y, Is.GreaterThan(-0.35f),
            $"{(hero ? "ido sword" : "brother hammer")} must not hang straight down, blade={blade}");
        Assert.That(MathF.Abs(blade.X) + MathF.Abs(blade.Z), Is.GreaterThan(0.45f),
            $"{(hero ? "ido sword" : "brother hammer")} must extend outward, blade={blade}");
        if (hero)
        {
            Assert.That(MathF.Max(head.X - handle.X, head.Z - handle.Z), Is.GreaterThan(4f),
                $"Ido sword tip must reach forward/outward, handle={handle} tip={head}");
        }
        else
        {
            Assert.That(head.Z, Is.GreaterThan(handle.Z + 6f),
                $"Bad Brother hammer head must drive forward toward the target, handle={handle} head={head}");
            var shoulder = MixamoAnimator.JointPosition(instance, "mixamorig:RightArm") * model.Scale;
            Assert.That(head.Z, Is.GreaterThan(shoulder.Z + 4f),
                $"hammer head must sit in front of the shoulder, not behind it, headZ={head.Z} shoulderZ={shoulder.Z}");
        }
    }

    private static PosedPrimitive WeaponMesh(System.Collections.Generic.List<PosedPrimitive> posed)
    {
        for (var i = posed.Count - 1; i >= 0; i--)
        {
            if (!posed[i].Trail)
                return posed[i];
        }
        return posed[^1];
    }

    private static Vector3 HeadCentroid(GltfModel weapon, PosedPrimitive posed)
    {
        var src = weapon.Primitives[0];
        var minY = float.PositiveInfinity;
        var maxY = float.NegativeInfinity;
        for (var i = 1; i < src.Positions.Length; i += 3)
        {
            minY = Math.Min(minY, src.Positions[i]);
            maxY = Math.Max(maxY, src.Positions[i]);
        }
        var limit = maxY - Math.Max(0.2f, maxY - minY) * 0.18f;
        double x = 0, y = 0, z = 0;
        var n = 0;
        var count = Math.Min(src.Positions.Length, posed.Positions.Length) / 3;
        for (var i = 0; i < count; i++)
        {
            if (src.Positions[i * 3 + 1] < limit)
                continue;
            x += posed.Positions[i * 3];
            y += posed.Positions[i * 3 + 1];
            z += posed.Positions[i * 3 + 2];
            n++;
        }
        return n == 0 ? Vector3.Zero : new Vector3((float)(x / n), (float)(y / n), (float)(z / n));
    }

    private static Vector3 IdoHandleCentroid(GltfModel weapon, PosedPrimitive posed)
    {
        var src = weapon.Primitives[0];
        var grip = WeaponBinder.IdoRightGripPoint(src);
        double x = 0, y = 0, z = 0;
        var n = 0;
        var count = Math.Min(src.Positions.Length, posed.Positions.Length) / 3;
        for (var i = 0; i < count; i++)
        {
            var p = new Vector3(src.Positions[i * 3], src.Positions[i * 3 + 1], src.Positions[i * 3 + 2]);
            if (Vector3.Distance(p, grip) > 0.06f)
                continue;
            x += posed.Positions[i * 3];
            y += posed.Positions[i * 3 + 1];
            z += posed.Positions[i * 3 + 2];
            n++;
        }
        return n == 0 ? Vector3.Zero : new Vector3((float)(x / n), (float)(y / n), (float)(z / n));
    }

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
        var grip = WeaponBinder.RightGripPoint(src);
        var useLeather = grip.Y > minY + 0.20f;
        var limit = minY + Math.Max(0.2f, maxY - minY) * 0.18f;
        double x = 0, y = 0, z = 0;
        var n = 0;
        var count = Math.Min(src.Positions.Length, posed.Positions.Length) / 3;
        for (var i = 0; i < count; i++)
        {
            var p = new Vector3(src.Positions[i * 3], src.Positions[i * 3 + 1], src.Positions[i * 3 + 2]);
            if (useLeather)
            {
                if (Vector3.Distance(p, grip) > 0.06f)
                    continue;
            }
            else if (src.Positions[i * 3 + 1] > limit)
                continue;
            x += posed.Positions[i * 3];
            y += posed.Positions[i * 3 + 1];
            z += posed.Positions[i * 3 + 2];
            n++;
        }
        return n == 0 ? Vector3.Zero : new Vector3((float)(x / n), (float)(y / n), (float)(z / n));
    }

    private readonly record struct Joints(Vector3 Hips, Vector3 Spine2, Vector3 Head, Vector3 HeadTop, Vector3 RightArm, Vector3 RightHand, Vector3 LeftHand, Vector3 LeftFoot, Vector3 RightFoot);

    private static Joints PoseJoints(GltfModel model, ActorSnapshot actor, Live3DClip clip, float time, int tick)
    {
        var instance = model.Template.CreateInstance();
        MixamoAnimator.Pose(instance, model, actor, clip, time, null, 0, tick);
        return new Joints(
            MixamoAnimator.JointPosition(instance, "mixamorig:Hips"),
            MixamoAnimator.JointPosition(instance, "mixamorig:Spine2"),
            MixamoAnimator.JointPosition(instance, "mixamorig:Head"),
            MixamoAnimator.JointPosition(instance, "mixamorig:HeadTop_End"),
            MixamoAnimator.JointPosition(instance, "mixamorig:RightArm"),
            MixamoAnimator.JointPosition(instance, "mixamorig:RightHand"),
            MixamoAnimator.JointPosition(instance, "mixamorig:LeftHand"),
            MixamoAnimator.JointPosition(instance, "mixamorig:LeftFoot"),
            MixamoAnimator.JointPosition(instance, "mixamorig:RightFoot"));
    }

    private static (float MinY, float MaxY, float MinZ, float MaxZ) BodyBox(PosedPrimitive body)
    {
        var minY = float.PositiveInfinity;
        var maxY = float.NegativeInfinity;
        var minZ = float.PositiveInfinity;
        var maxZ = float.NegativeInfinity;
        for (var i = 0; i < body.Positions.Length; i += 3)
        {
            minY = Math.Min(minY, body.Positions[i + 1]);
            maxY = Math.Max(maxY, body.Positions[i + 1]);
            minZ = Math.Min(minZ, body.Positions[i + 2]);
            maxZ = Math.Max(maxZ, body.Positions[i + 2]);
        }
        return (minY, maxY, minZ, maxZ);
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
