using NUnit.Framework;
using SDL;
using Avalonia.Input;
using System.Reflection;
using static SDL.SDL3;
using static SDL.SDL_GamepadButton;

namespace GoldenAxe.Tests;

[NonParallelizable]
public class GamepadControllerTests
{
    [Test]
    public void GamepadCanChooseAHeroAndSharesHeldActionsWithTheKeyboard()
    {
        using var campaign = new Campaign(sound: false);
        T Field<T>(string name) => (T)typeof(Campaign).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(campaign);
        void Tap(Key key)
        {
            campaign.SetGamepadKey(key, true);
            campaign.SetGamepadKey(key, false);
        }
        for (var i = 0; i <= Campaign.IntroDurationTicks / 6; i++)
            campaign.Update(0.1);
        Tap(Key.LeftCtrl);
        var selection = Field<HeroSelection>("m_selection");
        Assert.That(selection, Is.Not.Null);
        var initialHero = selection.Hero;
        campaign.SetGamepadKey(Key.Right, true);
        campaign.Update(1.0 / 60);
        campaign.SetGamepadKey(Key.Right, false);
        Assert.That(selection.Hero, Is.Not.EqualTo(initialHero));
        Tap(Key.Escape);
        Assert.That(Field<HeroSelection>("m_selection"), Is.Null);

        // Reopen and confirm the saved hero, leaving the user's preference intact.
        Tap(Key.LeftCtrl);
        campaign.Update(1.0 / 60);
        Tap(Key.LeftCtrl);
        campaign.Update(1.0 / 60);
        campaign.SetGamepadKey(Key.Up, true);
        campaign.Update(1.0 / 60);
        campaign.SetGamepadKey(Key.Up, false);
        Tap(Key.LeftCtrl);
        for (var i = 0; i < 12; i++)
            campaign.Update(0.1);
        Assert.That(Field<HeroSelection>("m_selection"), Is.Null);
        Assert.That(Field<double?>("m_titleSeconds"), Is.Null);
        Assert.That(Field<Game>("m_game").Difficulty, Is.EqualTo(Difficulty.Easy));
        Assert.That(Field<Game>("m_game").Hero.Health, Is.EqualTo(48));
        Tap(Key.Pause);
        campaign.Update(1.0 / 60);
        Assert.That(Field<PauseScreen>("m_pause").Paused, Is.True);
        Tap(Key.Pause);
        campaign.Update(1.0 / 60);
        Assert.That(Field<PauseScreen>("m_pause").Paused, Is.False);

        var input = Field<KeyboardController>("m_keyboard");
        campaign.SetKey(Key.Left, true);
        campaign.SetGamepadKey(Key.Left, true);
        campaign.SetKey(Key.Left, false);
        Assert.That(input.Read().X, Is.EqualTo(-1));
        campaign.SetKey(Key.Left, true);
        campaign.SetGamepadKey(Key.Left, false);
        Assert.That(input.Read().X, Is.EqualTo(-1));
        campaign.ClearInput();
        Assert.That(input.Read().X, Is.Zero);
    }

    [Test]
    public unsafe void VirtualPadMovesAttacksJumpsCastsAndReleasesOnDisconnect()
    {
        var controls = new KeyboardController();
        using var reader = GamepadController.TryOpen(controls.SetKey);
        Assert.That(reader, Is.Not.Null, SDL_GetError());
        if (SDL_HasGamepad())
            Assert.Ignore("A physical controller could interfere with the virtual input test.");

        var desc = new SDL_VirtualJoystickDesc
        {
            version = (uint)sizeof(SDL_VirtualJoystickDesc),
            type = (ushort)SDL_JoystickType.SDL_JOYSTICK_TYPE_GAMEPAD,
            naxes = 2,
            nbuttons = 15
        };
        var id = SDL_AttachVirtualJoystick(&desc);
        Assert.That((uint)id, Is.Not.Zero, SDL_GetError());
        try
        {
            reader.Poll(true);
            var stick = SDL_GetJoystickFromID(id);
            Assert.That((nint)stick, Is.Not.EqualTo((nint)0), SDL_GetError());
            void Button(SDL_GamepadButton button, bool down) =>
                Assert.That((bool)SDL_SetJoystickVirtualButton(stick, (int)button, down), Is.True);
            GameInput Read()
            {
                reader.Poll(true);
                return controls.Read();
            }

            Button(SDL_GAMEPAD_BUTTON_WEST, true);
            Assert.That(Read(), Is.EqualTo(new GameInput(Attack: true, AdvanceDialogue: true)));
            Assert.That(Read(), Is.EqualTo(new GameInput(Attack: true)));
            Button(SDL_GAMEPAD_BUTTON_WEST, false);
            Button(SDL_GAMEPAD_BUTTON_NORTH, true);
            Assert.That(Read(), Is.EqualTo(new GameInput(Jump: true)));
            Button(SDL_GAMEPAD_BUTTON_EAST, true);
            Assert.That(Read(), Is.EqualTo(new GameInput(Magic: true)));
            Assert.That(Read(), Is.EqualTo(default(GameInput)));

            Button(SDL_GAMEPAD_BUTTON_NORTH, false);
            Read();
            Button(SDL_GAMEPAD_BUTTON_LEFT_SHOULDER, true);
            Button(SDL_GAMEPAD_BUTTON_NORTH, true);
            Assert.That(Read(), Is.EqualTo(new GameInput(Dismount: true)));
            Button(SDL_GAMEPAD_BUTTON_DPAD_UP, true);
            SDL_SetJoystickVirtualAxis(stick, 0, 2000);
            Assert.That(Read(), Is.EqualTo(new GameInput(Z: -1)));
            SDL_SetJoystickVirtualAxis(stick, 0, 24000);
            Assert.That(Read(), Is.EqualTo(new GameInput(X: 1, Z: -1)));
            Button(SDL_GAMEPAD_BUTTON_START, true);
            Read();
            Assert.That(controls.TakePausePress(), Is.True);
        }
        finally
        {
            SDL_DetachVirtualJoystick(id);
        }
        reader.Poll(true);
        Assert.That(controls.Read(), Is.EqualTo(default(GameInput)));
    }

