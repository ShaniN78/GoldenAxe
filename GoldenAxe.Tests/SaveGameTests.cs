using System;
using System.IO;
using System.Reflection;
using Avalonia.Input;
using NUnit.Framework;

namespace GoldenAxe.Tests;

public class SaveGameTests
{
    private string m_folder;
    private string m_file;
    private SaveGameStore m_store;
    private Campaign m_campaign;

    [SetUp]
    public void SetUp()
    {
        m_folder = Path.Combine(Path.GetTempPath(), "GoldenAxeTests-" + Guid.NewGuid().ToString("N"));
        m_file = Path.Combine(m_folder, "save.json");
        m_store = new SaveGameStore(m_file);
        m_campaign = new Campaign(sound: false, m_store);
    }

    [TearDown]
    public void TearDown()
    {
        m_campaign.Dispose();
        if (Directory.Exists(m_folder))
            Directory.Delete(m_folder, recursive: true);
    }

    private static FieldInfo Info(string name) => typeof(Campaign).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;
    private T Field<T>(string name) => (T)Info(name).GetValue(m_campaign);
    private Game Game => Field<Game>("m_game");

    private void Call(string name, params object[] arguments) =>
        typeof(Campaign).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(m_campaign, arguments);

    private static void SetProperty(Game game, string name, object value) => typeof(Game).GetProperty(name)!.SetValue(game, value);

    private void Tap(Key key)
    {
        m_campaign.SetKey(key, true);
        m_campaign.SetKey(key, false);
    }

    private void Play(AreaCheckpoint checkpoint)
    {
        m_store.Save(checkpoint);
        Tap(Key.F9);
        Assert.That(Game.CreateCheckpoint(), Is.EqualTo(checkpoint));
        File.Delete(m_file);
    }

    private void ShowStoryMap()
    {
        var map = IArcadeMap.Load(Field<ArcadeData>("m_data"));
        Assert.That(map, Is.Not.Null);
        Info("m_map").SetValue(m_campaign, map);
    }

    private void AssertPlaying(AreaCheckpoint checkpoint)
    {
        Assert.Multiple(() =>
        {
            Assert.That(Game.CreateCheckpoint(), Is.EqualTo(checkpoint));
            Assert.That(Field<int>("m_introTicks"), Is.Zero);
            Assert.That(Field<double?>("m_titleSeconds"), Is.Null);
            Assert.That(Field<HeroSelection>("m_selection"), Is.Null);
            Assert.That(Field<IArcadeMap>("m_map"), Is.Null);
            Assert.That(Field<CodedController>("m_controller"), Is.Null);
            Assert.That(Field<PauseScreen>("m_pause").Paused, Is.False);
        });
        var tick = Game.TickCount;
        m_campaign.Update(0.1);
        Assert.That(Game.TickCount, Is.GreaterThan(tick));
    }

    [Test]
    public void EveryAreaAndHeroCanBeSavedAndLoaded([Range(0, 4)] int area, [Range(0, 2)] int hero)
    {
        var checkpoint = new AreaCheckpoint(area, hero, 23, 1, 3);
        Play(checkpoint);
        Tap(Key.F5);
        Assert.That(new SaveGameStore(m_file).Load(), Is.EqualTo(checkpoint));

        Tap(Key.F9);
        AssertPlaying(checkpoint);
        Assert.That(Game.Opening != null, Is.EqualTo(area == 0));
    }

    [Test]
    public void SavingKeepsTheStartOfTheAreaNotTheCurrentState()
    {
        var checkpoint = new AreaCheckpoint(2, 1, 30, 2, 4);
        Play(checkpoint);
        Game.Hero.Health = 5;
        SetProperty(Game, "Lives", 0);
        SetProperty(Game, "Potions", 0);
        Tap(Key.F5);
        Assert.That(m_store.Load(), Is.EqualTo(checkpoint));
    }

