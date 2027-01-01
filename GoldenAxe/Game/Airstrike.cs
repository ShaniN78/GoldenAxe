using System;
using System.Collections.Generic;

namespace GoldenAxe;

internal enum AirstrikeCue : byte
{
    Flyby,
    Explosion
}

internal sealed class AirstrikeBomb
{
    public int Id { get; init; }
    public double X { get; set; }
    public double Z { get; set; }
    public double Y { get; set; }
    public double Ground { get; set; }
    public int DropTick { get; init; }
    public int FallTicks { get; init; }
    public int DetonateTick { get; set; } = -1;
    public bool Dropped => true;
    public bool Falling => DetonateTick < 0;
    public bool Exploding { get; set; }
    public int ExplosionAge { get; set; }
    public float BlastScale { get; init; }
}

/// <summary>
/// Presentation-only stealth-bomber airstrike that accompanies Ax Battler's magic.
/// Combat damage, hit frames, invulnerability and spell duration stay on the arcade path.
/// </summary>
internal sealed class Airstrike
{
    public const string ModelPath = "props/psychedelic_stealth_bomber.glb";
    public const float ModelWingspanMeters = 6f;
    public const float ModelLengthMeters = 3f;
    public const float ViewportWidthFraction = 0.40f;
    public const float CameraPitchRadians = 0.20f;
    public const int ExplosionLifetime = 18;

    private readonly List<AirstrikeBomb> m_bombs = [];
    private readonly List<int> m_dropTicks = [];
    private Game m_game;
    private double m_startX, m_endX, m_laneZ, m_altitude;
    private bool m_flybyPlayed;

    public bool Active { get; private set; }
    public int Tick { get; private set; }
    public int Level { get; private set; }
    public int FlightDuration { get; private set; }
    public int TotalDuration { get; private set; }
    public int BombCount => m_bombs.Count;
    public int PlannedBombCount { get; private set; }
    public double X { get; private set; }
    public double Z { get; private set; }
    public double Y { get; private set; }
    public double Bank { get; private set; }
    public double ShadowX { get; private set; }
    public double ShadowZ { get; private set; }
    public double ShadowY { get; private set; }
    public float FlightProgress { get; private set; }
    public bool SkyDarken => Active && Level >= 4;
    public float SkyDarkenAmount => SkyDarken ? 0.42f * Envelope() : 0f;
    public IReadOnlyList<AirstrikeBomb> Bombs => m_bombs;
    public int LastDetonationTick { get; private set; } = -1;
    public int DetonationCount { get; private set; }

    public static bool IsIdo(HeroDefinition character) =>
        character != null && string.Equals(character.MagicKey, "ax", StringComparison.OrdinalIgnoreCase);

    public static int SalvoSize(int magicLevel) => magicLevel switch
    {
        <= 1 => 4,
        2 => 7,
        3 => 11,
        _ => 18
    };

    public static int FlightTicks(int magicLevel) => magicLevel switch
    {
        <= 1 => 300,
        2 => 292,
        3 => 300,
        _ => 308
    };

    public static float BlastScaleFor(int magicLevel) => magicLevel switch
    {
        <= 1 => 1f,
        2 => 1.25f,
        3 => 1.55f,
        _ => 1.9f
    };

    public static float ShakeStrength(int magicLevel) => magicLevel switch
    {
        <= 1 => 1f,
        2 => 1.4f,
        3 => 2.1f,
        _ => 3.0f
    };

    public void TryStart(Game game)
    {
        if (game == null || !IsIdo(game.MagicCharacter) || game.MagicTick < 0)
            return;

        Reset();
        m_game = game;
        Active = true;
        Tick = 0;
        Level = Math.Clamp(game.MagicLevel, 1, 4);
        FlightDuration = FlightTicks(Level);
        PlannedBombCount = SalvoSize(Level);
        TotalDuration = FlightDuration + 28 + ExplosionLifetime;
        m_startX = game.Progress - 90;
        m_endX = game.Progress + ArcadeData.Width + 90;
        m_laneZ = game.Hero.Z;
        m_altitude = Level >= 4 ? 128 : Level == 3 ? 120 : 112;
        ScheduleDrops();
        SamplePose();
        PlayFlyby();
    }

    public void TickAirstrike(Game game)
    {
        if (!Active)
            return;
        m_game = game ?? m_game;
        Tick++;
        SamplePose();
        DropDueBombs();
        AdvanceBombs();
        if (Tick >= TotalDuration && m_bombs.TrueForAll(b => !b.Falling && (!b.Exploding || b.ExplosionAge >= ExplosionLifetime)))
            Reset();
    }

    public void Reset()
    {
        Active = false;
        Tick = 0;
        Level = 0;
        FlightDuration = 0;
        TotalDuration = 0;
        PlannedBombCount = 0;
        FlightProgress = 0;
        X = Z = Y = Bank = 0;
        ShadowX = ShadowZ = ShadowY = 0;
        LastDetonationTick = -1;
        DetonationCount = 0;
        m_bombs.Clear();
        m_dropTicks.Clear();
        m_flybyPlayed = false;
        m_game = null;
    }

