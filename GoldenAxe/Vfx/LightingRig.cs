using System;

namespace GoldenAxe;

/// <summary>Per-frame lighting: stage key/rim plus up to eight point lights. No heap traffic after construction.</summary>
internal sealed class LightingRig
{
    public const int MaxPointLights = 8;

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

        Begin(StageLighting.For(game.AreaIndex, game.IsCamp));
        var tick = game.TickCount;

        foreach (var actor in game.Actors)
        {
            if (actor.IsGone)
                continue;
            if (actor.Kind == ActorKind.Campfire)
                TryAdd(Torch(actor.X, actor.Y - 10, actor.Z, tick, actor.Id, 1.15f, 92f));
            else if (actor.Kind == ActorKind.Flame)
                TryAdd(Dragon(actor.X, actor.Y - 8, actor.Z, tick, actor.Id));
            else if (actor.IsMount && actor.FlameStarted)
                TryAdd(Dragon(actor.X + actor.Facing * 28, actor.Y - 12, actor.Z, tick, actor.Id));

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

        if (game.MagicTick >= 0)
        {
            MagicColor(game.Character.MagicKey, out var r, out var g, out var b);
            var age = game.MagicTick;
            var fade = age < 8 ? age / 8f : Math.Clamp(1f - (age - 8) / (float)Math.Max(12, game.MagicDuration), 0.2f, 1f);
            TryAdd(new PointLight
            {
                X = (float)game.Hero.X,
                Y = (float)(game.Hero.Y - 24),
                Z = (float)game.Hero.Z,
                R = r, G = g, B = b,
                Radius = 140f,
                Intensity = 1.55f * fade,
                Kind = PointLightKind.Magic
            });
        }
    }

    public void Shade(float nx, float ny, float nz, float wx, float wy, float wz,
        float albedoR, float albedoG, float albedoB, bool flash,
        out float litR, out float litG, out float litB)
    {
        var len = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
        if (len > 1e-6f)
        {
            nx /= len;
            ny /= len;
            nz /= len;
        }

        var stage = Stage;
        var sl = MathF.Sqrt(stage.SunX * stage.SunX + stage.SunY * stage.SunY + stage.SunZ * stage.SunZ);
        var ndotl = Math.Max((nx * stage.SunX + ny * stage.SunY + nz * stage.SunZ) / Math.Max(sl, 1e-5f), 0f);
        var rim = MathF.Pow(1f - Math.Max(nz, 0f), 2.2f) * stage.RimStrength;
        litR = albedoR * (stage.AmbientR + stage.SunR * ndotl) + stage.RimR * rim;
        litG = albedoG * (stage.AmbientG + stage.SunG * ndotl) + stage.RimG * rim;
        litB = albedoB * (stage.AmbientB + stage.SunB * ndotl) + stage.RimB * rim;

        for (var i = 0; i < m_count; i++)
        {
            ref readonly var light = ref m_lights[i];
            var dx = wx - light.X;
            var dy = wy - light.Y;
            var dz = wz - light.Z;
            var distSq = dx * dx + dy * dy + dz * dz;
            var radiusSq = light.Radius * light.Radius;
            if (distSq >= radiusSq)
                continue;
            var dist = MathF.Sqrt(distSq);
            var atten = 1f - dist / light.Radius;
            atten *= atten * light.Intensity;
            var lx = dist > 1e-4f ? -dx / dist : 0f;
            var ly = dist > 1e-4f ? -dy / dist : 1f;
            var lz = dist > 1e-4f ? -dz / dist : 0f;
            // Shader normals are Y-up; arcade Y is down, so flip the light's Y.
            var ndot = Math.Max(nx * lx + ny * -ly + nz * lz, 0.18f);
            var contrib = atten * ndot;
            litR += albedoR * light.R * contrib;
            litG += albedoG * light.G * contrib;
            litB += albedoB * light.B * contrib;
        }

        if (flash)
        {
            litR = litR * 0.35f + 0.65f;
            litG = litG * 0.35f + 0.65f;
            litB = litB * 0.35f + 0.65f;
        }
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
