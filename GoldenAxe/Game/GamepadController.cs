using System;
using System.Collections.Generic;
using System.Diagnostics;
using Avalonia.Input;
using SDL;
using static SDL.SDL3;
using static SDL.SDL_GamepadButton;

namespace GoldenAxe;

internal sealed unsafe class GamepadController : IDisposable
{
    // Process the dismount modifier before jump if both arrive in the same sample.
    private static readonly (SDL_GamepadButton Button, Key Key)[] Player1Bindings =
    [
        (SDL_GAMEPAD_BUTTON_LEFT_SHOULDER, Key.LeftShift),
        (SDL_GAMEPAD_BUTTON_DPAD_LEFT, Key.Left), (SDL_GAMEPAD_BUTTON_DPAD_RIGHT, Key.Right),
        (SDL_GAMEPAD_BUTTON_DPAD_UP, Key.Up), (SDL_GAMEPAD_BUTTON_DPAD_DOWN, Key.Down),
        (SDL_GAMEPAD_BUTTON_WEST, Key.P), (SDL_GAMEPAD_BUTTON_NORTH, Key.O),
        (SDL_GAMEPAD_BUTTON_EAST, Key.I), (SDL_GAMEPAD_BUTTON_START, Key.Pause),
        (SDL_GAMEPAD_BUTTON_BACK, Key.Escape), (SDL_GAMEPAD_BUTTON_SOUTH, Key.Enter)
    ];

    private static readonly (SDL_GamepadButton Button, Key Key)[] Player2Bindings =
    [
        (SDL_GAMEPAD_BUTTON_LEFT_SHOULDER, Key.RightShift),
        (SDL_GAMEPAD_BUTTON_DPAD_LEFT, Key.A), (SDL_GAMEPAD_BUTTON_DPAD_RIGHT, Key.D),
        (SDL_GAMEPAD_BUTTON_DPAD_UP, Key.W), (SDL_GAMEPAD_BUTTON_DPAD_DOWN, Key.S),
        (SDL_GAMEPAD_BUTTON_WEST, Key.F), (SDL_GAMEPAD_BUTTON_NORTH, Key.G),
        (SDL_GAMEPAD_BUTTON_EAST, Key.H), (SDL_GAMEPAD_BUTTON_START, Key.D2),
        (SDL_GAMEPAD_BUTTON_BACK, Key.Escape), (SDL_GAMEPAD_BUTTON_SOUTH, Key.D2)
    ];

    private readonly Action<Key, bool> m_setKey;
    private readonly List<GamepadDevice> m_devices = [];
    private readonly uint[] m_sent = new uint[2];
    private long m_nextScan;
    public event Action<string> Connected;

    private GamepadController(Action<Key, bool> setKey) => m_setKey = setKey;

    public static GamepadController TryOpen(Action<Key, bool> setKey)
    {
        try
        {
            if (!SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_GAMEPAD))
            {
                Trace.WriteLine($"Gamepad input unavailable: {SDL_GetError()}");
                return null;
            }
            // Avalonia owns the window and event loop. Poll SDL on the same UI thread.
            SDL_SetJoystickEventsEnabled(false);
            SDL_SetGamepadEventsEnabled(false);
            return new GamepadController(setKey);
        }
        catch (DllNotFoundException e)
        {
            Trace.WriteLine(e.Message);
            return null;
        }
    }

    public void Poll(bool active)
    {
        SDL_UpdateGamepads();
        for (int i = m_devices.Count - 1; i >= 0; i--)
        {
            var device = m_devices[i];
            if (device.Connected) continue;
            device.Dispose();
            m_devices.RemoveAt(i);
            m_nextScan = 0;
        }
        if (Environment.TickCount64 >= m_nextScan)
        {
            m_nextScan = Environment.TickCount64 + 500;
            using var ids = SDL_GetJoysticks();
            foreach (var id in ids)
            {
                if (m_devices.Exists(device => device.Id == id)) continue;
                var device = GamepadDevice.Open(id);
                if (device == null) continue;
                m_devices.Add(device);
                Connected?.Invoke(device.Name);
            }
        }

        if (!active)
        {
            SendButtons(0, Player1Bindings, 0);
            SendButtons(1, Player2Bindings, 0);
            return;
        }

        // Gamepad 0 always drives Player 1. A second pad drives Player 2.
        // A lone pad stays on Player 1 so the keyboard can still join as Player 2.
        var pad0 = m_devices.Count > 0 ? m_devices[0] : null;
        var pad1 = m_devices.Count > 1 ? m_devices[1] : null;
        SendButtons(0, Player1Bindings, pad0 == null ? 0 : ReadButtons(pad0, Player1Bindings));
        SendButtons(1, Player2Bindings, pad1 == null ? 0 : ReadButtons(pad1, Player2Bindings));
        if (pad0 != null) pad0.Held = ReadButtons(pad0, Player1Bindings);
        if (pad1 != null) pad1.Held = ReadButtons(pad1, Player2Bindings);
    }

    private static uint ReadButtons(GamepadDevice device, (SDL_GamepadButton Button, Key Key)[] bindings)
    {
        const int deadZone = 12000;
        var (x, y) = device.Direction();
        uint held = 0;
        for (var i = 0; i < bindings.Length; i++)
        {
            var (button, key) = bindings[i];
            if (device.Pressed(button) || (key switch
            {
                Key.Left or Key.A => x < -deadZone,
                Key.Right or Key.D => x > deadZone,
                Key.Up or Key.W => y < -deadZone,
                Key.Down or Key.S => y > deadZone,
                _ => false
            }))
                held |= 1u << i;
        }
        return held;
    }

    private void SendButtons(int player, (SDL_GamepadButton Button, Key Key)[] bindings, uint held)
    {
        for (var i = 0; i < bindings.Length; i++)
        {
            uint bit = 1u << i;
            if (((held ^ m_sent[player]) & bit) != 0)
                m_setKey(bindings[i].Key, (held & bit) != 0);
        }
        m_sent[player] = held;
    }

    public void Dispose()
    {
        foreach (var device in m_devices) device.Dispose();
        SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_GAMEPAD);
    }
}
