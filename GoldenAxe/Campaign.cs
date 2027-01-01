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
using System.Linq;
using Avalonia.Input;
using DTC.Core;

namespace GoldenAxe;

internal sealed class Campaign : IDisposable
{
    private const int TitleIdleSeconds = 15;
    private const int EndFadeTicks = 45;
    private const int StageEndTicks = 180;
    internal const int IntroFadeTicks = 20;
    internal const int IntroDurationTicks = 120 + IntroFadeTicks * 2;
    private readonly ArcadeData[] m_areas = new ArcadeData[ArcadeData.AreaCount];
    private ArcadeData m_data;
    private Game m_game;
    private ArcadeAudio m_audio;
    private ArcadeRenderer m_renderer;
    private CodedController m_controller;
    private readonly KeyboardController m_keyboard = new();
    private readonly HashSet<Key> m_pressedKeys = [];
    private readonly HashSet<Key> m_gamepadKeys = [];
    private readonly PixelScreenData m_pixels;
    private PixelScreenData m_titleScratch;
    private double m_accumulator;
    private int m_endTicks;
    private Rgb[][] m_fadePalettes;
    private ArcadeTitleCard m_intro;
    private int m_introTicks;
    private ArcadeTitleCard m_title;
    private AnimatedTitle m_animatedTitle;
    private double? m_titleSeconds;
    private HeroSelection m_selection;
    private Difficulty m_difficulty = Difficulty.Arcade;
    private bool m_fadeInTitle;
    private IArcadeMap m_map;
    private double m_mapSeconds;
    private VictoryAlbum m_album;
    private double m_albumFadeAt = double.PositiveInfinity;
    private bool ShowingAlbum => m_map != null && m_game.RescuingCaptives;
    private double AlbumBrightness => Math.Clamp(1 - (m_mapSeconds - m_albumFadeAt) / 0.8, 0, 1);
    private PauseScreen m_pause = new();
    private readonly SaveGameStore m_saveGame;
    private AreaCheckpoint m_checkpoint;
    private double m_savedSeconds;
    private int m_lastFade = 30;
    private bool CanPause => m_introTicks == 0 && !m_titleSeconds.HasValue && m_selection == null;

    internal static int EndDelayTicks(Game game) => game.RescuingCaptives
        ? CastleRescue.Duration : game.IsCamp && game.Complete ? EndFadeTicks : StageEndTicks;

    internal static int FadeLevel(Game game, int endTicks)
    {
        var fadeTicks = EndDelayTicks(game) - endTicks;
        var duration = game.RescuingCaptives ? CastleRescue.FadeTicks : EndFadeTicks;
        return fadeTicks < duration ? Math.Clamp(fadeTicks * 30 / duration, 0, 30) : Math.Min(30, game.TickCount);
    }
    private bool IsInteractive => m_controller == null;
    private bool CanSave => IsInteractive && CanPause && m_map == null && !m_game.Complete && !m_game.GameOver;

    public void SetKey(Key key, bool down) => SetKey(key, down, m_pressedKeys, m_gamepadKeys);

    public void SetGamepadKey(Key key, bool down) => SetKey(key, down, m_gamepadKeys, m_pressedKeys);

    private void SetKey(Key key, bool down, HashSet<Key> source, HashSet<Key> other)
    {
        if (!down)
        {
            if (source.Remove(key) && !other.Contains(key))
                m_keyboard.SetKey(key, false);
            return;
        }
        if (!source.Add(key) || other.Contains(key))
            return;
        // These must come first: any other key starts the title, leaves the demo or fades the album.
        if (key == Key.F5)
        {
            if (CanSave)
                m_savedSeconds = m_saveGame.Save(m_checkpoint) ? 1.5 : 0;
            return;
        }
        if (key == Key.F9)
        {
            LoadCheckpoint();
            return;
        }
        if (ShowingAlbum)
        {
            m_albumFadeAt = Math.Min(m_albumFadeAt, m_mapSeconds);
            return;
        }
        if ((key is Key.Escape or Key.Pause) && CanPause)
            m_keyboard.SetKey(key, true);
        else if (m_pause.Paused)
            return;
        else if (!IsInteractive || key == Key.Escape && m_selection != null)
        {
            if (m_selection?.TryBack() == true)
                return;
            StartCycle();
        }
        else if (key == Key.F12)
        {
            var on = CoopSettings.ToggleFriendlyFire();
            if (m_game != null)
                m_game.FriendlyFire = on;
            return;
        }
        else if (m_introTicks == 0 && m_titleSeconds.HasValue)
            StartSelection(demo: false);
        else
            m_keyboard.SetKey(key, true);
    }

