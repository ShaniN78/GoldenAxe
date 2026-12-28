using System.Linq;
using NUnit.Framework;

namespace GoldenAxe.Tests;

public class HeroSelectModernTests
{
    private static ArcadeData Stage1() => new(ArcadeData.AssetDirectory, 0);

    [Test]
    public void CarouselDrawsFrontHeroLastOnTopOfBackHeroes()
    {
        var data = Stage1();
        var selection = HeroSelection.Load(data, 0, false);
        var screen = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, selection.Palette);
        var log = new HdDrawLog { Screen = "select", Catalog = HdPresenter.CreateDefault().Catalog };
        selection.Draw(screen, selection.Palette, log);

        Assert.That(log.Sprites, Has.Count.EqualTo(3));
        var figures = selection.CaptureCarousel();
        Assert.That(figures.Select(f => f.Depth), Is.EqualTo(figures.Select(f => f.Depth).OrderBy(d => d)));
        Assert.That(log.Sprites.Select(s => s.KeyOverride), Is.EqualTo(figures.Select(f => HdAssetKeys.Select(HeroDefinition.All[f.Hero].MagicKey))));
        Assert.That(log.Sprites[^1].Opacity, Is.EqualTo(255));
        Assert.That(log.Sprites[0].Opacity, Is.LessThan(log.Sprites[^1].Opacity));
        Assert.That(figures[^1].Hero, Is.EqualTo(selection.Hero));
    }

    [Test]
    public void Player2JoinShowsIndependentCarouselOnTheRightPalm()
    {
        var data = Stage1();
        var selection = HeroSelection.Load(data, 0, false);
        Assert.That(selection.Player2Joined, Is.False);
        selection.Tick(default, default, joinPlayer2: true);
        Assert.That(selection.Player2Joined, Is.True);
        Assert.That(selection.Hero2, Is.Not.EqualTo(selection.Hero));

        var before = selection.Hero2;
        selection.Tick(default, new GameInput(X: 1), false);
        Assert.That(selection.Hero2, Is.Not.EqualTo(before));
        Assert.That(selection.Hero, Is.Zero);

        var figures = selection.CaptureCarousel();
        Assert.That(figures.Count(f => f.Player == 1), Is.EqualTo(3));
        Assert.That(figures.Count(f => f.Player == 2), Is.EqualTo(3));
        Assert.That(figures.Where(f => f.Player == 1).Average(f => f.Left + f.Width / 2.0), Is.LessThan(140));
        Assert.That(figures.Where(f => f.Player == 2).Average(f => f.Left + f.Width / 2.0), Is.GreaterThan(180));

        selection.Tick(new GameInput(AdvanceDialogue: true));
        Assert.That(selection.Player1Locked, Is.True);
        Assert.That(selection.ChoosingDifficulty, Is.False);
        selection.Tick(default, new GameInput(AdvanceDialogue: true, Attack: true), false);
        Assert.That(selection.Player2Locked, Is.True);
        Assert.That(selection.ChoosingDifficulty, Is.True);
        Assert.That(selection.Hero, Is.Not.EqualTo(selection.Hero2));
    }

    [Test]
    public void HeroSelectThenDifficultyThenStartAndBackReturnsToHeroes()
    {
        var selection = HeroSelection.Load(Stage1(), 1, false);
        Assert.That(selection.ChoosingDifficulty, Is.False);
        selection.Tick(new GameInput(X: -1));
        var hero = selection.Hero;
        selection.Tick(new GameInput(AdvanceDialogue: true));
        Assert.That(selection.ChoosingDifficulty, Is.True);
        Assert.That(selection.Tick(default), Is.False);

        selection.Tick(new GameInput(Z: 1));
        Assert.That(selection.Difficulty, Is.EqualTo(Difficulty.Hard));
        Assert.That(selection.TryBack(), Is.True);
        Assert.That(selection.ChoosingDifficulty, Is.False);
        Assert.That(selection.Player1Locked, Is.False);
        Assert.That(selection.Hero, Is.EqualTo(hero));

        selection.Tick(new GameInput(AdvanceDialogue: true));
        Assert.That(selection.ChoosingDifficulty, Is.True);
        selection.Tick(new GameInput(AdvanceDialogue: true));
        var finished = false;
        for (var i = 0; i < 80 && !finished; i++)
            finished = selection.Tick(default);
        Assert.That(finished, Is.True);
        Assert.That(selection.Hero, Is.EqualTo(hero));
        Assert.That(selection.Difficulty, Is.EqualTo(Difficulty.Hard));
    }
}
