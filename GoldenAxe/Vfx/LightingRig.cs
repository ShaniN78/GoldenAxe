using System;

namespace GoldenAxe;

/// <summary>Per-frame lighting: stage key/rim plus up to twelve point lights. No heap traffic after construction.</summary>
internal sealed class LightingRig
{
    public const int MaxPointLights = 12;

    private readonly PointLight[] m_lights = new PointLight[MaxPointLights];
    private int m_count;

    public StageLighting Stage { get; private set; } = StageLighting.Default;

    public int PointCount => m_count;

    public ReadOnlySpan<PointLight> Points => m_lights.AsSpan(0, m_count);

    public PointLight this[int index] => m_lights[index];

    public void Begin(StageLighting stage)
    {
        Stage = stage;
        m_count = 0;
    }

    public bool TryAdd(in PointLight light)
    {
        if (light.Intensity <= 0.01f || light.Radius <= 1f)
            return false;
        if (m_count < MaxPointLights)
        {
            m_lights[m_count++] = light;
            return true;
        }

        var weakest = 0;
        for (var i = 1; i < m_count; i++)
        {
            if (m_lights[i].Intensity < m_lights[weakest].Intensity)
                weakest = i;
        }
        if (light.Intensity <= m_lights[weakest].Intensity)
            return false;
        m_lights[weakest] = light;
        return true;
    }

    public void Collect(Game game)
    {
        if (game == null)
        {
            Begin(StageLighting.Default);
            return;
        }

        Begin(CampEnvironment3D.MoodFor(game) ?? Stage1Environment3D.MoodFor(game) ?? Stage2Environment3D.MoodFor(game) ?? Stage3Environment3D.MoodFor(game) ?? StageLighting.For(game.AreaIndex, game.IsCamp));
        var tick = game.TickCount;
        Stage1Environment3D.CollectLights(this, game);

        foreach (var actor in game.Actors)
        {
            if (actor.IsGone)
                continue;
            if (actor.Kind == ActorKind.Campfire)
            {
                if (CampEnvironment3D.IsActive(game))
                    TryAdd(CampEnvironment3D.CampfireLight(actor, tick));
                else
                    TryAdd(Torch(actor.X, actor.Y - 12, actor.Z, tick, actor.Id,
                        CampScene3D.CampfireLightIntensity, CampScene3D.CampfireLightRadius));
            }
            else if (actor.Kind == ActorKind.Flame)
                TryAdd(Dragon(actor.X, actor.Y - 8, actor.Z, tick, actor.Id));
            else if (actor.IsMount && actor.FlameStarted)
                TryAdd(Dragon(actor.X + actor.Facing * 28, actor.Y - 12, actor.Z, tick, actor.Id));

            if (actor.Kind is ActorKind.Potion or ActorKind.CampPotion)
            {
                TryAdd(new PointLight
                {
                    X = (float)actor.X,
                    Y = (float)(actor.Y - 10),
                    Z = (float)actor.Z,
                    R = 0.35f, G = 0.62f, B = 1f,
                    Radius = 48f,
                    Intensity = 0.85f,
                    Kind = PointLightKind.Magic
                });
            }

            if (actor.Flash > 0)
            {
                var pulse = Math.Clamp(actor.Flash / 6f, 0.35f, 1f);
                TryAdd(new PointLight
                {
                    X = (float)actor.X,
                    Y = (float)(actor.Y - 18),
                    Z = (float)actor.Z,
                    R = 1f, G = 0.86f, B = 0.55f,
                    Radius = 70f,
                    Intensity = 1.35f * pulse,
                    Kind = PointLightKind.Impact
                });
            }
        }

        CollectAirstrikeLights(game);
        CollectRuneChestLight(game);

        if (game.MagicTick >= 0)
        {
            MagicColor(game.MagicCharacter.MagicKey, out var r, out var g, out var b);
            var age = game.MagicTick;
            var fade = age < 8 ? age / 8f : Math.Clamp(1f - (age - 8) / (float)Math.Max(12, game.MagicDuration), 0.2f, 1f);
            TryAdd(new PointLight
            {
                X = (float)game.MagicCaster.X,
                Y = (float)(game.MagicCaster.Y - 24),
                Z = (float)game.MagicCaster.Z,
                R = r, G = g, B = b,
                Radius = 140f,
                Intensity = 1.55f * fade,
                Kind = PointLightKind.Magic
            });
        }
    }

