using System;
using System.Linq;
using NUnit.Framework;

namespace GoldenAxe.Tests;

public class Live3DThrowPoseTests
{
    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    public void OverheadHoldRotatesTheLiftedEnemyAndKeepsArcadeState(int character)
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data, character);
        var hero = game.Hero;
        var victim = game.Add(ActorKind.Heninger, Moves.Heninger, 0x18, 16, hero.X + 16, hero.Z);
        victim.Cooldown = 10000;
        game.Tick(new GameInput(1, Attack: true));
        Assert.That(hero.State, Is.EqualTo(FighterState.Grabbing));
        Assert.That(victim.State, Is.EqualTo(FighterState.Held));

        var grabbed = SceneExtractor.Extract(game, null).Actors.Single(a => a.Id == victim.Id);
        Assert.That(Math.Abs(Live3DThrowPose.PitchRadians(grabbed)), Is.LessThan(0.20f),
            "a side grab must keep the enemy upright until the overhead lift");

        for (var tick = 0; tick < 200 && !(hero.State == FighterState.Throwing && victim.Y < hero.Y - 12); tick++)
            game.Tick(default);
        Assert.That(hero.State, Is.EqualTo(FighterState.Throwing));
        Assert.That(victim.HeldBy, Is.SameAs(hero));
        Assert.That(victim.Y, Is.LessThan(hero.Y - 12));

        var arcadeX = victim.X;
        var arcadeY = victim.Y;
        var arcadeZ = victim.Z;
        var held = SceneExtractor.Extract(game, null).Actors.Single(a => a.Id == victim.Id);
        var pitch = Live3DThrowPose.PitchRadians(held);
        Assert.That(Math.Abs(pitch), Is.GreaterThan(1.20f),
            $"overhead hold must rotate the enemy into a horizontal/inverted carry, pitch={pitch:0.00}");
        Assert.That(AnimationDriver.SelectClip(held, Moves.Heninger), Is.EqualTo(Live3DClip.Hurt));

        Assert.That(victim.X, Is.EqualTo(arcadeX));
        Assert.That(victim.Y, Is.EqualTo(arcadeY));
        Assert.That(victim.Z, Is.EqualTo(arcadeZ));
        Assert.That(victim.HeldBy, Is.SameAs(hero));
    }

    [TestCase((int)ActorKind.Heninger, 0x18)]
    [TestCase((int)ActorKind.Longmoan, 0x19)]
    [TestCase((int)ActorKind.Amazon, 0x63)]
    [TestCase((int)ActorKind.Skeleton, 0x71)]
    public void EveryThrowableEnemyUsesTheOverheadCarryPitch(int kindValue, int palette)
    {
        var kind = (ActorKind)kindValue;
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        var hero = game.Hero;
        var moves = kind switch
        {
            ActorKind.Longmoan => Moves.Longmoan,
            ActorKind.Amazon => Moves.Amazon,
            ActorKind.Skeleton => Moves.Skeleton,
            _ => Moves.Heninger
        };
        var victim = game.Add(kind, moves, palette, 16, hero.X + 16, hero.Z);
        victim.Cooldown = 10000;
        game.Tick(new GameInput(1, Attack: true));
        for (var tick = 0; tick < 200 && !(hero.State == FighterState.Throwing && victim.Y < hero.Y - 12); tick++)
            game.Tick(default);
        Assert.That(victim.HeldBy, Is.SameAs(hero));
        var held = SceneExtractor.Extract(game, null).Actors.Single(a => a.Id == victim.Id);
        Assert.That(Math.Abs(Live3DThrowPose.PitchRadians(held)), Is.GreaterThan(1.20f),
            $"{kind} must rotate overhead while lifted");
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    public void ThrownEnemyInterpolatesUprightWhileFallingWithoutASnap(int character)
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data, character);
        var hero = game.Hero;
        var victim = game.Add(ActorKind.Heninger, Moves.Heninger, 0x18, 16, hero.X + 16, hero.Z);
        victim.Cooldown = 10000;
        game.Tick(new GameInput(1, Attack: true));
        for (var tick = 0; tick < 240 && victim.State != FighterState.Flying; tick++)
            game.Tick(default);
        Assert.That(victim.State, Is.EqualTo(FighterState.Flying));
        Assert.That(victim.HeldBy, Is.Null);

        float? previous = null;
        var samples = 0;
        var startPitch = 0f;
        while (victim.State == FighterState.Flying && samples < 80)
        {
            var falling = SceneExtractor.Extract(game, null).Actors.Single(a => a.Id == victim.Id);
            var pitch = Math.Abs(Live3DThrowPose.PitchRadians(falling));
            var height = (float)(falling.Ground - falling.Y);
            if (samples == 0)
            {
                startPitch = pitch;
                Assert.That(pitch, Is.GreaterThan(1.00f),
                    "the released enemy must keep the overhead rotation at the start of the fall");
            }
            if (previous.HasValue)
            {
                Assert.That(pitch, Is.LessThanOrEqualTo(previous.Value + 0.04f),
                    "falling rotation must ease toward upright without snapping backward");
                Assert.That(previous.Value - pitch, Is.LessThan(0.55f),
                    "falling rotation must not snap upright in a single tick");
            }
            previous = pitch;
            samples++;
            if (height < 4f)
                break;
            game.Tick(default);
        }

        Assert.That(samples, Is.GreaterThan(4), "the throw arc must last long enough to show a smooth recovery");
        Assert.That(previous, Is.Not.Null);
        Assert.That(previous.Value, Is.LessThan(startPitch - 0.45f),
            "the thrown body must rotate back toward upright as it descends");
        Assert.That(victim.X, Is.Not.EqualTo(hero.X), "arcade throw travel stays on the simulation path");
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    public void KnightThrowRotatesTheHeldHeroOverheadThenRightsTheFall(int character)
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data, character);
        var hero = game.Hero;
        var knight = game.Add(ActorKind.Knight, Moves.Knight, 0x86, 48, hero.X + 28, hero.Z);
        knight.Cooldown = 0;
        for (var tick = 0; tick < 5 && hero.HeldBy == null; tick++)
            game.Tick(default);
        Assert.That(hero.HeldBy, Is.SameAs(knight));

        var held = SceneExtractor.Extract(game, null).Actors.Single(a => a.Id == hero.Id);
        Assert.That(Math.Abs(Live3DThrowPose.PitchRadians(held)), Is.GreaterThan(1.20f),
            "a knight overhead carry must rotate the hero");

        for (var tick = 0; tick < 30 && hero.HeldBy != null; tick++)
            game.Tick(default);
        Assert.That(hero.State, Is.EqualTo(FighterState.Flying));
        var released = SceneExtractor.Extract(game, null).Actors.Single(a => a.Id == hero.Id);
        var start = Math.Abs(Live3DThrowPose.PitchRadians(released));
        Assert.That(start, Is.GreaterThan(1.00f));

        float last = start;
        for (var tick = 0; tick < 80 && hero.State == FighterState.Flying; tick++)
        {
            game.Tick(default);
            if (hero.State != FighterState.Flying)
                break;
            var falling = SceneExtractor.Extract(game, null).Actors.Single(a => a.Id == hero.Id);
            var pitch = Math.Abs(Live3DThrowPose.PitchRadians(falling));
            Assert.That(pitch, Is.LessThanOrEqualTo(last + 0.04f));
            Assert.That(last - pitch, Is.LessThan(0.70f), "knight-throw recovery must stay continuous");
            last = pitch;
        }
        Assert.That(last, Is.LessThan(start - 0.40f));
    }

    [Test]
    public void CombatKnockbackDoesNotUseTheOverheadThrowRotation()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        var enemy = game.Add(ActorKind.Heninger, Moves.Heninger, 0x18, 16, game.Hero.X + 20, game.Hero.Z);
        enemy.SetState(FighterState.Flying, enemy.Moves.Collapse);
        enemy.CombatKnockback = true;
        enemy.Y -= 24;
        var snapshot = SceneExtractor.Extract(game, null).Actors.Single(a => a.Id == enemy.Id);
        Assert.That(Live3DThrowPose.PitchRadians(snapshot), Is.EqualTo(0f).Within(0.001f),
            "a normal knockdown flight must keep the existing falling pose");
    }
}
