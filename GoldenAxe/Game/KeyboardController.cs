// Code authored by Dean Edis (DeanTheCoder).
// Anyone is free to copy, modify, use, compile, or distribute this software,
// either in source code form or as a compiled binary, for any purpose.
//
// If you modify the code, please retain this copyright header,
// and consider contributing back to the repository or letting us know
// about your modifications. Your contributions are valued!
//
// THE SOFTWARE IS PROVIDED AS IS, WITHOUT WARRANTY OF ANY KIND.
using System;
using System.Collections.Generic;
using Avalonia.Input;

namespace GoldenAxe;

/// <summary>
/// Converts held keys and fresh button presses into game input for both local players.
/// </summary>
/// <remarks>
/// UI events and simulation ticks share a lock; short taps survive between ticks.
/// Player 1 uses arrows plus P/O/I and Numpad 1/2/3. Player 2 uses WASD plus F/G/H.
/// Legacy Ctrl/Space/Tab stay on Player 1. S/D/A stay on Player 1 until Player 2 joins.
/// </remarks>
internal sealed class KeyboardController
{
    private readonly object m_lock = new();
    private readonly HashSet<Key> m_held = [];
    private bool m_attack, m_jump, m_magic, m_dismount;
    private bool m_attack2, m_jump2, m_magic2, m_dismount2;
    private bool m_pausePressed, m_join2, m_continue1, m_continue2;
    private Key m_lastDirection, m_lastDirection2;
    private Key m_runDirection, m_runDirection2;
    private long m_lastDirectionTime, m_lastDirectionTime2;
    public bool Player2Active { get; set; }

    public void SetKey(Key key, bool down)
    {
        lock (m_lock)
        {
            if (!down)
            {
                m_held.Remove(key);
                if (key == m_runDirection)
                    m_runDirection = Key.None;
                if (key == m_runDirection2)
                    m_runDirection2 = Key.None;
                return;
            }
            if (!m_held.Add(key))
                return;
            switch (key)
            {
                case Key.P:
                case Key.NumPad1:
                case Key.LeftCtrl:
                case Key.RightCtrl:
                    m_attack = true;
                    break;
                case Key.S when !Player2Active:
                    m_attack = true;
                    break;
                case Key.O:
                case Key.NumPad2:
                case Key.Space:
                    if (m_held.Contains(Key.LeftShift))
                        m_dismount = true;
                    else
                        m_jump = true;
                    break;
                case Key.D when !Player2Active:
                    if (m_held.Contains(Key.LeftShift) || m_held.Contains(Key.RightShift))
                        m_dismount = true;
                    else
                        m_jump = true;
                    break;
                case Key.I:
                case Key.NumPad3:
                case Key.Tab:
                    m_magic = true;
                    break;
                case Key.A when !Player2Active:
                    m_magic = true;
                    break;
                case Key.F:
                    m_attack2 = true;
                    break;
                case Key.G:
                    if (m_held.Contains(Key.RightShift) || m_held.Contains(Key.LeftShift))
                        m_dismount2 = true;
                    else
                        m_jump2 = true;
                    break;
                case Key.H:
                    m_magic2 = true;
                    break;
                case Key.Escape:
                case Key.Pause:
                    m_pausePressed = !m_pausePressed;
                    break;
                case Key.D2:
                case Key.RightShift:
                    m_join2 = true;
                    m_continue2 = true;
                    break;
                case Key.Enter:
                case Key.D1:
                    m_continue1 = true;
                    break;
                case Key.Left:
                case Key.Right:
                    TrackRun(key, ref m_lastDirection, ref m_runDirection, ref m_lastDirectionTime);
                    break;
                case Key.A:
                case Key.D:
                    if (Player2Active)
                        TrackRun(key, ref m_lastDirection2, ref m_runDirection2, ref m_lastDirectionTime2);
                    break;
            }
        }
    }

    private static void TrackRun(Key key, ref Key last, ref Key run, ref long lastTime)
    {
        var now = Environment.TickCount64;
        run = last == key && now - lastTime < 250 ? key : Key.None;
        last = key;
        lastTime = now;
    }

    public bool TakePausePress()
    {
        lock (m_lock)
        {
            var pressed = m_pausePressed;
            m_pausePressed = false;
            return pressed;
        }
    }

    public GameInput Read() => ReadCoop().Player1;

    public CoopInput ReadCoop()
    {
        lock (m_lock)
        {
            var x = (m_held.Contains(Key.Right) ? 1 : 0) - (m_held.Contains(Key.Left) ? 1 : 0);
            var z = (m_held.Contains(Key.Down) ? 1 : 0) - (m_held.Contains(Key.Up) ? 1 : 0);
            var attack = m_attack || m_held.Contains(Key.P) || m_held.Contains(Key.NumPad1) ||
                m_held.Contains(Key.LeftCtrl) || m_held.Contains(Key.RightCtrl) ||
                (!Player2Active && m_held.Contains(Key.S));
            var run = x != 0 && m_runDirection == (x < 0 ? Key.Left : Key.Right);
            var player1 = new GameInput(x, z, attack, m_jump, m_magic, run, m_dismount, AdvanceDialogue: m_attack);

            GameInput player2 = default;
            if (Player2Active || m_attack2 || m_jump2 || m_magic2 || m_join2 ||
                m_held.Contains(Key.W) || m_held.Contains(Key.A) || m_held.Contains(Key.S) || m_held.Contains(Key.D) ||
                m_held.Contains(Key.F) || m_held.Contains(Key.G) || m_held.Contains(Key.H))
            {
                var x2 = (m_held.Contains(Key.D) ? 1 : 0) - (m_held.Contains(Key.A) ? 1 : 0);
                var z2 = (m_held.Contains(Key.S) ? 1 : 0) - (m_held.Contains(Key.W) ? 1 : 0);
                var attack2 = m_attack2 || m_held.Contains(Key.F);
                var run2 = x2 != 0 && m_runDirection2 == (x2 < 0 ? Key.A : Key.D);
                player2 = new GameInput(x2, z2, attack2, m_jump2, m_magic2, run2, m_dismount2, AdvanceDialogue: m_attack2);
            }

            var input = new CoopInput(player1, player2, m_join2, m_continue1, m_continue2);
            m_attack = m_jump = m_magic = m_dismount = false;
            m_attack2 = m_jump2 = m_magic2 = m_dismount2 = false;
            m_join2 = m_continue1 = m_continue2 = false;
            return input;
        }
    }

    public void Clear()
    {
        lock (m_lock)
        {
            m_held.Clear();
            m_pausePressed = m_join2 = m_continue1 = m_continue2 = false;
            m_attack = m_jump = m_magic = m_dismount = false;
            m_attack2 = m_jump2 = m_magic2 = m_dismount2 = false;
            m_lastDirection = m_runDirection = m_lastDirection2 = m_runDirection2 = Key.None;
            m_lastDirectionTime = m_lastDirectionTime2 = 0;
        }
    }
}
