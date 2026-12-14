using System;
using SDL;
using static SDL.SDL3;
using static SDL.SDL_GamepadAxis;
using static SDL.SDL_GamepadButton;

namespace GoldenAxe;

/// <summary>
/// Owns one SDL device. Unmapped USB controllers expose numbered buttons and a hat or axes.
/// </summary>
internal sealed unsafe class GamepadDevice : IDisposable
{
    private readonly SDL_Gamepad* m_pad;
    private readonly SDL_Joystick* m_stick;
    private readonly int m_buttons;
    private readonly bool m_hasHat, m_hasAxes;
    public SDL_JoystickID Id { get; }
    public string Name { get; }
    public bool Connected => SDL_JoystickConnected(m_stick);
    public uint Held { get; set; }

    private GamepadDevice(SDL_JoystickID id, SDL_Gamepad* pad, SDL_Joystick* stick)
    {
        Id = id;
        m_pad = pad;
        m_stick = stick;
        m_buttons = SDL_GetNumJoystickButtons(stick);
        m_hasHat = SDL_GetNumJoystickHats(stick) > 0;
        m_hasAxes = SDL_GetNumJoystickAxes(stick) >= 2;
        var name = SDL_GetJoystickName(stick);
        Name = string.IsNullOrWhiteSpace(name) ? "USB controller" : name;
    }

    public static GamepadDevice Open(SDL_JoystickID id)
    {
        if (SDL_IsGamepad(id))
        {
            var pad = SDL_OpenGamepad(id);
            if (pad != null)
                return new GamepadDevice(id, pad, SDL_GetGamepadJoystick(pad));
        }

        var stick = SDL_OpenJoystick(id);
        if (stick == null) return null;
        var device = new GamepadDevice(id, null, stick);
        if (device.m_buttons > 0 && (device.m_hasAxes || device.m_hasHat))
            return device;
        device.Dispose();
        return null;
    }

    public (int X, int Y) Direction()
    {
        if (m_pad != null)
            return (SDL_GetGamepadAxis(m_pad, SDL_GAMEPAD_AXIS_LEFTX), SDL_GetGamepadAxis(m_pad, SDL_GAMEPAD_AXIS_LEFTY));
        return m_hasAxes ? (SDL_GetJoystickAxis(m_stick, 0), SDL_GetJoystickAxis(m_stick, 1)) : default;
    }

    public bool Pressed(SDL_GamepadButton button)
    {
        if (m_pad != null) return SDL_GetGamepadButton(m_pad, button);
        int index = button switch
        {
            SDL_GAMEPAD_BUTTON_WEST => 0,
            SDL_GAMEPAD_BUTTON_EAST => 1,
            SDL_GAMEPAD_BUTTON_NORTH => 2,
            SDL_GAMEPAD_BUTTON_SOUTH => 3,
            SDL_GAMEPAD_BUTTON_LEFT_SHOULDER => 4,
            SDL_GAMEPAD_BUTTON_BACK => m_buttons >= 10 ? 8 : 6,
            SDL_GAMEPAD_BUTTON_START => m_buttons >= 10 ? 9 : 7,
            _ => -1
        };
        if (index >= 0) return index < m_buttons && SDL_GetJoystickButton(m_stick, index);
        if (!m_hasHat) return false;
        int hat = SDL_GetJoystickHat(m_stick, 0);
        return button switch
        {
            SDL_GAMEPAD_BUTTON_DPAD_LEFT => (hat & SDL_HAT_LEFT) != 0,
            SDL_GAMEPAD_BUTTON_DPAD_RIGHT => (hat & SDL_HAT_RIGHT) != 0,
            SDL_GAMEPAD_BUTTON_DPAD_UP => (hat & SDL_HAT_UP) != 0,
            SDL_GAMEPAD_BUTTON_DPAD_DOWN => (hat & SDL_HAT_DOWN) != 0,
            _ => false
        };
    }

    public void Dispose()
    {
        if (m_pad != null) SDL_CloseGamepad(m_pad);
        else SDL_CloseJoystick(m_stick);
    }
}
