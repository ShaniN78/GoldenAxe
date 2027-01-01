using System.IO;
using System.Linq;
using NUnit.Framework;

namespace GoldenAxe.Tests;

public class AirstrikeTests
{
    private static ArcadeData Stage1() => new(ArcadeData.AssetDirectory, 0);

    [TestCase(1, 1, 4)]
    [TestCase(3, 2, 7)]
    [TestCase(5, 3, 11)]
    [TestCase(6, 4, 18)]
    public void IdoMagicStartsAScaledAirstrike(int potions, int level, int bombs)
    {
        var game = new Game(Stage1(), character: 0);
        game.Actors.RemoveAll(a => a != game.Hero);
        typeof(Game).GetProperty(nameof(Game.Potions))!.SetValue(game, potions);
        game.Tick(new GameInput(Magic: true));

        Assert.That(game.Character.MagicKey, Is.EqualTo("ax"));
        Assert.That(game.MagicLevel, Is.EqualTo(level));
        Assert.That(game.Airstrike.Active, Is.True);
        Assert.That(game.Airstrike.Level, Is.EqualTo(level));
        Assert.That(game.Airstrike.PlannedBombCount, Is.EqualTo(bombs));
        Assert.That(Airstrike.SalvoSize(level), Is.EqualTo(bombs));
        Assert.That(game.MagicTick, Is.Zero);
        Assert.That(game.Potions, Is.Zero);
    }

    [TestCase(1)]
    [TestCase(2)]
    public void OtherHeroesDoNotLaunchTheAirstrike(int character)
    {
        var game = new Game(Stage1(), character);
        game.Actors.RemoveAll(a => a != game.Hero);
        typeof(Game).GetProperty(nameof(Game.Potions))!.SetValue(game, character == 1 ? 5 : 3);
        game.Tick(new GameInput(Magic: true));

        Assert.That(game.MagicTick, Is.GreaterThanOrEqualTo(0));
        Assert.That(game.Airstrike.Active, Is.False);
        Assert.That(game.Character.MagicKey, Is.Not.EqualTo("ax"));
    }

    [Test]
    public void CoopIdoMagicStillLaunchesWhenAxIsPlayerTwo()
    {
        var game = new Game(Stage1(), character: 1);
        Assert.That(game.JoinPlayer2(0), Is.True);
        game.Player2.Potions = 1;
        game.Hero2.X = game.Hero.X + 20;
        game.Hero2.Z = game.Hero.Z;
        game.TickCoop(new CoopInput(default, new GameInput(Magic: true)));

        Assert.That(game.MagicCharacter.MagicKey, Is.EqualTo("ax"));
        Assert.That(game.Airstrike.Active, Is.True);
        Assert.That(game.Airstrike.Level, Is.EqualTo(1));
    }

    [Test]
    public void FlightShadowAndBombsAdvanceThenDetonate()
    {
        var game = new Game(Stage1(), character: 0);
        game.Actors.RemoveAll(a => a != game.Hero);
        var enemy = game.Add(ActorKind.Heninger, Moves.Heninger, 0x18, 16, game.Hero.X + 40, game.Hero.Z);
        enemy.Cooldown = 10000;
        var health = enemy.Health;
        game.Tick(new GameInput(Magic: true));

        var startX = game.Airstrike.X;
        var startShadow = game.Airstrike.ShadowX;
        Assert.That(game.Airstrike.ShadowX, Is.EqualTo(game.Airstrike.X).Within(0.01));
        Assert.That(game.Airstrike.ShadowZ, Is.EqualTo(game.Airstrike.Z).Within(0.01));
        Assert.That(game.Airstrike.ShadowY, Is.EqualTo(game.Ground(game.Hero.X, game.Hero.Z)).Within(2));
        Assert.That(game.Airstrike.Y, Is.LessThan(game.Airstrike.ShadowY - 40));

        for (var i = 0; i < 12; i++)
            game.Tick(default);

        Assert.That(game.Airstrike.Active, Is.True);
        Assert.That(game.Airstrike.X, Is.GreaterThan(startX));
        Assert.That(game.Airstrike.ShadowX, Is.GreaterThan(startShadow));
        Assert.That(game.Airstrike.Tick, Is.EqualTo(12));

        var sawFalling = false;
        var sawBlast = false;
        var detonations = 0;
        for (var i = 0; i < 90 && game.Airstrike.Active; i++)
        {
            game.Tick(default);
            sawFalling |= game.Airstrike.Bombs.Any(b => b.Falling);
            sawBlast |= game.Airstrike.Bombs.Any(b => b.DetonateTick >= 0);
            if (game.Airstrike.DetonationCount > detonations)
                detonations = game.Airstrike.DetonationCount;
        }

        Assert.That(sawFalling, Is.True);
        Assert.That(sawBlast, Is.True);
        Assert.That(detonations, Is.GreaterThanOrEqualTo(3));
        Assert.That(enemy.Health, Is.LessThan(health), "Original magic damage still lands while the airstrike plays.");
    }