    public (int X, int Y) SampleShake()
    {
        if (!Active || LastDetonationTick < 0)
            return default;
        var age = Tick - LastDetonationTick;
        var window = Level >= 3 ? 10 : 7;
        if (age < 0 || age >= window)
            return default;
        var strength = ShakeStrength(Level) * (1f - age / (float)window);
        ReadOnlySpan<int> horizontal = [1, -1, 1, 0, -1, 1];
        ReadOnlySpan<int> vertical = [-1, 1, 0, -1, 1, 0];
        var phase = age % horizontal.Length;
        return ((int)Math.Round(horizontal[phase] * strength), (int)Math.Round(vertical[phase] * strength * 0.55));
    }

    public float FloorFlash()
    {
        if (!Active)
            return 0f;
        var flash = 0f;
        foreach (var bomb in m_bombs)
        {
            if (!bomb.Exploding)
                continue;
            var life = 1f - bomb.ExplosionAge / (float)ExplosionLifetime;
            flash = Math.Max(flash, life * (0.35f + 0.18f * Level));
        }
        return flash;
    }

    private void ScheduleDrops()
    {
        m_dropTicks.Clear();
        var first = Math.Max(10, FlightDuration * 28 / 100);
        var last = Math.Max(first + 1, FlightDuration * 78 / 100);
        for (var i = 0; i < PlannedBombCount; i++)
        {
            var t = PlannedBombCount == 1 ? 0.5 : i / (double)(PlannedBombCount - 1);
            var stagger = Level >= 2 ? (i % 2) * 1 : 0;
            m_dropTicks.Add(first + (int)Math.Round(t * (last - first)) + stagger);
        }
    }

    private void SamplePose()
    {
        var t = FlightDuration <= 0 ? 1f : Math.Clamp(Tick / (float)FlightDuration, 0f, 1f);
        FlightProgress = t;
        var glide = Glide(t);
        X = m_startX + (m_endX - m_startX) * glide;
        Z = m_laneZ + Math.Sin(t * Math.PI) * (Level >= 3 ? 22 : 14);
        var ground = GroundAt(X, Z);
        Y = ground - m_altitude - Math.Sin(t * Math.PI) * 6;
        Bank = Math.Sin(t * Math.PI) * (Level >= 3 ? 0.16 : 0.10);
        ShadowX = X;
        ShadowZ = Z;
        ShadowY = ground;
    }

    private void DropDueBombs()
    {
        for (var i = m_bombs.Count; i < m_dropTicks.Count; i++)
        {
            if (Tick < m_dropTicks[i])
                break;
            var spread = (i - (PlannedBombCount - 1) * 0.5) * (Level >= 4 ? 16 : Level == 3 ? 18 : 22);
            var zJitter = ((i * 17) % 9) - 4;
            var x = X + spread * 0.15;
            var z = Z + zJitter;
            var ground = GroundAt(x, z);
            m_bombs.Add(new AirstrikeBomb
            {
                Id = i,
                X = x,
                Z = z,
                Y = Y + 6,
                Ground = ground,
                DropTick = Tick,
                FallTicks = Level >= 3 ? 16 : 18,
                BlastScale = BlastScaleFor(Level)
            });
        }
    }

    private void AdvanceBombs()
    {
        foreach (var bomb in m_bombs)
        {
            if (bomb.Falling)
            {
                var age = Tick - bomb.DropTick;
                var u = Math.Clamp(age / (double)Math.Max(1, bomb.FallTicks), 0, 1);
                bomb.Y = (Y + 6) + (bomb.Ground - (Y + 6)) * (u * u);
                bomb.X += 0.35;
                if (u >= 1 || bomb.Y >= bomb.Ground - 0.5)
                {
                    bomb.Y = bomb.Ground;
                    bomb.DetonateTick = Tick;
                    bomb.Exploding = true;
                    bomb.ExplosionAge = 0;
                    LastDetonationTick = Tick;
                    DetonationCount++;
                    PlayExplosion(bomb);
                }
            }
            else if (bomb.Exploding)
            {
                bomb.ExplosionAge++;
                if (bomb.ExplosionAge >= ExplosionLifetime)
                    bomb.Exploding = false;
            }
        }
    }

    private double GroundAt(double x, double z)
    {
        if (m_game == null)
            return StageFallbackGround;
        var ground = m_game.Ground(x, z);
        if (ground is > 3840 and < 5248)
            return ground;
        var heroGround = m_game.Ground(m_game.Hero.X, m_game.Hero.Z);
        return heroGround is > 3840 and < 5248 ? heroGround : StageFallbackGround;
    }

    private const double StageFallbackGround = 4864;

    /// <summary>Keeps the ends smooth and slows the middle of the pass so the banner can be read.</summary>
    internal static float Glide(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return t + 0.11f * MathF.Sin(t * MathF.PI * 2f);
    }

    private float Envelope()
    {
        if (TotalDuration <= 0)
            return 0f;
        var fadeIn = Math.Clamp(Tick / 10f, 0f, 1f);
        var fadeOut = Math.Clamp((TotalDuration - Tick) / 14f, 0f, 1f);
        return Math.Min(fadeIn, fadeOut);
    }

    private void PlayFlyby()
    {
        if (m_flybyPlayed || m_game == null)
            return;
        m_flybyPlayed = true;
        m_game.EmitAirstrike(AirstrikeCue.Flyby, X);
    }

    private void PlayExplosion(AirstrikeBomb bomb) => m_game?.EmitAirstrike(AirstrikeCue.Explosion, bomb.X);
}