    public void ClearInput()
    {
        m_pressedKeys.Clear();
        m_gamepadKeys.Clear();
        m_keyboard.Clear();
        m_keyboard.Player2Active = m_selection?.Player2Joined == true || m_game?.Player2Joined == true;
    }

    public void Dispose()
    {
        if (m_game != null)
            m_game.PlaySound = null;
            m_game.PlayAirstrike = null;
        m_audio?.Dispose();
        m_map?.Dispose();
    }

    public Campaign(bool sound, SaveGameStore saveGame = null)
    {
        m_saveGame = saveGame ?? new SaveGameStore(SaveGameStore.DefaultFile);
        LoadArea(0);
        m_pixels = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, m_data.Palette);
        m_intro = ArcadeTitleCard.Load("intro.png", m_data.Palette.Length);
        m_introTicks = m_intro == null ? 0 : IntroDurationTicks;
        m_title = ArcadeTitleCard.TryLoad(System.IO.Path.Combine(ArcadeData.LocalAssetDirectory, "title.png"), m_data.Palette.Length);
        m_animatedTitle = m_title == null ? AnimatedTitle.Load(m_data) : null;
        if (m_title == null && m_animatedTitle == null)
            m_title = ArcadeTitleCard.Load("title.png", m_data.Palette.Length);
        m_audio = sound ? ArcadeAudio.TryOpen() : null;
        StartCycle();
    }

    public void Update(double elapsed)
    {
        UpdateScene(elapsed);
        if (m_savedSeconds <= 0)
            return;
        m_savedSeconds = Math.Max(0, m_savedSeconds - Math.Max(0, elapsed));
        if (CanSave && m_savedSeconds > 0)
            m_renderer.DrawSavedLabel(m_pixels, (byte)(255 * Math.Min(1, m_savedSeconds / 0.75)));
    }

    private void UpdateScene(double elapsed)
    {
        if (m_keyboard.TakePausePress() && CanPause)
        {
            if (m_game?.PuzzleOverlayOpen == true)
                m_game.RuneChests.CloseFromEscape();
            else
            {
                m_pause.Toggle(m_game, m_map != null);
                m_audio?.SetPaused(m_pause.Paused);
            }
            m_keyboard.Read();
        }
        if (m_pause.Paused)
        {
            m_keyboard.Read();
            m_lastFade = FadeLevel(m_game, m_endTicks);
            Draw(m_lastFade);
            m_pause.Draw(m_pixels, m_renderer, m_game, elapsed);
            return;
        }
        if (m_introTicks == 0 && m_titleSeconds is double titleAge)
        {
            m_titleSeconds = titleAge + Math.Max(elapsed, 0);
            if (m_titleSeconds >= TitleIdleSeconds)
                StartSelection(demo: true);
        }
        if (m_map == null)
            m_accumulator += Math.Clamp(elapsed, 0, 0.1);
        else
        {
            m_mapSeconds += Math.Max(0, elapsed);
            if (ShowingAlbum ? AlbumBrightness <= 0 : (IsInteractive && m_keyboard.Read().AdvanceDialogue) || !m_map.AdvanceTo(m_mapSeconds))
            {
                m_map.Draw(m_pixels, null, double.PositiveInfinity);
                m_map.Dispose();
                m_map = null;
                m_keyboard.Clear();
                FinishMap();
                return;
            }
        }
        while (m_map == null && m_accumulator >= 1.0 / 60)
        {
            m_accumulator -= 1.0 / 60;
            if (m_introTicks > 0)
            {
                if (--m_introTicks == 0)
                    m_keyboard.Clear();
                continue;
            }
            if (m_titleSeconds.HasValue)
                continue;

            if (m_selection != null)
            {
                var select = IsInteractive ? m_keyboard.ReadCoop() : new CoopInput(default);
                m_keyboard.Player2Active = m_selection.Player2Joined;
                var join = select.JoinPlayer2 || (!m_selection.Player2Joined && (select.Player2.Attack || select.Player2.AdvanceDialogue));
                if (m_selection.Tick(select.Player1, select.Player2, join))
                {
                    int hero = m_selection.Hero;
                    if (IsInteractive)
                        HeroPreference.Selected = hero;
                    m_difficulty = m_selection.Difficulty;
                    if (m_game.Character != HeroDefinition.All[hero] || m_game.Difficulty != m_difficulty)
                        StartGame(hero);
                    if (m_selection.Player2Joined)
                        m_game.JoinPlayer2(m_selection.Hero2);
                    m_keyboard.Player2Active = m_game.Player2Joined;
                    m_selection = null;
                    m_keyboard.Clear();
                }
                else
                    m_keyboard.Player2Active = m_selection.Player2Joined;
                continue;
            }
            if (IsInteractive)
            {
                var coop = m_keyboard.ReadCoop();
                m_game.TickCoop(coop);
                m_keyboard.Player2Active = m_game.Player2Joined;
            }
            else
                m_game.Tick(m_controller.Read(m_game));
            if ((m_game.Complete || m_game.GameOver) && ++m_endTicks >= EndDelayTicks(m_game))
            {
                m_keyboard.Clear();
                if (m_game.GameOver)
                {
                    StartCycle();
                }
                else if (!m_game.IsCamp && m_game.AreaIndex + 1 < m_areas.Length)
                {
                    m_game.StartCamp();
                    m_fadePalettes = null;
                }
                else
                {
                    m_map = IArcadeMap.Load(m_data);
                    if (m_map == null)
                        FinishMap();
                    else
                    {
                        m_mapSeconds = 0;
                        m_albumFadeAt = 58;
                        m_accumulator = 0;
                    }
                }
                m_endTicks = 0;
            }
        }
        var fade = FadeLevel(m_game, m_endTicks);
        m_lastFade = fade;
        if (m_audio is { } audio)
        {
            var music = m_introTicks > 0 ? 0 : m_titleSeconds.HasValue || m_selection != null ? 0xc5 :
                ShowingAlbum ? 0xca : m_map != null ? 0xc7 : ArcadeMusic.ForGame(m_game);
            var levelVisible = m_map == null && m_introTicks == 0 && !m_titleSeconds.HasValue && m_selection == null;
            audio.Update(music, elapsed, ShowingAlbum ? (float)AlbumBrightness : levelVisible ? fade / 30f : m_selection?.Brightness ?? 1f);
        }
        Draw(fade);
        if (CanPause && m_map == null)
            m_pause.Draw(m_pixels, m_renderer, m_game, elapsed);
    }

    /// <summary>Set by the window while HD mode is on. Null keeps the classic renderer allocation-free.</summary>
    internal HdDrawLog HdLog { get; set; }

    /// <summary>Live 3D reads the current area without touching simulation.</summary>
    internal Game ActiveGame => m_map == null && m_introTicks == 0 && !m_titleSeconds.HasValue && m_selection == null ? m_game : null;

    /// <summary>True while the animated attract title is on screen and Live 3D may draw the emblem.</summary>
    internal bool TitleActive => m_map == null && m_introTicks == 0 && m_titleSeconds.HasValue && m_animatedTitle != null;

    internal int TitleElapsedTicks => m_titleSeconds is double seconds ? (int)(seconds * 60) : 0;

    internal double TitleBrightness => m_titleSeconds is double seconds
        ? (m_fadeInTitle ? Math.Min(1, (int)(seconds * 60) / (double)IntroFadeTicks) : 1)
        : 1;

    internal AnimatedTitle TitleArt => m_animatedTitle;

    /// <summary>When set, the 2D title omits its gold emblem so Live 3D can draw the GLB instead.</summary>
    internal bool HideTitleEmblem { get; set; }

    internal void CopyTitleBackground(Span<int> destination)
    {
        if (!TitleActive)
            return;
        m_titleScratch ??= new PixelScreenData(ArcadeData.Width, ArcadeData.Height, m_animatedTitle.Palette);
        var tick = TitleElapsedTicks;
        m_animatedTitle.DrawBackgroundOnly(m_titleScratch, m_animatedTitle.Palette, tick, TitleIdleSeconds * 60, TitleBrightness);
        m_titleScratch.CopyToBgra(destination);
    }

    /// <summary>When set, matching actors skip classic/HD sprite pixels so Live 3D can draw them.</summary>
    internal Func<Fighter, bool> HideLive3DActor { get; set; }

    /// <summary>When set, castle-rescue captives skip their 2D sprites so Live 3D can draw them.</summary>
    internal bool HideLive3DCaptives { get; set; }

    /// <summary>When set, Live 3D draws the stealth bomber GLB and the 2D overlay stays hidden.</summary>
    internal bool HideLive3DAirstrike { get; set; }

    public void CopyFrame(Span<int> destination) => m_pixels.CopyToBgra(destination);

    internal bool NeedsPresentedFrame => m_album?.NeedsPresentedFrame == true;

    internal void CapturePresentedFrame(ReadOnlySpan<int> pixels, int width, int height) =>
        m_album?.CapturePresentedFrame(pixels, width, height);

    /// <summary>Redraws the current picture without advancing simulation, used when Live 3D must restore sprites.</summary>
    internal void Redraw()
    {
        Draw(m_lastFade);
        if (m_pause.Paused || CanPause && m_map == null)
            m_pause.Draw(m_pixels, m_renderer, m_game, elapsed: 0);
        if (CanSave && m_savedSeconds > 0)
            m_renderer.DrawSavedLabel(m_pixels, (byte)(255 * Math.Min(1, m_savedSeconds / 0.75)));
    }

    private void Draw(int fade)
    {
        var pixels = m_pixels;
        if (m_renderer != null)
        {
            m_renderer.HdLog = HdLog;
            m_renderer.HideLive3DActor = HideLive3DActor;
            m_renderer.HideLive3DCaptives = HideLive3DCaptives;
            m_renderer.HideLive3DAirstrike = HideLive3DAirstrike;
        }
        HdLog?.Clear();
        if (m_map != null)
        {
            if (HdLog != null)
                HdLog.Screen = "map";
            pixels.OutputColorCurve = null;
            m_map.Draw(pixels, null, ShowingAlbum ? Math.Min(6, m_mapSeconds) : m_mapSeconds);
            if (ShowingAlbum) m_album.Draw(pixels, m_mapSeconds, AlbumBrightness);
            return;
        }

        if (m_introTicks > 0)
        {
            if (HdLog != null)
                HdLog.Screen = "intro";
            var introFade = Math.Min(IntroDurationTicks - m_introTicks, m_introTicks);
            m_intro.Draw(pixels, m_intro.Palette, Math.Min(1.0, introFade / (double)IntroFadeTicks));
            return;
        }

        if (m_titleSeconds is double titleSeconds)
        {
            if (HdLog != null)
                HdLog.Screen = "title";
            var tick = (int)(titleSeconds * 60);
            var brightness = m_fadeInTitle ? Math.Min(1, tick / (double)IntroFadeTicks) : 1;
            if (m_animatedTitle != null)
            {
                m_animatedTitle.Draw(pixels, m_animatedTitle.Palette, tick, TitleIdleSeconds * 60, brightness, HideTitleEmblem);
            }
            else
                m_title.Draw(pixels, m_title.Palette, brightness);
            return;
        }

        if (m_selection != null)
        {
            if (HdLog != null)
                HdLog.Screen = m_selection.ChoosingDifficulty ? "difficulty" : "select";
            m_selection.Draw(pixels, m_selection.Palette, HdLog);
            return;
        }

        pixels.SetPalette(GetFadePalette(fade));
        m_renderer.Draw(pixels, m_game, effectOpacity: (byte)(255 * fade / 30));
        if (fade == 30) m_album.Consider(m_game, pixels, m_renderer);
    }

    private void FinishMap()
    {
        if (m_game.AreaIndex + 1 == m_areas.Length)
        {
            StartCycle();
            return;
        }

        LoadArea(m_game.AreaIndex + 1);
        BeginArea(m_game.ContinueIn(m_data));
    }

    private void LoadCheckpoint()
    {
        // Read first, so a missing or damaged save leaves the current screen alone.
        if (m_saveGame.Load() is not { } checkpoint)
            return;
        if (m_pause.Paused)
            m_audio?.SetPaused(false);
        ResetScreens();
        m_introTicks = 0;
        m_titleSeconds = null;
        LoadArea(checkpoint.Area);
        m_album = new VictoryAlbum();
        BeginArea(Game.StartFrom(checkpoint, m_data));
    }

    private void ResetScreens()
    {
        m_pause = new PauseScreen();
        m_map?.Dispose();
        m_map = null;
        m_selection = null;
        m_controller = null;
        m_keyboard.Clear();
        m_accumulator = 0;
        m_endTicks = 0;
    }

    private void StartCycle()
    {
        ResetScreens();
        LoadArea(0);
        StartGame(HeroPreference.Selected);
        m_fadeInTitle = m_introTicks > 0;
        m_titleSeconds = 0;
        if (m_title == null && m_animatedTitle == null)
            StartSelection(demo: false);
    }

    private void StartSelection(bool demo)
    {
        m_titleSeconds = null;
        m_controller = demo ? new CodedController() : null;
        m_selection = HeroSelection.Load(m_data, HeroPreference.Selected, demo, m_game.PlaySound, demo ? Difficulty.Arcade : m_difficulty,
            (sound, pan) => m_audio?.Play(sound, pan, 0.5f));
        m_keyboard.Clear();
    }

    private void StartGame(int hero)
    {
        m_album = new VictoryAlbum();
        BeginArea(new Game(m_data, hero, playOpening: true, difficulty: m_difficulty));
        m_keyboard.Player2Active = false;
    }

    private void BeginArea(Game game)
    {
        m_savedSeconds = 0;
        m_game = game;
        m_checkpoint = game.CreateCheckpoint();
        if (m_audio != null)
        {
            m_game.PlaySound = m_audio.Play;
            m_game.PlayAirstrike = m_audio.PlayAirstrike;
        }
    }

    private void LoadArea(int area)
    {
        m_data = m_areas[area] ??= new ArcadeData(ArcadeData.AssetDirectory, area);
        m_renderer = new ArcadeRenderer(m_data);
        m_fadePalettes = null;
    }

    private Rgb[] GetFadePalette(int level)
    {
        m_fadePalettes ??= CreateFadePalettes(m_data.Palette, m_data.Black);
        return m_fadePalettes[level];
    }

    internal static Rgb[][] CreateFadePalettes(Rgb[] source, byte black)
    {
        var background = source[black];
        var palettes = new Rgb[31][];
        for (var step = 0; step <= 30; step++)
        {
            palettes[step] = source.Select(c => new Rgb(
                (byte)(background.R + (c.R - background.R) * step / 30),
                (byte)(background.G + (c.G - background.G) * step / 30),
                (byte)(background.B + (c.B - background.B) * step / 30))).ToArray();
        }
        return palettes;
    }

}