    [Test]
    public void MagicDamageAndDurationStayOnTheArcadePath()
    {
        var game = new Game(Stage1(), character: 0);
        game.Actors.RemoveAll(a => a != game.Hero);
        var enemy = game.Add(ActorKind.Heninger, Moves.Heninger, 0x18, 16, game.Hero.X + 36, game.Hero.Z);
        enemy.Cooldown = 10000;
        game.Tick(new GameInput(Magic: true));
        var duration = game.MagicDuration;
        var peakHealth = enemy.Health;
        while (game.MagicTick >= 0 && game.MagicTick < game.MagicShakeStart)
        {
            Assert.That(enemy.Health, Is.EqualTo(peakHealth));
            game.Tick(default);
        }
        while (game.MagicTick >= 0)
            game.Tick(default);

        Assert.That(game.MagicTick, Is.EqualTo(-1));
        Assert.That(duration, Is.GreaterThanOrEqualTo(60));
        Assert.That(enemy.Health, Is.EqualTo(12));
    }

    [Test]
    public void StageChangeAndCampResetTheAirstrike()
    {
        var game = new Game(Stage1(), character: 0);
        game.Tick(new GameInput(Magic: true));
        Assert.That(game.Airstrike.Active, Is.True);

        var next = game.ContinueIn(new ArcadeData(ArcadeData.AssetDirectory, 1));
        Assert.That(next.Airstrike.Active, Is.False);
        Assert.That(next.Airstrike.Bombs, Is.Empty);

        game.Airstrike.Reset();
        Assert.That(game.Airstrike.Active, Is.False);

        var campGame = new Game(Stage1(), character: 0);
        campGame.Tick(new GameInput(Magic: true));
        Assert.That(campGame.Airstrike.Active, Is.True);
        typeof(Game).GetProperty(nameof(Game.Complete))!.SetValue(campGame, true);
        campGame.StartCamp();
        Assert.That(campGame.Airstrike.Active, Is.False);
    }

    [Test]
    public void BomberAssetIsRegisteredAndDecodable()
    {
        var assets = Path.Combine(System.AppContext.BaseDirectory, "Assets", "3D");
        var catalog = new Assets3DCatalog([assets]);
        Assert.That(File.Exists(Path.Combine(assets, Airstrike.ModelPath)), Is.True);
        var cache = new GltfModelCache(catalog);
        var model = cache.TryLoad(Airstrike.ModelPath);
        Assert.That(model, Is.Not.Null);
        Assert.That(model.Primitives, Is.Not.Empty);
        Assert.That(model.Primitives.Sum(p => p.Indices.Length / 3), Is.GreaterThan(1000));
        var manifest = File.ReadAllText(Path.Combine(assets, "manifest.json"));
        Assert.That(manifest, Does.Contain(Airstrike.ModelPath));
    }

    [Test]
    public void ProceduralAirstrikeAudioSynthesizesWithoutADevice()
    {
        var flyby = AirstrikeAudio.Synthesize(AirstrikeCue.Flyby, 2);
        var blast = AirstrikeAudio.Synthesize(AirstrikeCue.Explosion, 4);
        Assert.That(flyby.Length, Is.GreaterThan(1000));
        Assert.That(blast.Length, Is.GreaterThan(1000));
        Assert.That(flyby.Any(s => s != 0), Is.True);
        Assert.That(blast.Any(s => s != 0), Is.True);
    }
}
