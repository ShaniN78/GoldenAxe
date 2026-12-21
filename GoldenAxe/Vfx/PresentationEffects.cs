using System;

namespace GoldenAxe;

/// <summary>
/// Presentation-only lighting and particles. Reads gameplay state and never writes it back.
/// </summary>
internal sealed class PresentationEffects
{
    private const int TrackCapacity = 64;
    private readonly ParticlePool m_pool = new();
    private readonly LightingRig m_rig = new();
    private readonly ActorTrack[] m_tracks = new ActorTrack[TrackCapacity];
    private int m_trackCount;
    private int m_lastTick = int.MinValue;
    private int m_lastMagicTick = -1;
    private int m_ambientCursor;
    private bool m_enabled = true;

    public bool Enabled
    {
        get => m_enabled;
        set
        {
            if (m_enabled == value)
                return;
            m_enabled = value;
            if (!value)
                Reset();
        }
    }

    public LightingRig Rig => m_rig;

    public ParticlePool Pool => m_pool;

    public int LiveParticles => m_pool.LiveCount;

    public void Reset()
    {
        m_pool.Clear();
        m_rig.Begin(StageLighting.Default);
        m_trackCount = 0;
        m_lastTick = int.MinValue;
        m_lastMagicTick = -1;
        m_ambientCursor = 0;
    }

    public void Update(Game game, float elapsed)
    {
        if (!m_enabled)
            return;
        m_rig.Collect(game);
        if (game == null)
        {
            m_pool.Update(elapsed);
            return;
        }

        var tickAdvanced = game.TickCount != m_lastTick;
        if (tickAdvanced)
        {
            EmitFromGame(game);
            m_lastTick = game.TickCount;
        }
        m_pool.Update(elapsed <= 0f ? 1f / 60f : elapsed);
    }

    public void Composite(Span<int> hdFrame, int width, int height, Game game)
    {
        if (!m_enabled)
            return;
        HdLightingGrade.Apply(hdFrame, width, height, m_rig, game);
        ParticleRenderer.Draw(hdFrame, width, height, m_pool);
        HdLightingGrade.ForceOpaque(hdFrame, width * height);
    }

    private void EmitFromGame(Game game)
    {
        MarkUnseen();
        foreach (var actor in game.Actors)
        {
            if (actor.State == FighterState.Gone && actor.PickupTick < 0)
                continue;
            ref var track = ref Track(actor.Id);
            var first = !track.Seen || track.Id != actor.Id;
            var screen = game.ProjectView(actor.X, actor.Z, actor.Y);
            var hx = (float)screen.X * HdAssetKeys.Scale;
            var hy = (float)screen.Y * HdAssetKeys.Scale;

            if (actor.Kind is ActorKind.Potion or ActorKind.CampPotion or ActorKind.Food)
            {
                if (first || actor.PickupTick >= 0 && track.PickupTick < 0)
                    SpawnSparkles(hx, hy - 8, actor.Kind == ActorKind.Food ? (byte)255 : (byte)90,
                        actor.Kind == ActorKind.Food ? (byte)210 : (byte)170, actor.Kind == ActorKind.Food ? (byte)80 : (byte)255, 10);
                else if ((game.TickCount + actor.Id) % 8 == 0)
                    SpawnSparkles(hx, hy - 6, 120, 190, 255, 1);
            }

            if (!first)
            {
                if (actor.Flash > 0 && track.Flash <= 0)
                    SpawnHit(hx, hy - 28);
                if (IsMeleeSwing(actor) && !track.Swinging)
                    SpawnSlash(hx, hy - 36, actor.Facing);
                if (actor.State is FighterState.Dashing || actor.State == FighterState.RunningToPosition)
                {
                    if ((game.TickCount + actor.Id) % 3 == 0)
                        SpawnDust(hx, hy, actor.Facing);
                }
                if (Landed(actor, track))
                    SpawnDust(hx, hy, actor.Facing, 7);
            }

            if (actor.Kind == ActorKind.Flame || actor.IsMount && actor.FlameStarted)
                SpawnBreath(hx + actor.Facing * 36, hy - 20, actor.Facing);

            track.Id = actor.Id;
            track.State = actor.State;
            track.Flash = actor.Flash;
            track.PickupTick = actor.PickupTick;
            track.Y = actor.Y;
            track.Ground = game.Ground(actor.X, actor.Z);
            track.Swinging = IsMeleeSwing(actor);
            track.Seen = true;
        }
        CompactTracks();

        if (game.MagicTick >= 0)
        {
            var hero = game.ProjectView(game.Hero.X, game.Hero.Z, game.Hero.Y);
            SpawnMagic(game, (float)hero.X * HdAssetKeys.Scale, (float)hero.Y * HdAssetKeys.Scale);
            m_lastMagicTick = game.MagicTick;
        }
        else
            m_lastMagicTick = -1;

        SpawnAmbient(game);
    }