    [Test]
    public void SavingInCampKeepsTheAreaJustFinished()
    {
        var checkpoint = new AreaCheckpoint(1, 0, 30, 2, 2);
        Play(checkpoint);
        SetProperty(Game, "Complete", true);
        Game.StartCamp();
        Assert.That(Game.IsCamp, Is.True);
        Tap(Key.F5);
        Assert.That(m_store.Load(), Is.EqualTo(checkpoint));
    }

    [Test]
    public void EnteringTheNextAreaMovesTheCheckpoint()
    {
        Play(new AreaCheckpoint(1, 0, 30, 2, 2));
        Game.Hero.Health = 11;
        Call("FinishMap");
        Tap(Key.F5);
        Assert.That(m_store.Load(), Is.EqualTo(new AreaCheckpoint(2, 0, 11, 2, 2)));
    }

    [TestCase("intro")]
    [TestCase("title")]
    [TestCase("selection")]
    [TestCase("demo selection")]
    [TestCase("demo")]
    [TestCase("map")]
    [TestCase("complete")]
    [TestCase("game over")]
    public void ScreensOutsidePlayCannotSaveButCanLoad(string screen)
    {
        if (screen is not "intro")
            Info("m_introTicks").SetValue(m_campaign, 0);
        switch (screen)
        {
            case "selection":
            case "demo selection":
                Call("StartSelection", screen == "demo selection");
                break;
            case "demo":
                Call("StartSelection", true);
                Info("m_selection").SetValue(m_campaign, null);
                break;
            case "map":
            case "complete":
            case "game over":
                Play(new AreaCheckpoint(0, 0, 30, 2, 2));
                if (screen == "map")
                    ShowStoryMap();
                else
                    SetProperty(Game, screen == "complete" ? "Complete" : "GameOver", true);
                break;
        }

        // Neither key may disturb the screen when there is nothing to save or load.
        var before = (Game, Field<double?>("m_titleSeconds"), Field<HeroSelection>("m_selection"),
            Field<IArcadeMap>("m_map"), Field<CodedController>("m_controller"), Field<int>("m_introTicks"));
        Tap(Key.F5);
        Tap(Key.F9);
        Assert.That(File.Exists(m_file), Is.False);
        Assert.That((Game, Field<double?>("m_titleSeconds"), Field<HeroSelection>("m_selection"),
            Field<IArcadeMap>("m_map"), Field<CodedController>("m_controller"), Field<int>("m_introTicks")), Is.EqualTo(before));

        var checkpoint = new AreaCheckpoint(3, 1, 30, 1, 5);
        m_store.Save(checkpoint);
        Tap(Key.F9);
        AssertPlaying(checkpoint);
    }

    [TestCase(0, 2)]
    [TestCase(1, 2)]
    [TestCase(1, 0)]
    public void LoadingWithoutHealthResolvesTheLostLife(int area, int lives)
    {
        Play(new AreaCheckpoint(area, 0, 0, lives, 2));
        Assert.That(Game.Hero.State, Is.EqualTo(FighterState.Respawning));
        for (var tick = 0; tick < 91; tick++)
            Game.Tick(default);

        Assert.That(Game.GameOver, Is.EqualTo(lives == 0));
        Assert.That(Game.Lives, Is.EqualTo(Math.Max(0, lives - 1)));
        if (lives > 0)
            Assert.That(Game.Hero.Health, Is.EqualTo(GoldenAxe.Game.MaxHeroHealth));
    }

    [Test]
    public void FailedSaveClearsPreviousConfirmation()
    {
        Play(new AreaCheckpoint(1, 0, 30, 2, 2));
        Tap(Key.F5);
        Assert.That(Field<double>("m_savedSeconds"), Is.Positive);
        File.Delete(m_file);
        Directory.CreateDirectory(m_file);
        Tap(Key.F5);
        Assert.That(Field<double>("m_savedSeconds"), Is.Zero);
    }

