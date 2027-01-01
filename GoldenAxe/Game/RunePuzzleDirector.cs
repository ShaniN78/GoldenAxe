using System;

namespace GoldenAxe;

internal enum RuneChestLidPhase
{
    Closed,
    Opening,
    Opened
}

internal sealed class RuneChest
{
    public int AreaIndex { get; init; }
    public double X { get; init; }
    public double Z { get; init; }
    public bool Solved { get; set; }
    public bool Birthday => AreaIndex == 2;
}

/// <summary>Places one rune chest per campaign stage and runs the overlay session.</summary>
internal sealed class RunePuzzleDirector
{
    public const string ModelPath = "props/rune_puzzle_chest.glb";
    public const string ClosedClip = "Closed";
    public const string OpenClip = "Open";
    public const string OpenedClip = "Opened";
    public const float HeightMeters = 1.011f;
    public const float ArcadeUnitsPerMeter = 40.8f;
    public const float RenderScale = 0.25f;
    public const float UnscaledHeightArcade = HeightMeters * ArcadeUnitsPerMeter;
    public const float HeightArcade = UnscaledHeightArcade * RenderScale;
    public const float OpenDurationSeconds = 0.8f;
    public const int OpenDurationTicks = 48;
    public const int ClassicPromptLift = 18;
    public const float HdPromptLift = 52f;
    public const int ClassicShimmerRadius = 2;
    public const float LightHeightArcade = 6f;
    public const float LightRadius = 28f;
    public const float BurstLightRadius = 52f;
    public const double InteractRangeX = 38;
    public const double InteractRangeZ = 22;
    public const int ExitInvulnerableTicks = 48;
    public const int BirthdayBeatTicks = 90;
    public const string Prompt = "UNLOCK CHEST [ATTACK/JUMP]";
    public const string BirthdayTitle = "HAPPY BIRTHDAY IDO!";
    public const string BirthdaySubtitle = "The Ancient Rune Chest reveals its greatest treasure!";

    public static readonly (int Area, double X, double Z)[] Placements =
    [
        (0, 4472, 4208),
        (1, 4288, 4144),
        (2, 4328, 4144)
    ];

    private readonly Game m_game;
    private GameInput m_prev1, m_prev2;
    private int m_resetHold;

    public RuneChest Chest { get; }
    public bool OverlayOpen { get; private set; }
    public bool BirthdayVisible { get; private set; }
    public int OverlayTick { get; private set; }
    public int CelebrateTick { get; private set; }
    public Fighter Opener { get; private set; }
    public LightsOutPuzzle LightsOut { get; }
    public MastermindPuzzle Mastermind { get; }
    public ConduitPuzzle Conduit { get; }
    public bool RewardGranted { get; private set; }
    public string Status { get; private set; } = "";
    public int OpenTicks { get; private set; }

    public RuneChestLidPhase LidPhase
    {
        get
        {
            if (Chest?.Solved != true)
                return RuneChestLidPhase.Closed;
            return OpenTicks < OpenDurationTicks ? RuneChestLidPhase.Opening : RuneChestLidPhase.Opened;
        }
    }

    public string LidClip => LidPhase switch
    {
        RuneChestLidPhase.Opening => OpenClip,
        RuneChestLidPhase.Opened => OpenedClip,
        _ => ClosedClip
    };

    public float LidClipTime => LidPhase == RuneChestLidPhase.Opening
        ? Math.Min(OpenDurationSeconds, OpenTicks / 60f)
        : 0f;

    public bool LidBurstActive => Chest?.Solved == true && OpenTicks < OpenDurationTicks;

    public bool CombatPaused => OverlayOpen || BirthdayVisible;
    public bool NeedsPresentedOverlay => CombatPaused || PromptVisible;

    public bool PromptVisible
    {
        get
        {
            if (Chest == null || Chest.Solved || CombatPaused || m_game.IsCamp || m_game.Opening != null)
                return false;
            foreach (var hero in m_game.AliveHeroes)
                if (CanInteract(hero))
                    return true;
            return false;
        }
    }

    public RunePuzzleDirector(Game game)
    {
        m_game = game;
        Chest = CreateChest(game.AreaIndex, game.IsCamp);
        LightsOut = new LightsOutPuzzle();
        Mastermind = new MastermindPuzzle(0x51A6E2 + game.AreaIndex);
        Conduit = new ConduitPuzzle(0x1D0BE3 + game.AreaIndex);
    }

