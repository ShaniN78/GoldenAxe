using System;
using System.IO;
using System.Linq;
using System.Numerics;
using NUnit.Framework;

namespace GoldenAxe.Tests;

/// <summary>
/// Jump down-stab (Plunge) for Ax, Tyris and Gilius, including Live 3D clip routing.
/// </summary>
public class PlungeMoveTests
{
    [TestCase(0, 48)]
    [TestCase(1, 342)]
    [TestCase(2, 918)]
    public void StandingJumpDownAttackEntersPlungeAndLandsCleanly(int character, int plungeFrame)
    {
        var game = new Game(new ArcadeData(ArcadeData.AssetDirectory, 0), character, new Random(0));
        var hero = game.Hero;
        game.Actors.RemoveAll(a => a != hero);

        game.Tick(new GameInput(Jump: true));
        while (hero.State == FighterState.Crouching)
            game.Tick(default);
        Assert.That(hero.State, Is.EqualTo(FighterState.Jumping));
        Assert.That(Math.Abs(hero.Vx), Is.LessThanOrEqualTo(2), "standing jump must not carry run momentum");

        for (var tick = 0; tick < 8; tick++)
            game.Tick(default);
        Assert.That(hero.State, Is.EqualTo(FighterState.Jumping));

        game.Tick(new GameInput(Z: 1, Attack: true));
        Assert.That(hero.State, Is.EqualTo(FighterState.Jumping));
        Assert.That(hero.Animation.Address, Is.EqualTo(game.Character.Plunge));
        Assert.That(hero.Animation.Current.Frame, Is.EqualTo(plungeFrame));
        Assert.That(game.TryGetAttack(game.Character.Plunge, out var attack), Is.True);
        Assert.That(hero.Animation.Index, Is.EqualTo(attack[2]),
            "plunge hitboxes must be active on the first plunge tick");

        var dustBeforeLand = game.LandingDust.Count;
        for (var tick = 0; tick < 90 && hero.State == FighterState.Jumping; tick++)
            game.Tick(default);

        Assert.That(hero.State, Is.EqualTo(FighterState.Idle));
        Assert.That(hero.Animation.Address, Is.EqualTo(hero.Moves.Idle));
        Assert.That(hero.Vx, Is.Zero);
        Assert.That(hero.Vy, Is.Zero);
        Assert.That(hero.Y, Is.EqualTo(game.Ground(hero.X, hero.Z)));
        Assert.That(game.LandingDust.Count, Is.GreaterThan(dustBeforeLand),
            "landing from Plunge must spawn the normal landing dust");
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    public void RunningJumpDownAttackEntersPlungeAndStrikesAnEnemy(int character)
    {
        var game = new Game(new ArcadeData(ArcadeData.AssetDirectory, 0), character, new Random(0));
        var hero = game.Hero;
        game.Actors.RemoveAll(a => a != hero);

        var run = new GameInput(X: 1, Run: true);
        for (var tick = 0; tick < 12; tick++)
            game.Tick(run);
        game.Tick(run with { Jump = true });
        while (hero.State == FighterState.Crouching)
            game.Tick(default);
        Assert.That(hero.State, Is.EqualTo(FighterState.Jumping));
        Assert.That(Math.Abs(hero.Vx), Is.GreaterThan(2));

        game.Tick(new GameInput(Z: 1, Attack: true));
        Assert.That(hero.Animation.Address, Is.EqualTo(game.Character.Plunge));

        var target = game.Add(ActorKind.Heninger, Moves.Heninger, 0x18, 48, hero.X + 10, hero.Z);
        target.Y = game.Ground(target.X, target.Z);
        target.SetState(FighterState.Chuckling);
        for (var tick = 0; tick < 90 && hero.State == FighterState.Jumping; tick++)
            game.Tick(default);

        Assert.That(hero.State, Is.EqualTo(FighterState.Idle));
        Assert.That(hero.Animation.Address, Is.EqualTo(hero.Moves.Idle));
        Assert.That(target.Health, Is.LessThan(48), "the downward plunge must strike the enemy below");
        Assert.That(hero.Vx, Is.Zero);
    }

    [TestCase(0, "characters/ido.glb")]
    [TestCase(1, "characters/tyris.glb")]
    [TestCase(2, "characters/gilius.glb")]
    public void Live3DResolvesPlungeClipWithSafeFallback(int character, string modelPath)
    {
        var game = new Game(new ArcadeData(ArcadeData.AssetDirectory, 0), character, new Random(0));
        game.Hero.SetState(FighterState.Jumping, game.Character.Plunge, attack: true);
        var plunge = SceneExtractor.Extract(game, null).Actors.First(a => a.Kind == ActorKind.Hero);
        Assert.That(plunge.AnimationAddress, Is.EqualTo(HeroDefinition.All[character].Plunge));
        Assert.That(AnimationDriver.SelectClip(plunge, game.Character.Moves), Is.EqualTo(Live3DClip.Plunge));

        Assert.That(MixamoAnimator.BakedClipName(null, plunge, Live3DClip.Plunge), Is.EqualTo("Plunge"),
            "Plunge ROM addresses must prefer the dedicated Plunge clip");

        var withClip = new GltfModel();
        withClip.ClipIndex["Idle"] = 0;
        withClip.ClipIndex["JumpAttack"] = 1;
        withClip.ClipIndex["Plunge"] = 2;
        Assert.That(MixamoAnimator.BakedClipName(withClip, plunge, Live3DClip.Plunge), Is.EqualTo("Plunge"));

        var catalog = new Assets3DCatalog([Path.Combine(AppContext.BaseDirectory, "Assets", "3D")]);
        var models = new GltfModelCache(catalog);
        var model = models.TryLoad(modelPath);
        Assert.That(model, Is.Not.Null);
        var selected = MixamoAnimator.BakedClipName(model, plunge, Live3DClip.Plunge);
        if (model.ClipIndex.ContainsKey("Plunge"))
            Assert.That(selected, Is.EqualTo("Plunge"),
                "a GLB with a baked Plunge clip must play that clip directly");
        else
        {
            Assert.That(selected, Is.EqualTo("JumpAttack").Or.EqualTo("Jump").Or.EqualTo("Plunge"),
                "a GLB without Plunge must fall back without selecting Idle");
            Assert.That(selected, Is.Not.EqualTo("Idle"));
        }
        if (character == 0)
            Assert.That(model.ClipIndex.ContainsKey("Plunge"), Is.True,
                "Ido v2 ships a baked Plunge clip, so Live 3D must not need the fallback");

        game.Hero.SetState(FighterState.Jumping, game.Character.Moves.JumpAttack, attack: true);
        var jumpAttack = SceneExtractor.Extract(game, null).Actors.First(a => a.Kind == ActorKind.Hero);
        Assert.That(AnimationDriver.SelectClip(jumpAttack, game.Character.Moves), Is.EqualTo(Live3DClip.Slash));

        var plungeClip = AnimationDriver.SelectClip(plunge, game.Character.Moves);
        var plungeBlade = Blade(model, plunge, plungeClip, 0.55f);
        var jumpBlade = Blade(model, jumpAttack, Live3DClip.Slash, 0.55f);
        if (!model.ClipIndex.ContainsKey("Plunge"))
        {
            Assert.That(plungeBlade.Y, Is.LessThan(jumpBlade.Y - 0.08f),
                $"fallback plunge must pitch the weapon downward, plungeY={plungeBlade.Y} jumpAttackY={jumpBlade.Y}");
        }
    }

    private static Vector3 Blade(GltfModel model, ActorSnapshot actor, Live3DClip clip, float time)
    {
        var instance = model.Template.CreateInstance();
        MixamoAnimator.Pose(instance, model, actor, clip, time, null, 0, 12);
        return MixamoAnimator.BladeDirection(instance, "mixamorig:RightForeArm", "mixamorig:RightHand",
            "mixamorig:RightHandMiddle4", combatSwing: true, throughKnuckles: true);
    }
}
