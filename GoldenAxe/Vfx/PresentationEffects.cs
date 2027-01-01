using System;

namespace GoldenAxe;

/// <summary>
/// Presentation-only lighting and particles. Reads gameplay state and never writes it back.
/// </summary>
internal sealed class PresentationEffects
{
    private readonly ParticlePool m_pool = new();
    private readonly LightingRig m_rig = new();
    private ActorTrack[] m_tracks = new ActorTrack[64];
    private int m_trackCount;
    private Game m_game;
    private double m_cameraX, m_cameraY;
    private int m_lastTick = int.MinValue;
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
        m_game = null;
        m_lastTick = int.MinValue;
        m_ambientCursor = 0;
    }

    public void Update(Game game, float elapsed, bool world3D = false)
    {
        if (!m_enabled)
            return;
        // Actor IDs restart on load and area changes. Camp restarts the same game's clock.
        if (game != m_game || game != null && game.TickCount < m_lastTick)
        {
            Reset();
            m_game = game;
        }
        m_rig.Collect(game);
        if (game == null)
        {
            m_pool.Update(elapsed);
            return;
        }

        var tickAdvanced = game.TickCount != m_lastTick;
        if (tickAdvanced)
        {
            // Move existing particles with the scene before adding this tick's emissions.
            if (m_lastTick != int.MinValue)
                m_pool.Scroll((float)(game.ViewCamera.X - m_cameraX) * HdAssetKeys.Scale,
                    (float)(game.ViewCamera.Y - m_cameraY) * HdAssetKeys.Scale);
            (m_cameraX, m_cameraY) = (game.ViewCamera.X, game.ViewCamera.Y);
            EmitFromGame(game);
            if (world3D && Stage1Environment3D.IsActive(game))
                SpawnFireEmbers(game);
            m_lastTick = game.TickCount;
        }
        m_pool.Update(elapsed <= 0f ? 1f / 60f : elapsed);
    }

    public void Composite(Span<int> hdFrame, int width, int height, Game game, bool world3D = false)
    {
        if (!m_enabled)
            return;
        if (!world3D)
            HdLightingGrade.Apply(hdFrame, width, height, m_rig, game);
        ParticleRenderer.Draw(hdFrame, width, height, m_pool);
        if (!world3D)
            HdLightingGrade.ForceOpaque(hdFrame, width * height);
    }

    private void EmitFromGame(Game game)
    {
        foreach (var actor in game.Actors)
        {
            if (actor.State == FighterState.Gone)
                continue;
            ref var track = ref Track(actor.Id, out var first);
            var screen = game.ProjectView(actor.X, actor.Z, actor.Y);
            var hx = (float)screen.X * HdAssetKeys.Scale;
            var hy = (float)screen.Y * HdAssetKeys.Scale;

            if (actor.Kind is ActorKind.Potion or ActorKind.CampPotion or ActorKind.Food)
            {
                if (first)
                    SpawnPickup(actor.Kind, hx, hy);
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

            track.State = actor.State;
            track.Flash = actor.Flash;
            track.Swinging = IsMeleeSwing(actor);
            track.Tick = game.TickCount;
        }
        CompactTracks(game.TickCount);

        // Collected items have already left Actors. Catch collections between rendered ticks.
        for (var i = 0; i < game.FadingPickups.Count; i++)
        {
            var pickup = game.FadingPickups[i];
            if (pickup.PickupTick <= m_lastTick)
                continue;
            var screen = game.ProjectView(pickup.X, pickup.Z, pickup.Y);
            SpawnPickup(pickup.Kind, (float)screen.X * HdAssetKeys.Scale, (float)screen.Y * HdAssetKeys.Scale);
        }

        if (game.MagicTick >= 0)
        {
            var hero = game.ProjectView(game.MagicCaster.X, game.MagicCaster.Z, game.MagicCaster.Y);
            SpawnMagic(game, (float)hero.X * HdAssetKeys.Scale, (float)hero.Y * HdAssetKeys.Scale);
        }

        SpawnAirstrike(game);

        SpawnAmbient(game);
        SpawnRuneChest(game);
    }

    private void SpawnRuneChest(Game game)
    {
        if (game.RuneChests?.Chest is not { } chest)
            return;
        var screen = game.ProjectView(chest.X, chest.Z, game.Ground(chest.X, chest.Z));
        var hx = (float)screen.X * HdAssetKeys.Scale;
        var hy = (float)screen.Y * HdAssetKeys.Scale;
        if (!chest.Solved && game.TickCount % 6 == 0)
        {
            var count = chest.Birthday ? 3 : 1;
            for (var i = 0; i < count; i++)
            {
                m_pool.TrySpawn(new Particle
                {
                    X = hx + i * 2 - 2,
                    Y = hy - 4,
                    Vx = 0, Vy = -12,
                    Life = 0.45f, MaxLife = 0.45f, Size = 1.6f,
                    R = 255, G = 206, B = 84,
                    Kind = ParticleKind.Mote, Additive = true
                });
            }
        }
        if (game.RuneChests.LidBurstActive)
        {
            for (var i = 0; i < 6; i++)
            {
                var seed = Hash(game.RuneChests.OpenTicks, i + 11);
                m_pool.TrySpawn(new Particle
                {
                    X = hx + (seed % 18) - 9,
                    Y = hy - 6 - seed % 8,
                    Vx = (seed >> 4) % 16 - 8,
                    Vy = -18 - (seed >> 8) % 22,
                    Life = 0.55f, MaxLife = 0.55f, Size = 2.1f,
                    R = 255, G = (byte)(196 + seed % 50), B = 72,
                    Kind = ParticleKind.Sparkle, Additive = true
                });
            }
        }
        else if (chest.Solved && game.TickCount % 10 == 0)
        {
            m_pool.TrySpawn(new Particle
            {
                X = hx, Y = hy - 5, Vx = 0, Vy = -8,
                Life = 0.4f, MaxLife = 0.4f, Size = 1.4f,
                R = 255, G = 210, B = 96,
                Kind = ParticleKind.Mote, Additive = true
            });
        }
        if (game.RuneChests.BirthdayVisible && game.RuneChests.CelebrateTick % 2 == 0)
        {
            for (var i = 0; i < 8; i++)
            {
                var seed = Hash(game.RuneChests.CelebrateTick, i + 40);
                m_pool.TrySpawn(new Particle
                {
                    X = hx + (seed % 180) - 90,
                    Y = hy - 80 - seed % 40,
                    Vx = (seed >> 5) % 40 - 20,
                    Vy = -20 - (seed >> 9) % 50,
                    Life = 0.9f, MaxLife = 0.9f, Size = 2.4f,
                    R = 255, G = (byte)(180 + seed % 60), B = 70,
                    Kind = ParticleKind.Sparkle, Additive = true
                });
            }
        }
    }

    private void SpawnPickup(ActorKind kind, float x, float y)
    {
        if (kind == ActorKind.Food)
            SpawnSparkles(x, y - 8, 255, 210, 80, 10);
        else
            SpawnSparkles(x, y - 8, 90, 170, 255, 10);
    }

    private void SpawnFireEmbers(Game game)
    {
        var props = Stage1Environment3D.Instances;
        for (var i = 0; i < props.Count; i++)
        {
            var prop = props[i];
            if (prop.Kind is not (Stage1PropKind.CottageBurning or Stage1PropKind.FirePile) ||
                (game.TickCount + prop.LightId) % 4 != 0)
                continue;
            var source = Stage1Environment3D.LightFor(prop, game.TickCount);
            var screen = game.ProjectView(source.X, source.Z, source.Y);
            if (screen.X < -12 || screen.X > ArcadeData.Width + 12 || screen.Y < 0)
                continue;
            var seed = Hash(game.TickCount, prop.LightId);
            var life = 0.55f + (seed % 40) * 0.01f;
            m_pool.TrySpawn(new Particle
            {
                X = (float)screen.X * HdAssetKeys.Scale + (seed >> 6) % 49 - 24,
                Y = (float)screen.Y * HdAssetKeys.Scale,
                Vx = (seed >> 12) % 32 - 10, Vy = -48 - (seed >> 17) % 65,
                Life = life, MaxLife = life, Size = 1.6f + (seed >> 24) % 4 * 0.4f,
                R = 255, G = (byte)(130 + seed % 80), B = 38,
                Kind = ParticleKind.Ember, Additive = true
            });
        }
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
            var screen = game.ProjectView(actor.X, actor.Z, actor.Y - 14);
            var flicker = Hash(game.TickCount, actor.Id);
            m_pool.TrySpawn(new Particle
            {
                X = (float)screen.X * HdAssetKeys.Scale + (flicker % 11) - 5,
                Y = (float)screen.Y * HdAssetKeys.Scale - 4,
                Vx = 5f - Hash(game.TickCount, actor.Id + 3) % 10,
                Vy = -32f - flicker % 10,
                Life = 0.95f, MaxLife = 0.95f, Size = 2.8f, R = 255, G = 156, B = 42,
                Kind = ParticleKind.Ember, Additive = true
            });
            if (game.TickCount % 2 == 0)
            {
                m_pool.TrySpawn(new Particle
                {
                    X = (float)screen.X * HdAssetKeys.Scale + (Hash(game.TickCount, actor.Id + 9) % 7) - 3,
                    Y = (float)screen.Y * HdAssetKeys.Scale - 10,
                    Vx = 3f - Hash(game.TickCount, actor.Id + 5) % 6,
                    Vy = -22f,
                    Life = 0.45f, MaxLife = 0.45f, Size = 4.2f, R = 255, G = 188, B = 72,
                    Kind = ParticleKind.Ember, Additive = true
                });
            }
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

    private void SpawnAirstrike(Game game)
    {
        var strike = game.Airstrike;
        if (!strike.Active)
            return;
        if (strike.Tick <= strike.FlightDuration)
        {
            var left = game.ProjectView(strike.X, strike.Z - 18, strike.Y);
            var right = game.ProjectView(strike.X, strike.Z + 18, strike.Y);
            SpawnTrail((float)left.X * HdAssetKeys.Scale, (float)left.Y * HdAssetKeys.Scale, 180, 230, 255);
            SpawnTrail((float)right.X * HdAssetKeys.Scale, (float)right.Y * HdAssetKeys.Scale, 255, 80, 210);
        }
        foreach (var bomb in strike.Bombs)
        {
            if (!bomb.Exploding || bomb.ExplosionAge > 2)
                continue;
            var point = game.ProjectView(bomb.X, bomb.Z, bomb.Ground);
            var x = (float)point.X * HdAssetKeys.Scale;
            var y = (float)point.Y * HdAssetKeys.Scale;
            var count = 6 + strike.Level * 2;
            for (var i = 0; i < count; i++)
            {
                m_pool.TrySpawn(new Particle
                {
                    X = x + (Hash(game.TickCount, i) % 18) - 9,
                    Y = y - Hash(game.TickCount, i + 3) % 10,
                    Vx = (Hash(game.TickCount, i + 5) % 40) - 20,
                    Vy = -20f - Hash(game.TickCount, i + 7) % 24,
                    Life = 0.28f + strike.Level * 0.04f,
                    MaxLife = 0.28f + strike.Level * 0.04f,
                    Size = 3.2f + strike.Level * 0.4f,
                    R = 255, G = (byte)(120 + i * 8), B = (byte)(40 + (i % 2) * 80),
                    Kind = ParticleKind.Ember, Additive = true
                });
            }
        }
    }

    private void SpawnTrail(float x, float y, byte r, byte g, byte b)
    {
        m_pool.TrySpawn(new Particle
        {
            X = x, Y = y, Vx = -8f, Vy = 1.5f,
            Life = 0.35f, MaxLife = 0.35f, Size = 2.4f,
            R = r, G = g, B = b,
            Kind = ParticleKind.Trail, Additive = true
        });
    }

    private void SpawnMagic(Game game, float x, float y)
    {
        LightingRig.MagicColor(game.MagicCharacter.MagicKey, out var r, out var g, out var b);
        var rb = (byte)(r * 255f);
        var gb = (byte)(g * 255f);
        var bb = (byte)(b * 255f);
        var key = game.MagicCharacter.MagicKey;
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

    private ref ActorTrack Track(int id, out bool first)
    {
        first = false;
        for (var i = 0; i < m_trackCount; i++)
        {
            if (m_tracks[i].Id == id)
                return ref m_tracks[i];
        }
        first = true;
        if (m_trackCount == m_tracks.Length)
            Array.Resize(ref m_tracks, m_trackCount * 2);
        m_tracks[m_trackCount] = new ActorTrack { Id = id };
        return ref m_tracks[m_trackCount++];
    }

    private void CompactTracks(int tick)
    {
        var write = 0;
        for (var i = 0; i < m_trackCount; i++)
        {
            if (m_tracks[i].Tick != tick)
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
        public int Tick;
        public bool Swinging;
    }
}