    public static RuneChest CreateChest(int areaIndex, bool isCamp)
    {
        if (isCamp)
            return null;
        foreach (var place in Placements)
        {
            if (place.Area != areaIndex)
                continue;
            return new RuneChest { AreaIndex = areaIndex, X = place.X, Z = place.Z };
        }
        return null;
    }

    public static bool IsWalkableSpot(Game game, double x, double z)
    {
        var ground = game.Ground(x, z);
        if (ground <= 3840 || ground >= 5248)
            return false;
        for (var dx = -16; dx <= 16; dx += 8)
        for (var dz = -8; dz <= 8; dz += 8)
        {
            var g = game.Ground(x + dx, z + dz);
            if (g <= 3840 || g >= 5248)
                return false;
        }
        return true;
    }

    public void TickWorld(CoopInput input)
    {
        TickLid();
        if (Chest == null || Chest.Solved || m_game.IsCamp || m_game.Opening != null || m_game.Complete || m_game.GameOver)
            return;
        TryOpen(m_game.Hero, input.Player1);
        if (!OverlayOpen && m_game.Hero2 != null)
            TryOpen(m_game.Hero2, input.Player2);
    }

    public void TickOverlay(CoopInput input)
    {
        TickLid();
        OverlayTick++;
        if (BirthdayVisible)
        {
            CelebrateTick++;
            var confirm = Pressed(input.Player1, m_prev1) || Pressed(input.Player2, m_prev2);
            var close = input.Player1.Magic && !m_prev1.Magic || input.Player2.Magic && !m_prev2.Magic;
            if (CelebrateTick >= BirthdayBeatTicks && (confirm || close))
                CloseOverlay();
            Remember(input);
            return;
        }

        if (!OverlayOpen)
            return;

        if (input.Player1.Magic && !m_prev1.Magic || input.Player2.Magic && !m_prev2.Magic)
        {
            CloseOverlay();
            Remember(input);
            return;
        }

        var p = ActiveInput(input);
        var prev = Opener == m_game.Hero2 ? m_prev2 : m_prev1;
        var dx = Edge(p.X, prev.X);
        var dy = Edge(p.Z, prev.Z);
        var confirmPress = (p.Attack && !prev.Attack) || (p.Jump && !prev.Jump);

        if (Chest.AreaIndex == 0)
            TickLightsOut(dx, dy, confirmPress, p);
        else if (Chest.AreaIndex == 1)
            TickMastermind(dx, dy, confirmPress, p);
        else
            TickConduit(dx, dy, confirmPress);

        if (Chest.Solved)
            BeginCelebrationOrClose();

        Remember(input);
    }

    public void CloseFromEscape()
    {
        if (BirthdayVisible && CelebrateTick < BirthdayBeatTicks)
            return;
        if (CombatPaused)
            CloseOverlay();
    }

    public void ForceOpen(Fighter hero)
    {
        if (Chest == null || Chest.Solved)
            return;
        Open(hero ?? m_game.Hero);
    }

    public void ForceSolveForCapture()
    {
        if (Chest == null)
            return;
        if (!OverlayOpen)
            Open(m_game.Hero);
        GrantReward();
        BeginLidOpen();
        if (Chest.Birthday)
        {
            BirthdayVisible = true;
            OverlayOpen = true;
            CelebrateTick = BirthdayBeatTicks;
        }
    }

    private void TryOpen(Fighter hero, GameInput input)
    {
        if (hero == null || !CanInteract(hero))
            return;
        if (input.Attack || input.Jump)
            Open(hero);
    }

    private bool CanInteract(Fighter hero)
    {
        if (hero == null || hero.Health <= 0 || hero.Mount != null)
            return false;
        if (!hero.IsFree)
            return false;
        var body = m_game.BodyOf(hero);
        if (Math.Abs(body.Y - m_game.Ground(body.X, body.Z)) > 1.5)
            return false;
        return Math.Abs(body.X - Chest.X) <= InteractRangeX && Math.Abs(body.Z - Chest.Z) <= InteractRangeZ;
    }

    private void Open(Fighter hero)
    {
        Opener = hero;
        OverlayOpen = true;
        BirthdayVisible = false;
        OverlayTick = 0;
        CelebrateTick = 0;
        Status = "";
        LightsOut.Reset();
        Mastermind.Reset(0x51A6E2 + m_game.AreaIndex);
        Conduit.Reset(0x1D0BE3 + m_game.AreaIndex);
        m_game.EmitSound(ArcadeSound.Pickup, hero);
    }