    [Test]
    public unsafe void UnmappedStickCanTakeOverFromAHeldPad()
    {
        var controls = new KeyboardController();
        using var reader = GamepadController.TryOpen(controls.SetKey);
        var names = new System.Collections.Generic.List<string>();
        reader.Connected += names.Add;
        var desc = new SDL_VirtualJoystickDesc
        {
            version = (uint)sizeof(SDL_VirtualJoystickDesc),
            type = (ushort)SDL_JoystickType.SDL_JOYSTICK_TYPE_GAMEPAD,
            naxes = 2, nbuttons = 15
        };
        var padId = SDL_AttachVirtualJoystick(&desc);
        desc.type = (ushort)SDL_JoystickType.SDL_JOYSTICK_TYPE_UNKNOWN;
        desc.nbuttons = 8;
        desc.nhats = 1;
        var rawId = SDL_AttachVirtualJoystick(&desc);
        try
        {
            Assert.That((bool)SDL_IsGamepad(rawId), Is.False);
            reader.Poll(true);
            Assert.That(names.Count, Is.GreaterThanOrEqualTo(2));
            var pad = SDL_GetJoystickFromID(padId);
            var raw = SDL_GetJoystickFromID(rawId);
            SDL_SetJoystickVirtualAxis(pad, 0, 24000);
            reader.Poll(true);
            Assert.That(controls.Read().X, Is.EqualTo(1));
            controls.Player2Active = true;
            SDL_SetJoystickVirtualHat(raw, 0, (byte)SDL_HAT_LEFT);
            SDL_SetJoystickVirtualButton(raw, 0, true);
            reader.Poll(true);
            var coop = controls.ReadCoop();
            Assert.That(coop.Player1.X, Is.EqualTo(1));
            Assert.That(coop.Player2, Is.EqualTo(new GameInput(X: -1, Attack: true, AdvanceDialogue: true)));
            reader.Poll(true);
            Assert.That(controls.ReadCoop().Player2.X, Is.EqualTo(-1));
            SDL_SetJoystickVirtualButton(pad, (int)SDL_GAMEPAD_BUTTON_NORTH, true);
            reader.Poll(true);
            Assert.That(controls.Read(), Is.EqualTo(new GameInput(X: 1, Jump: true)));
        }
        finally
        {
            SDL_DetachVirtualJoystick(rawId);
            SDL_DetachVirtualJoystick(padId);
        }
    }

    [TestCase(SDL_GAMEPAD_BUTTON_SOUTH)]
    [TestCase(SDL_GAMEPAD_BUTTON_NORTH)]
    [TestCase(SDL_GAMEPAD_BUTTON_EAST)]
    [TestCase(SDL_GAMEPAD_BUTTON_WEST)]
    public unsafe void FaceButtonStartsHeroSelection(SDL_GamepadButton button)
    {
        using var campaign = new Campaign(sound: false);
        using var reader = GamepadController.TryOpen(campaign.SetGamepadKey);
        for (var i = 0; i <= Campaign.IntroDurationTicks / 6; i++)
            campaign.Update(0.1);
        var desc = new SDL_VirtualJoystickDesc
        {
            version = (uint)sizeof(SDL_VirtualJoystickDesc),
            type = (ushort)SDL_JoystickType.SDL_JOYSTICK_TYPE_GAMEPAD,
            naxes = 2, nbuttons = 15
        };
        var id = SDL_AttachVirtualJoystick(&desc);
        try
        {
            reader.Poll(true);
            SDL_SetJoystickVirtualButton(SDL_GetJoystickFromID(id), (int)button, true);
            reader.Poll(true);
            var selection = typeof(Campaign).GetField("m_selection", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(selection!.GetValue(campaign), Is.Not.Null);
        }
        finally
        {
            SDL_DetachVirtualJoystick(id);
        }
    }
}