    private void SpawnAmbient(Game game)
    {
        var stage = m_rig.Stage;
        m_ambientCursor++;
        if (stage.Embers && m_ambientCursor % 2 == 0)
        {
            var x = Hash(game.TickCount, 17) % (ArcadeData.Width * HdAssetKeys.Scale);
            var y = ArcadeData.Height * HdAssetKeys.Scale - 40 - Hash(game.TickCount, 91) % 180;
            m_pool.TrySpawn(new Particle
            {
                X = x, Y = y, Vx = 8f - Hash(game.TickCount, 3) % 16, Vy = -18f - Hash(game.TickCount, 5) % 12,
                Life = 1.4f, MaxLife = 1.4f, Size = 2.2f, R = 255, G = 140, B = 40,
                Kind = ParticleKind.Ember, Additive = true
            });
        }
        if (stage.DustMotes && m_ambientCursor % 3 == 0)
        {
            var x = Hash(game.TickCount, 29) % (ArcadeData.Width * HdAssetKeys.Scale);
            var y = 80 + Hash(game.TickCount, 53) % 520;
            m_pool.TrySpawn(new Particle
            {
                X = x, Y = y, Vx = 6f, Vy = -3f,
                Life = 2.2f, MaxLife = 2.2f, Size = 1.6f, R = 255, G = 236, B = 190,
                Kind = ParticleKind.Mote, Additive = true
            });
        }

        foreach (var actor in game.Actors)
        {
            if (actor.Kind != ActorKind.Campfire || actor.IsGone)
                continue;
            var screen = game.ProjectView(actor.X, actor.Z, actor.Y - 12);
            m_pool.TrySpawn(new Particle
            {
                X = (float)screen.X * HdAssetKeys.Scale + (Hash(game.TickCount, actor.Id) % 9) - 4,
                Y = (float)screen.Y * HdAssetKeys.Scale,
                Vx = 4f - Hash(game.TickCount, actor.Id + 3) % 8,
                Vy = -28f,
                Life = 0.9f, MaxLife = 0.9f, Size = 2.4f, R = 255, G = 150, B = 40,
                Kind = ParticleKind.Ember, Additive = true
            });
        }
    }

    private void SpawnSlash(float x, float y, int facing)
    {
        for (var i = 0; i < 10; i++)
        {
            var t = i / 9f;
            var arc = (t - 0.5f) * 1.4f;
            m_pool.TrySpawn(new Particle
            {
                X = x + facing * (10 + t * 42),
                Y = y + MathF.Sin(arc) * 22f - t * 8f,
                Vx = facing * (40f + t * 30f),
                Vy = -10f + t * 18f,
                Life = 0.16f + t * 0.08f,
                MaxLife = 0.24f,
                Size = 3.4f - t * 1.6f,
                R = 255, G = 236, B = 170,
                Kind = ParticleKind.Trail, Additive = true
            });
        }
    }

    private void SpawnHit(float x, float y)
    {
        for (var i = 0; i < 12; i++)
        {
            var angle = i * 0.52f;
            m_pool.TrySpawn(new Particle
            {
                X = x, Y = y,
                Vx = MathF.Cos(angle) * (50f + i * 4f),
                Vy = MathF.Sin(angle) * (40f + i * 3f) - 20f,
                Life = 0.22f, MaxLife = 0.22f, Size = 2.6f,
                R = 255, G = 230, B = 140,
                Kind = ParticleKind.Spark, Additive = true
            });
        }
        m_pool.TrySpawn(new Particle
        {
            X = x, Y = y, Vx = 0, Vy = 0,
            Life = 0.10f, MaxLife = 0.10f, Size = 10f,
            R = 255, G = 245, B = 210,
            Kind = ParticleKind.Spark, Additive = true
        });
    }

    private void SpawnDust(float x, float y, int facing, int count = 3)
    {
        for (var i = 0; i < count; i++)
        {
            m_pool.TrySpawn(new Particle
            {
                X = x + (i - count / 2) * 3f,
                Y = y - 2f,
                Vx = -facing * (12f + i * 4f),
                Vy = -10f - i,
                Life = 0.38f, MaxLife = 0.38f, Size = 3.2f,
                R = 196, G = 176, B = 140,
                Kind = ParticleKind.Dust, Additive = false
            });
        }
    }