    [Test]
    public void PausedGameCanSaveAndLoadingUnpauses()
    {
        var checkpoint = new AreaCheckpoint(2, 2, 30, 2, 2);
        Play(checkpoint);
        Tap(Key.Pause);
        m_campaign.Update(0.1);
        Tap(Key.F5);
        Assert.That(Field<PauseScreen>("m_pause").Paused, Is.True);
        Assert.That(m_store.Load(), Is.EqualTo(checkpoint));
        Assert.That(Field<double>("m_savedSeconds"), Is.Positive);
        m_campaign.Update(1.6);
        Assert.That(Field<double>("m_savedSeconds"), Is.Zero);
        Tap(Key.F9);
        AssertPlaying(checkpoint);
    }

    [Test]
    public void HoldingLoadRestartsOnlyOnce()
    {
        m_store.Save(new AreaCheckpoint(2, 2, 30, 2, 2));
        m_campaign.SetKey(Key.F9, true);
        var game = Game;
        m_campaign.SetKey(Key.F9, true);
        Assert.That(Game, Is.SameAs(game));
    }

    [TestCase(0, 48)]
    [TestCase(1, 36)]
    [TestCase(2, 36)]
    public void SaveAndResumePreserveDifficultyAndHealth(int difficulty, int health)
    {
        var checkpoint = new AreaCheckpoint(1, 0, health, 2, 1, (Difficulty)difficulty);
        Play(checkpoint);
        Assert.That(Game.Difficulty, Is.EqualTo((Difficulty)difficulty));
        Assert.That(Game.HeroHealthLimit, Is.EqualTo(health));
        Assert.That(Game.ContinueIn(new ArcadeData(ArcadeData.AssetDirectory, 2)).Difficulty,
            Is.EqualTo((Difficulty)difficulty));
    }

    [TestCase(49)]
    [TestCase(64)]
    public void EarlierSavesKeepTheCheckpointAtTheNewHealthLimit(int health)
    {
        Directory.CreateDirectory(m_folder);
        File.WriteAllText(m_file, $"{{\"Version\":1,\"Area\":1,\"Hero\":0,\"Health\":{health},\"Lives\":2,\"Potions\":1}}");
        Assert.That(m_store.Load(), Is.EqualTo(new AreaCheckpoint(1, 0, GoldenAxe.Game.MaxHeroHealth, 2, 1)));
    }

    [TestCase("")]
    [TestCase("null")]
    [TestCase("not json")]
    [TestCase("{\"Version\":1,\"Area\":1}")]
    [TestCase("{\"Version\":2,\"Area\":1,\"Hero\":0,\"Health\":40,\"Lives\":2,\"Potions\":1}")]
    [TestCase("{\"Version\":1,\"Area\":5,\"Hero\":0,\"Health\":40,\"Lives\":2,\"Potions\":1}")]
    [TestCase("{\"Version\":1,\"Area\":1,\"Hero\":3,\"Health\":40,\"Lives\":2,\"Potions\":1}")]
    [TestCase("{\"Version\":1,\"Area\":1,\"Hero\":0,\"Health\":65,\"Lives\":2,\"Potions\":1}")]
    [TestCase("{\"Version\":1,\"Area\":1,\"Hero\":0,\"Health\":40,\"Lives\":3,\"Potions\":1}")]
    [TestCase("{\"Version\":1,\"Area\":1,\"Hero\":0,\"Health\":40,\"Lives\":2,\"Potions\":99}")]
    [TestCase("{\"Version\":1,\"Area\":99999999999,\"Hero\":0,\"Health\":40,\"Lives\":2,\"Potions\":1}")]
    public void UnusableSaveIsIgnored(string json)
    {
        Directory.CreateDirectory(m_folder);
        File.WriteAllText(m_file, json);
        var game = Game;
        Tap(Key.F9);
        Assert.That(Game, Is.SameAs(game));
    }
}