    private void CloseOverlay()
    {
        OverlayOpen = false;
        BirthdayVisible = false;
        foreach (var hero in m_game.Heroes)
            hero.Invulnerable = Math.Max(hero.Invulnerable, ExitInvulnerableTicks);
        Opener = null;
    }

    private void TickLightsOut(int dx, int dy, bool confirm, GameInput held)
    {
        if (dx != 0 || dy != 0)
            LightsOut.MoveCursor(dx, dy);
        if (held.Jump && held.Attack)
        {
            m_resetHold++;
            if (m_resetHold == 1)
            {
                LightsOut.Reset();
                Status = "RUNES RESET";
            }
            return;
        }
        m_resetHold = 0;
        if (!confirm)
            return;
        LightsOut.ActivateCursor();
        Status = $"MOVES {LightsOut.Moves}";
        if (LightsOut.Solved)
            CompletePuzzle();
    }

    private void TickMastermind(int dx, int dy, bool confirm, GameInput held)
    {
        if (Mastermind.OutOfTries)
        {
            if (confirm)
            {
                Mastermind.Reset(0x51A6E2 + m_game.AreaIndex);
                Status = "LOCK RESET";
            }
            return;
        }
        if (dx != 0)
            Mastermind.MoveCursor(dx);
        if (dy != 0)
            Mastermind.Cycle(-dy);
        if (held.Jump && held.Attack)
        {
            m_resetHold++;
            if (m_resetHold == 1)
            {
                Mastermind.Reset(0x51A6E2 + m_game.AreaIndex);
                Status = "LOCK RESET";
            }
            return;
        }
        m_resetHold = 0;
        if (!confirm)
            return;
        if (!Mastermind.Submit())
        {
            Status = "USE FOUR UNIQUE RUNES";
            return;
        }
        var last = Mastermind.History[^1];
        Status = $"GOLD {last.Gold}  SILVER {last.Silver}";
        if (Mastermind.Solved)
            CompletePuzzle();
        else if (Mastermind.OutOfTries)
            Status = "OUT OF TRIES — ATTACK TO RESET";
    }

    private void TickConduit(int dx, int dy, bool confirm)
    {
        if (dx != 0 || dy != 0)
            Conduit.MoveCursor(dx, dy);
        if (!confirm)
            return;
        Conduit.RotateCursor();
        Status = Conduit.SealPowered ? "SEAL OPEN" : "CONDUIT TURNED";
        if (Conduit.Solved)
            CompletePuzzle();
    }

    private void CompletePuzzle()
    {
        GrantReward();
        BeginLidOpen();
        m_game.EmitSound(ArcadeSound.Pickup, Opener);
    }

    private void BeginLidOpen()
    {
        if (Chest == null)
            return;
        Chest.Solved = true;
        OpenTicks = 0;
    }

    private void TickLid()
    {
        if (Chest?.Solved == true && OpenTicks < OpenDurationTicks)
            OpenTicks++;
    }

    private void BeginCelebrationOrClose()
    {
        if (Chest.Birthday)
        {
            BirthdayVisible = true;
            OverlayOpen = true;
            CelebrateTick = 0;
            return;
        }
        CloseOverlay();
    }

    internal void GrantReward()
    {
        if (RewardGranted || Chest == null)
            return;
        RewardGranted = true;
        if (Chest.Birthday)
        {
            foreach (var slot in m_game.Players)
            {
                if (!slot.Joined || slot.Hero == null)
                    continue;
                slot.Hero.Health = m_game.HeroHealthLimit;
                if (slot == m_game.Player1)
                    m_game.Potions = slot.Character.PotionCapacity;
                else
                    slot.Potions = slot.Character.PotionCapacity;
            }
            m_game.SyncPlayer1Resources();
            return;
        }

        var opener = Opener ?? m_game.Hero;
        var owner = m_game.SlotOf(opener);
        if (owner == m_game.Player1)
            m_game.Potions = Math.Min(owner.Character.PotionCapacity, m_game.Potions + 1);
        else
            owner.Potions = Math.Min(owner.Character.PotionCapacity, owner.Potions + 1);
        m_game.SyncPlayer1Resources();
    }

    private GameInput ActiveInput(CoopInput input) =>
        Opener == m_game.Hero2 ? input.Player2 : input.Player1;

    private void Remember(CoopInput input)
    {
        m_prev1 = input.Player1;
        m_prev2 = input.Player2;
    }

    private static int Edge(int now, int prev) => now != 0 && now != prev ? Math.Sign(now) : 0;

    private static bool Pressed(GameInput now, GameInput prev) =>
        now.Attack && !prev.Attack || now.Jump && !prev.Jump;
}
