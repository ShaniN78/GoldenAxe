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
using System.IO;
using System.Threading;
using Raylib_cs;

namespace GoldenAxe;

/// <summary>
/// Streams one arcade music track and mixes short, independently triggered effects.
/// </summary>
internal sealed class ArcadeAudio : IDisposable
{
    internal const float EffectVolume = 0.8f;
    private readonly Dictionary<ArcadeSound, Sound> m_effects = [];
    private readonly Dictionary<(AirstrikeCue Cue, int Level), Sound> m_airstrikeBank = [];
    private readonly List<Sound> m_airstrikeSounds = [];
    private readonly object m_lock = new();
    private Music m_music;
    private int m_track;
    private float m_gain;
    private bool m_closed;
    private bool m_resumeMusic;
    private readonly List<Sound> m_pausedSounds = [];
    private readonly Thread m_pump;
    private bool m_paused;

    private ArcadeAudio()
    {
        m_pump = new Thread(Pump) { IsBackground = true, Name = "GoldenAxeAudio" };
        m_pump.Start();
    }

    public static ArcadeAudio TryOpen()
    {
        try
        {
            Raylib.InitAudioDevice();
            return Raylib.IsAudioDeviceReady() ? new ArcadeAudio() : null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        {
            System.Diagnostics.Trace.TraceWarning($"Golden Axe audio unavailable: {ex.Message}");
            return null;
        }
    }

    private static string Clip(int command) => Path.Combine(ArcadeData.AssetDirectory, "audio", $"s{command:x2}.mp3");

    public void Play(ArcadeSound command, float pan) => Play(command, pan, 1f);

    internal void Play(ArcadeSound command, float pan, float volume)
    {
        lock (m_lock)
        {
            if (m_closed)
                return;
            if (!m_effects.TryGetValue(command, out var sound))
            {
                sound = Raylib.LoadSound(Clip((int)command));
                m_effects.Add(command, sound);
            }
            if (Raylib.IsSoundValid(sound))
            {
                // Raylib 5.5 takes the left-channel weight. Our pan increases to screen right.
                Raylib.SetSoundVolume(sound, EffectVolume * Math.Clamp(volume, 0, 1));
                Raylib.SetSoundPan(sound, 1 - pan);
                Raylib.PlaySound(sound);
            }
        }
    }

    internal void PlayAirstrike(AirstrikeCue cue, float pan, int level)
    {
        level = Math.Clamp(level, 1, 4);
        var needsBank = false;
        lock (m_lock)
        {
            if (m_closed)
                return;
            needsBank = !m_airstrikeBank.ContainsKey((cue, level));
        }

        short[] pcm = needsBank ? AirstrikeAudio.Synthesize(cue, level) : null;

        Sound bank = default;
        if (pcm != null)
        {
            try
            {
                bank = LoadBankSound(pcm);
            }
            catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
            {
                System.Diagnostics.Trace.TraceWarning($"Airstrike audio unavailable: {ex.Message}");
                return;
            }
        }

        lock (m_lock)
        {
            if (m_closed)
            {
                if (Raylib.IsSoundValid(bank))
                    Raylib.UnloadSound(bank);
                return;
            }
            try
            {
                if (!m_airstrikeBank.TryGetValue((cue, level), out var source) || !Raylib.IsSoundValid(source))
                {
                    if (!Raylib.IsSoundValid(bank))
                        return;
                    m_airstrikeBank[(cue, level)] = bank;
                    source = bank;
                    bank = default;
                }
                else if (Raylib.IsSoundValid(bank))
                    Raylib.UnloadSound(bank);

                SweepFinishedAirstrikeSounds();
                if (CountPlayingAirstrikeVoices() >= AirstrikeAudio.MaxExplosionVoices + 1)
                    return;

                var alias = Raylib.LoadSoundAlias(source);
                if (!Raylib.IsSoundValid(alias))
                    return;
                Raylib.SetSoundVolume(alias, EffectVolume * (cue == AirstrikeCue.Flyby ? 0.55f : 0.48f));
                Raylib.SetSoundPan(alias, 1 - pan);
                Raylib.PlaySound(alias);
                m_airstrikeSounds.Add(alias);
            }
            catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
            {
                System.Diagnostics.Trace.TraceWarning($"Airstrike audio unavailable: {ex.Message}");
            }
        }
    }

    private static unsafe Sound LoadBankSound(short[] pcm)
    {
        fixed (short* ptr = pcm)
        {
            var wave = new Wave
            {
                SampleCount = (uint)pcm.Length,
                SampleRate = AirstrikeAudio.SampleRate,
                SampleSize = 16,
                Channels = 1,
                Data = ptr
            };
            return Raylib.LoadSoundFromWave(wave);
        }
    }

    private int CountPlayingAirstrikeVoices()
    {
        var playing = 0;
        foreach (var sound in m_airstrikeSounds)
            if (Raylib.IsSoundValid(sound) && Raylib.IsSoundPlaying(sound))
                playing++;
        return playing;
    }

    private void SweepFinishedAirstrikeSounds()
    {
        for (var i = m_airstrikeSounds.Count - 1; i >= 0; i--)
        {
            var sound = m_airstrikeSounds[i];
            if (Raylib.IsSoundValid(sound) && Raylib.IsSoundPlaying(sound))
                continue;
            if (Raylib.IsSoundValid(sound))
                Raylib.UnloadSoundAlias(sound);
            m_airstrikeSounds.RemoveAt(i);
        }
    }

    public void Update(int requested, double elapsed, float sceneGain)
    {
        lock (m_lock)
        {
            if (m_closed)
                return;
            var next = ArcadeMusic.Advance(m_track, requested, elapsed, sceneGain, ref m_gain);
            if (next != m_track)
            {
                if (Raylib.IsMusicValid(m_music))
                    Raylib.UnloadMusicStream(m_music);
                m_music = default;
                m_track = next;
                if (next != 0)
                {
                    m_music = Raylib.LoadMusicStream(Clip(next));
                    if (Raylib.IsMusicValid(m_music))
                    {
                        m_music.Looping = false;
                        Raylib.SetMusicVolume(m_music, 0);
                        Raylib.PlayMusicStream(m_music);
                    }
                }
            }
            if (!Raylib.IsMusicValid(m_music))
                return;
            Raylib.SetMusicVolume(m_music, ArcadeMusic.Volume * m_gain);
            Raylib.UpdateMusicStream(m_music);
            // Return to the recorded loop after the intro. Ending and game-over play once.
            var (start, end) = ArcadeMusic.Loop(m_track);
            if (Raylib.GetMusicTimePlayed(m_music) >= end)
                Raylib.SeekMusicStream(m_music, start);
        }
    }

    public void SetPaused(bool paused)
    {
        lock (m_lock)
        {
            if (m_closed)
                return;
            m_paused = paused;
            if (paused)
            {
                m_resumeMusic = Raylib.IsMusicValid(m_music) && Raylib.IsMusicStreamPlaying(m_music);
                if (m_resumeMusic)
                    Raylib.PauseMusicStream(m_music);
                foreach (var sound in m_effects.Values)
                {
                    if (!Raylib.IsSoundValid(sound) || !Raylib.IsSoundPlaying(sound))
                        continue;
                    Raylib.PauseSound(sound);
                    m_pausedSounds.Add(sound);
                }
                foreach (var sound in m_airstrikeSounds)
                {
                    if (!Raylib.IsSoundValid(sound) || !Raylib.IsSoundPlaying(sound))
                        continue;
                    Raylib.PauseSound(sound);
                    m_pausedSounds.Add(sound);
                }
            }
            else
            {
                if (m_resumeMusic)
                    Raylib.ResumeMusicStream(m_music);
                foreach (var sound in m_pausedSounds)
                    Raylib.ResumeSound(sound);
                m_pausedSounds.Clear();
            }
        }
    }

    private void Pump()
    {
        while (true)
        {
            lock (m_lock)
            {
                if (m_closed)
                    return;
                if (!m_paused)
                    SweepFinishedAirstrikeSounds();
                if (!m_paused && Raylib.IsMusicValid(m_music))
                    Raylib.UpdateMusicStream(m_music);
            }
            Thread.Sleep(8);
        }
    }

    public void Dispose()
    {
        lock (m_lock)
        {
            if (m_closed)
                return;
            m_closed = true;
        }
        if (m_pump != null && m_pump.IsAlive)
            m_pump.Join(250);
        lock (m_lock)
        {
            if (Raylib.IsMusicValid(m_music))
                Raylib.UnloadMusicStream(m_music);
            foreach (var sound in m_effects.Values)
                if (Raylib.IsSoundValid(sound))
                    Raylib.UnloadSound(sound);
            foreach (var sound in m_airstrikeSounds)
                if (Raylib.IsSoundValid(sound))
                    Raylib.UnloadSoundAlias(sound);
            m_airstrikeSounds.Clear();
            foreach (var sound in m_airstrikeBank.Values)
                if (Raylib.IsSoundValid(sound))
                    Raylib.UnloadSound(sound);
            m_airstrikeBank.Clear();
            Raylib.CloseAudioDevice();
        }
    }
}
