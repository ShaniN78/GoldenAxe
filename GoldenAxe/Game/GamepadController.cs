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
    private static readonly (SDL_GamepadButton Button, Key Key)[] Bindings =
    [
        (SDL_GAMEPAD_BUTTON_LEFT_SHOULDER, Key.LeftShift),
        (SDL_GAMEPAD_BUTTON_DPAD_LEFT, Key.Left), (SDL_GAMEPAD_BUTTON_DPAD_RIGHT, Key.Right),
        (SDL_GAMEPAD_BUTTON_DPAD_UP, Key.Up), (SDL_GAMEPAD_BUTTON_DPAD_DOWN, Key.Down),
        (SDL_GAMEPAD_BUTTON_WEST, Key.LeftCtrl), (SDL_GAMEPAD_BUTTON_NORTH, Key.Space),
        (SDL_GAMEPAD_BUTTON_EAST, Key.Tab), (SDL_GAMEPAD_BUTTON_START, Key.P),
        (SDL_GAMEPAD_BUTTON_BACK, Key.Escape), (SDL_GAMEPAD_BUTTON_SOUTH, Key.Enter)
    ];

    private readonly Action<Key, bool> m_setKey;
    private readonly List<GamepadDevice> m_devices = [];
    private GamepadDevice m_current;
    private uint m_sent;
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
        var previous = m_current;
        for (int i = m_devices.Count - 1; i >= 0; i--)
        {
            var device = m_devices[i];
            if (device.Connected) continue;
            if (device == m_current) m_current = null;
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

        // A held direction on an idle controller must not steal control back.
        foreach (var device in m_devices)
        {
            uint held = ReadButtons(device);
            if (active && (held & ~device.Held) != 0)
                m_current = device;
            device.Held = held;
        }
        if (!active) m_current = null;
        if (previous != m_current) SendButtons(0);
        SendButtons(m_current?.Held ?? 0);
    }

    private static uint ReadButtons(GamepadDevice device)
    {
        const int deadZone = 12000;
        var (x, y) = device.Direction();
        uint held = 0;
        for (var i = 0; i < Bindings.Length; i++)
        {
            var (button, key) = Bindings[i];
            if (device.Pressed(button) || (key switch
            {
                Key.Left => x < -deadZone,
                Key.Right => x > deadZone,
                Key.Up => y < -deadZone,
                Key.Down => y > deadZone,
                _ => false
            }))
                held |= 1u << i;
        }
        return held;
    }

    private void SendButtons(uint held)
    {
        for (var i = 0; i < Bindings.Length; i++)
        {
            uint bit = 1u << i;
            if (((held ^ m_sent) & bit) != 0)
                m_setKey(Bindings[i].Key, (held & bit) != 0);
        }
        m_sent = held;
    }

    public void Dispose()
    {
        foreach (var device in m_devices) device.Dispose();
        SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_GAMEPAD);
    }
}
