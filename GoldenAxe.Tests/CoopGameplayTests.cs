using System.Linq;
using Avalonia.Input;
using NUnit.Framework;

namespace GoldenAxe.Tests;

public class CoopGameplayTests
{
    private static ArcadeData Stage1() => new(ArcadeData.AssetDirectory, 0);

    [Test]
    public void PressingPDoesNotPauseAndEscapeDoes()
    {
        using var campaign = new Campaign(sound: false);
        for (var i = 0; i <= Campaign.IntroDurationTicks / 6; i++)
            campaign.Update(0.1);
        campaign.SetKey(Key.LeftCtrl, true);
        campaign.SetKey(Key.LeftCtrl, false);
        for (var i = 0; i < 12; i++)
            campaign.Update(0.1);
        campaign.SetKey(Key.LeftCtrl, true);
        campaign.SetKey(Key.LeftCtrl, false);
        campaign.Update(1.0 / 60);
        campaign.SetKey(Key.LeftCtrl, true);
        campaign.SetKey(Key.LeftCtrl, false);
        for (var i = 0; i < 12; i++)
            campaign.Update(0.1);

        campaign.SetKey(Key.P, true);
        campaign.SetKey(Key.P, false);
        campaign.Update(1.0 / 60);
        var pause = (PauseScreen)typeof(Campaign).GetField("m_pause", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(campaign);
        Assert.That(pause!.Paused, Is.False);

        campaign.SetKey(Key.Escape, true);
        campaign.SetKey(Key.Escape, false);
        campaign.Update(1.0 / 60);
        Assert.That(pause.Paused, Is.True);
    }

    [Test]
    public void Player2JoinsWithADistinctHeroAndKeepsIndependentResources()
    {
        var game = new Game(Stage1(), character: 0);
        Assert.That(game.JoinPlayer2(0), Is.True);
        Assert.That(game.Player2Joined, Is.True);
        Assert.That(game.Character.MagicKey, Is.EqualTo("ax"));
        Assert.That(game.Player2.Character.MagicKey, Is.Not.EqualTo("ax"));
        Assert.That(game.Hero2.HeroKey, Is.EqualTo(game.Player2.Character.MagicKey));
        Assert.That(game.Player2.Lives, Is.EqualTo(Game.StartingLives));
        Assert.That(game.Player2.Potions, Is.EqualTo(1));
        Assert.That(game.JoinPlayer2(1), Is.False);
    }

    [Test]
    public void MidGameDropInAddsPlayer2WithoutResettingPlayer1()
    {
        var game = new Game(Stage1(), character: 0);
        game.Hero.Health = 20;
        game.TickCoop(new CoopInput(default, default, JoinPlayer2: true));
        Assert.That(game.Player2Joined, Is.True);
        Assert.That(game.Hero.Health, Is.EqualTo(20));
        Assert.That(game.Hero2, Is.Not.Null);
        Assert.That(game.Actors.Count(a => a.Kind == ActorKind.Hero), Is.EqualTo(2));
    }

    [Test]
    public void FriendlyFireIsOnByDefaultAndCanBeTurnedOff()
    {
        var previous = CoopSettings.FriendlyFire;
        try
        {
            CoopSettings.FriendlyFire = true;
            var game = new Game(Stage1(), character: 0);
            game.JoinPlayer2(2);
            game.FriendlyFire = true;
            game.Hero.X = game.Progress + 80;
            game.Hero2.X = game.Progress + 96;
            game.Hero2.Z = game.Hero.Z;
            game.Hero.Y = game.Ground(game.Hero.X, game.Hero.Z);
            game.Hero2.Y = game.Ground(game.Hero2.X, game.Hero2.Z);
            game.Hero.Facing = 1;
            game.Hero2.Invulnerable = 0;
            for (var i = 0; i < 4; i++)
                game.Tick(default);
            var health = game.Hero2.Health;
            for (var i = 0; i < 24; i++)
                game.TickCoop(new CoopInput(new GameInput(Attack: true), default));
            Assert.That(game.Hero2.Health, Is.LessThan(health));

            CoopSettings.FriendlyFire = false;
            game = new Game(Stage1(), character: 0);
            game.JoinPlayer2(2);
            game.FriendlyFire = false;
            game.Hero.X = game.Progress + 80;
            game.Hero2.X = game.Progress + 96;
            game.Hero2.Z = game.Hero.Z;
            game.Hero.Y = game.Ground(game.Hero.X, game.Hero.Z);
            game.Hero2.Y = game.Ground(game.Hero2.X, game.Hero2.Z);
            game.Hero.Facing = 1;
            game.Hero2.Invulnerable = 0;
            for (var i = 0; i < 4; i++)
                game.Tick(default);
            health = game.Hero2.Health;
            for (var i = 0; i < 24; i++)
                game.TickCoop(new CoopInput(new GameInput(Attack: true), default));
            Assert.That(game.Hero2.Health, Is.EqualTo(health));
        }
        finally
        {
            CoopSettings.FriendlyFire = previous;
        }
    }

    [Test]
    public void CameraKeepsTheTrailingHeroOnScreen()
    {
        var game = new Game(Stage1(), character: 0);
        game.JoinPlayer2(2);
        game.Hero.X = game.Progress + 200;
        game.Hero2.X = game.Progress + 20;
        var camera = game.CameraX;
        for (var i = 0; i < 30; i++)
            game.TickCoop(new CoopInput(new GameInput(X: 1), default));
        Assert.That(game.Project(game.Hero2.X, game.Hero2.Z, game.Hero2.Y).X, Is.GreaterThan(8));
        Assert.That(game.CameraX, Is.GreaterThanOrEqualTo(camera - 8));
    }

    [Test]
    public void EnemiesTargetTheNearestLivingHero()
    {
        var game = new Game(Stage1(), character: 0);
        game.JoinPlayer2(2);
        game.Hero.X = game.Progress + 40;
        game.Hero2.X = game.Progress + 180;
        var enemy = game.Add(ActorKind.Heninger, Moves.Heninger, 0x16, 12, game.Progress + 170, game.Hero.Z);
        enemy.SetState(FighterState.Idle, enemy.Moves.Idle);
        var start = enemy.X;
        for (var i = 0; i < 40; i++)
            game.Tick(default);
        Assert.That(System.Math.Abs(enemy.X - game.Hero2.X), Is.LessThan(System.Math.Abs(start - game.Hero2.X) + 1));
    }

    [Test]
    public void CampKeepsBothSleepingHeroesBesideTheFire()
    {
        var game = new Game(Stage1(), character: 0);
        game.JoinPlayer2(2);
        typeof(Game).GetProperty(nameof(Game.Complete))!.SetValue(game, true);
        game.StartCamp();
        Assert.That(game.IsCamp, Is.True);
        Assert.That(game.Hero2, Is.Not.Null);
        Assert.That(game.Hero.State, Is.EqualTo(FighterState.Sleeping));
        Assert.That(game.Hero2.State, Is.EqualTo(FighterState.Sleeping));
        Assert.That(System.Math.Abs(game.Hero.X - game.Hero2.X), Is.GreaterThan(20));
        var fire = game.Actors.First(a => a.Kind == ActorKind.Campfire);
        Assert.That(System.Math.Abs(game.Hero2.X - fire.X), Is.GreaterThan(16));
    }

    [Test]
    public void GameOverWaitsUntilBothPlayersAreOutOfContinues()
    {
        var game = new Game(Stage1(), character: 0);
        game.JoinPlayer2(2);
        game.Lives = 0;
        game.Player1.Lives = 0;
        game.Player2.Lives = 0;
        game.Hero.Health = 0;
        game.Hero.SetState(FighterState.Respawning);
        for (var i = 0; i < 100; i++)
            game.Tick(default);
        Assert.That(game.GameOver, Is.False);
        Assert.That(game.Hero2.Health, Is.GreaterThan(0));

        game.Hero2.Health = 0;
        game.Hero2.SetState(FighterState.Respawning);
        for (var i = 0; i < 100; i++)
            game.Tick(default);
        Assert.That(game.GameOver, Is.True);
    }

    [Test]
    public void Live3DBindsDistinctHeroModelsForIdoAndShani()
    {
        var catalog = Assets3DCatalog.CreateDefault();
        Assert.That(catalog.TryBind(ActorKind.Hero, 0x13, Game.HeroKeyFromPalette(0x13))?.Model, Is.EqualTo("characters/ido.glb"));
        Assert.That(catalog.TryBind(ActorKind.Hero, 0x15, Game.HeroKeyFromPalette(0x15))?.Model, Is.EqualTo("characters/shani.glb"));
        Assert.That(catalog.TryBind(ActorKind.Hero, 0x13, "ax")?.Weapon, Is.EqualTo("weapons/ido_sword.glb"));
        Assert.That(catalog.TryBind(ActorKind.Hero, 0x15, "gilius")?.Weapon, Is.EqualTo("weapons/gilius_axe.glb"));

        var game = new Game(Stage1(), character: 0);
        game.JoinPlayer2(2);
        Assert.That(game.Hero.Palette, Is.EqualTo(0x13));
        Assert.That(game.Hero2.Palette, Is.EqualTo(0x15));
        Assert.That(game.HeroKeyOf(game.Hero), Is.EqualTo("ax"));
        Assert.That(game.HeroKeyOf(game.Hero2), Is.EqualTo("gilius"));
    }

    [Test]
    public void ContinueInPreservesPlayer2()
    {
        var game = new Game(Stage1(), character: 0);
        game.JoinPlayer2(2);
        game.Player2.Potions = 3;
        var next = game.ContinueIn(new ArcadeData(ArcadeData.AssetDirectory, 1));
        Assert.That(next.Player2Joined, Is.True);
        Assert.That(next.Player2.Character.MagicKey, Is.EqualTo("gilius"));
        Assert.That(next.Player2.Potions, Is.EqualTo(3));
    }
}
