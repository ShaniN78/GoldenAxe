using Avalonia.Input;
using NUnit.Framework;

namespace GoldenAxe.Tests;

public class KeyboardControllerTests
{
    [Test]
    public void GivenAlternativeActionKeysCheckTapsAndHeldAttack()
    {
        var keyboard = new KeyboardController();
        keyboard.SetKey(Key.A, true);
        keyboard.SetKey(Key.A, false);
        keyboard.SetKey(Key.D, true);
        keyboard.SetKey(Key.D, false);
        keyboard.SetKey(Key.S, true);
        Assert.That(keyboard.Read(), Is.EqualTo(new GameInput(Attack: true, Jump: true, Magic: true, AdvanceDialogue: true)));
        Assert.That(keyboard.Read(), Is.EqualTo(new GameInput(Attack: true)));

        keyboard.SetKey(Key.LeftCtrl, true);
        keyboard.SetKey(Key.S, false);
        keyboard.Read();
        Assert.That(keyboard.Read().Attack, Is.True);
        keyboard.SetKey(Key.LeftCtrl, false);
        keyboard.SetKey(Key.LeftShift, true);
        keyboard.SetKey(Key.D, true);
        Assert.That(keyboard.Read(), Is.EqualTo(new GameInput(Dismount: true)));
    }

    [Test]
    public void Player1UsesPorIAndNumpadWithoutPausingOnP()
    {
        var keyboard = new KeyboardController();
        keyboard.SetKey(Key.P, true);
        keyboard.SetKey(Key.P, false);
        Assert.That(keyboard.TakePausePress(), Is.False);
        Assert.That(keyboard.Read(), Is.EqualTo(new GameInput(Attack: true, AdvanceDialogue: true)));

        keyboard.SetKey(Key.O, true);
        keyboard.SetKey(Key.O, false);
        keyboard.SetKey(Key.I, true);
        keyboard.SetKey(Key.I, false);
        Assert.That(keyboard.Read(), Is.EqualTo(new GameInput(Jump: true, Magic: true)));

        keyboard.SetKey(Key.NumPad1, true);
        keyboard.SetKey(Key.NumPad2, true);
        keyboard.SetKey(Key.NumPad3, true);
        Assert.That(keyboard.Read(), Is.EqualTo(new GameInput(Attack: true, Jump: true, Magic: true, AdvanceDialogue: true)));

        keyboard.SetKey(Key.Escape, true);
        Assert.That(keyboard.TakePausePress(), Is.True);
    }

    [Test]
    public void Player2UsesWasdAndFghOnceJoined()
    {
        var keyboard = new KeyboardController { Player2Active = true };
        keyboard.SetKey(Key.D, true);
        keyboard.SetKey(Key.W, true);
        keyboard.SetKey(Key.F, true);
        keyboard.SetKey(Key.G, true);
        keyboard.SetKey(Key.H, true);
        var input = keyboard.ReadCoop();
        Assert.That(input.Player1.Attack, Is.False);
        Assert.That(input.Player2, Is.EqualTo(new GameInput(X: 1, Z: -1, Attack: true, Jump: true, Magic: true, AdvanceDialogue: true)));
        keyboard.SetKey(Key.D2, true);
        Assert.That(keyboard.ReadCoop().JoinPlayer2, Is.True);
    }
}