    private void CollectAirstrikeLights(Game game)
    {
        var strike = game.Airstrike;
        if (!strike.Active)
            return;
        foreach (var bomb in strike.Bombs)
        {
            if (!bomb.Exploding)
                continue;
            var fade = 1f - bomb.ExplosionAge / (float)Airstrike.ExplosionLifetime;
            TryAdd(new PointLight
            {
                X = (float)bomb.X,
                Y = (float)(bomb.Ground - 10),
                Z = (float)bomb.Z,
                R = 1f,
                G = 0.42f + 0.12f * strike.Level,
                B = 0.18f + 0.22f * (bomb.Id % 2),
                Radius = 70f + 18f * strike.Level,
                Intensity = (1.1f + 0.35f * strike.Level) * fade,
                Kind = PointLightKind.Impact
            });
        }
        if (strike.Level >= 4)
        {
            TryAdd(new PointLight
            {
                X = (float)strike.ShadowX,
                Y = (float)(strike.ShadowY - 8),
                Z = (float)strike.ShadowZ,
                R = 1f, G = 0.38f, B = 0.12f,
                Radius = 180f,
                Intensity = 0.85f * strike.FloorFlash() + 0.25f,
                Kind = PointLightKind.Magic
            });
        }
    }

    private void CollectRuneChestLight(Game game)
    {
        if (game?.RuneChests?.Chest is not { } chest)
            return;
        var director = game.RuneChests;
        var pulse = chest.Solved ? 0.32f : 0.75f + 0.25f * MathF.Sin(game.TickCount * 0.12f);
        if (chest.Birthday && !chest.Solved)
            pulse += 0.35f;
        var radius = chest.Birthday && !chest.Solved ? 36f : RunePuzzleDirector.LightRadius;
        if (director.LidBurstActive)
        {
            var t = director.OpenTicks / (float)RunePuzzleDirector.OpenDurationTicks;
            pulse = 1.15f + 0.55f * (1f - t);
            radius = RunePuzzleDirector.BurstLightRadius;
        }
        TryAdd(new PointLight
        {
            X = (float)chest.X,
            Y = (float)(game.Ground(chest.X, chest.Z) - RunePuzzleDirector.LightHeightArcade),
            Z = (float)chest.Z,
            R = 1f, G = 0.82f, B = 0.38f,
            Radius = radius,
            Intensity = pulse,
            Kind = PointLightKind.Magic
        });
    }

    public void Shade(float nx, float ny, float nz, float wx, float wy, float wz,
        float albedoR, float albedoG, float albedoB, bool flash,
        out float litR, out float litG, out float litB, bool metal = false)
    {
        Live3DShading.Shade(Stage, m_lights, m_count, nx, ny, nz, wx, wy, wz,
            albedoR, albedoG, albedoB, flash, metal, out litR, out litG, out litB);
    }

    public void Shade(float nx, float ny, float nz, float wx, float wy, float wz,
        float albedoR, float albedoG, float albedoB, bool flash, float metallic, float roughness,
        out float litR, out float litG, out float litB)
    {
        Live3DShading.Shade(Stage, m_lights, m_count, nx, ny, nz, wx, wy, wz,
            albedoR, albedoG, albedoB, flash, metallic, roughness, out litR, out litG, out litB);
    }

    public float PointContribution(float wx, float wy, float wz)
    {
        var sum = 0f;
        for (var i = 0; i < m_count; i++)
        {
            ref readonly var light = ref m_lights[i];
            var dx = wx - light.X;
            var dy = wy - light.Y;
            var dz = wz - light.Z;
            var dist = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
            if (dist >= light.Radius)
                continue;
            var atten = 1f - dist / light.Radius;
            sum += atten * atten * light.Intensity;
        }
        return sum;
    }

    public static void MagicColor(string magicKey, out float r, out float g, out float b)
    {
        switch (magicKey)
        {
            case "tyris":
                r = 1f; g = 0.42f; b = 0.12f;
                break;
            case "gilius":
                r = 0.45f; g = 0.78f; b = 1f;
                break;
            default:
                r = 1f; g = 0.78f; b = 0.32f;
                break;
        }
    }

    private static PointLight Torch(double x, double y, double z, int tick, int id, float intensity, float radius)
    {
        var flicker = 0.82f + 0.18f * MathF.Sin(tick * 0.37f + id * 1.7f);
        return new PointLight
        {
            X = (float)x, Y = (float)y, Z = (float)z,
            R = 1f, G = 0.62f, B = 0.22f,
            Radius = radius,
            Intensity = intensity * flicker,
            Kind = PointLightKind.Torch
        };
    }

    private static PointLight Dragon(double x, double y, double z, int tick, int id)
    {
        var flicker = 0.88f + 0.12f * MathF.Sin(tick * 0.51f + id);
        return new PointLight
        {
            X = (float)x, Y = (float)y, Z = (float)z,
            R = 1f, G = 0.48f, B = 0.12f,
            Radius = 110f,
            Intensity = 1.4f * flicker,
            Kind = PointLightKind.Dragon
        };
    }
}