    private void SpawnMagic(Game game, float x, float y)
    {
        LightingRig.MagicColor(game.Character.MagicKey, out var r, out var g, out var b);
        var rb = (byte)(r * 255f);
        var gb = (byte)(g * 255f);
        var bb = (byte)(b * 255f);
        var key = game.Character.MagicKey;
        var count = key == "gilius" ? 5 : 4;
        for (var i = 0; i < count; i++)
        {
            var spark = key == "gilius";
            m_pool.TrySpawn(new Particle
            {
                X = x + (Hash(game.MagicTick, i) % 36) - 18,
                Y = y - 20 - Hash(game.MagicTick, i + 4) % 24,
                Vx = spark ? (Hash(game.MagicTick, i + 7) % 80) - 40 : (Hash(game.MagicTick, i + 7) % 20) - 10,
                Vy = spark ? (Hash(game.MagicTick, i + 9) % 80) - 40 : -30f - Hash(game.MagicTick, i) % 16,
                Life = spark ? 0.18f : 0.55f,
                MaxLife = spark ? 0.18f : 0.55f,
                Size = spark ? 2.2f : 3.4f,
                R = rb, G = gb, B = bb,
                Kind = ParticleKind.Magic, Additive = true
            });
        }
    }

    private void SpawnBreath(float x, float y, int facing)
    {
        for (var i = 0; i < 3; i++)
        {
            m_pool.TrySpawn(new Particle
            {
                X = x + facing * i * 6,
                Y = y + i,
                Vx = facing * (40f + i * 10f),
                Vy = -8f + i * 3f,
                Life = 0.28f, MaxLife = 0.28f, Size = 4.2f - i * 0.6f,
                R = 255, G = (byte)(120 - i * 20), B = 30,
                Kind = ParticleKind.Ember, Additive = true
            });
        }
    }

    private void SpawnSparkles(float x, float y, byte r, byte g, byte b, int count)
    {
        for (var i = 0; i < count; i++)
        {
            m_pool.TrySpawn(new Particle
            {
                X = x + (i - count / 2) * 2.4f,
                Y = y,
                Vx = (i - count / 2) * 10f,
                Vy = -24f - i,
                Life = 0.45f, MaxLife = 0.45f, Size = 2.1f,
                R = r, G = g, B = b,
                Kind = ParticleKind.Sparkle, Additive = true
            });
        }
    }

    private static bool IsMeleeSwing(Fighter actor) =>
        actor.State == FighterState.Attacking && actor.Kind is ActorKind.Hero or ActorKind.DeathAdder
            or ActorKind.Heninger or ActorKind.Longmoan or ActorKind.BadBrother or ActorKind.Amazon
            or ActorKind.Knight or ActorKind.Skeleton;

    private static bool Landed(Fighter actor, in ActorTrack track)
    {
        var airborne = track.State is FighterState.Jumping or FighterState.Falling or FighterState.Flying
            or FighterState.Collapsing;
        var grounded = actor.State is FighterState.Idle or FighterState.Walking or FighterState.Down
            or FighterState.Crouching;
        return airborne && grounded;
    }

    private void MarkUnseen()
    {
        for (var i = 0; i < m_trackCount; i++)
            m_tracks[i].Seen = false;
    }

    private ref ActorTrack Track(int id)
    {
        for (var i = 0; i < m_trackCount; i++)
        {
            if (m_tracks[i].Id == id)
                return ref m_tracks[i];
        }
        if (m_trackCount < TrackCapacity)
        {
            m_tracks[m_trackCount] = new ActorTrack { Id = id };
            return ref m_tracks[m_trackCount++];
        }
        return ref m_tracks[0];
    }

    private void CompactTracks()
    {
        var write = 0;
        for (var i = 0; i < m_trackCount; i++)
        {
            if (!m_tracks[i].Seen)
                continue;
            m_tracks[write++] = m_tracks[i];
        }
        m_trackCount = write;
    }

    private static int Hash(int a, int b)
    {
        unchecked
        {
            var h = a * 374761393 + b * 668265263;
            h = (h ^ (h >> 13)) * 1274126177;
            return h & 0x7fffffff;
        }
    }

    private struct ActorTrack
    {
        public int Id;
        public FighterState State;
        public int Flash;
        public int PickupTick;
        public double Y;
        public double Ground;
        public bool Swinging;
        public bool Seen;
    }
}
