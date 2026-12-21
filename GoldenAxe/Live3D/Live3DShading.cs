using System;

namespace GoldenAxe;

/// <summary>Shared 3-point Live 3D lighting for the software rasterizer and <see cref="LightingRig"/>.</summary>
internal static class Live3DShading
{
    public static readonly StageLighting Fallback = new(
        0.32f, 0.28f, 0.24f, 1.30f, 1.14f, 0.88f, -0.40f, 0.76f, -0.52f,
        1.00f, 0.95f, 0.82f, 0.44f, 1.04f, 1.00f, 0.94f, 0.12f, false, false);

    public static void Shade(in StageLighting stage, PointLight[] lights, int lightCount,
        float nx, float ny, float nz, float wx, float wy, float wz,
        float albedoR, float albedoG, float albedoB, bool flash, bool metal,
        out float litR, out float litG, out float litB)
    {
        var len = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
        if (len > 1e-6f)
        {
            nx /= len;
            ny /= len;
            nz /= len;
        }

        albedoR = SrgbToLinear(albedoR);
        albedoG = SrgbToLinear(albedoG);
        albedoB = SrgbToLinear(albedoB);

        var hemi = Math.Clamp(ny * 0.5f + 0.5f, 0f, 1f);
        var ambR = Lerp(stage.AmbientR * 0.42f, stage.AmbientR * 1.18f + 0.10f, hemi);
        var ambG = Lerp(stage.AmbientG * 0.38f, stage.AmbientG * 1.12f + 0.08f, hemi);
        var ambB = Lerp(stage.AmbientB * 0.48f, stage.AmbientB * 1.05f + 0.10f, hemi);

        var sl = MathF.Sqrt(stage.SunX * stage.SunX + stage.SunY * stage.SunY + stage.SunZ * stage.SunZ);
        var lx = stage.SunX / Math.Max(sl, 1e-5f);
        var ly = stage.SunY / Math.Max(sl, 1e-5f);
        // Stage sun Z is authored for the 2D/HD frame. Live 3D looks from foreground +Z,
        // so flip Z and keep the key on the camera-facing chest.
        var lz = -stage.SunZ / Math.Max(sl, 1e-5f);
        var ndotl = Math.Max(nx * lx + ny * ly + nz * lz, 0f);
        var wrap = Math.Max(ndotl, 0.08f * (1f - ndotl));

        var viewX = 0f;
        var viewY = 0.28f;
        var viewZ = 1f;
        var vl = MathF.Sqrt(viewX * viewX + viewY * viewY + viewZ * viewZ);
        viewX /= vl; viewY /= vl; viewZ /= vl;
        var ndotv = Math.Max(nx * viewX + ny * viewY + nz * viewZ, 0f);
        var rim = MathF.Pow(1f - ndotv, 2.4f) * stage.RimStrength;

        var hx = lx + viewX;
        var hy = ly + viewY;
        var hz = lz + viewZ;
        var hl = MathF.Sqrt(hx * hx + hy * hy + hz * hz);
        var ndoth = hl > 1e-5f ? Math.Max((nx * hx + ny * hy + nz * hz) / hl, 0f) : 0f;
        var specPower = metal ? 48f : 18f;
        var spec = MathF.Pow(ndoth, specPower) * (metal ? 0.85f : 0.22f) * ndotl;

        litR = albedoR * (ambR + stage.SunR * wrap) + stage.RimR * rim + spec;
        litG = albedoG * (ambG + stage.SunG * wrap) + stage.RimG * rim + spec;
        litB = albedoB * (ambB + stage.SunB * wrap) + stage.RimB * rim + spec * 0.92f;

        if (lights != null)
        {
            for (var i = 0; i < lightCount; i++)
            {
                ref readonly var light = ref lights[i];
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
                var plx = dist > 1e-4f ? -dx / dist : 0f;
                var ply = dist > 1e-4f ? -dy / dist : 1f;
                var plz = dist > 1e-4f ? -dz / dist : 0f;
                var ndot = Math.Max(nx * plx + ny * -ply + nz * plz, 0.12f);
                var contrib = atten * ndot;
                litR += albedoR * light.R * contrib;
                litG += albedoG * light.G * contrib;
                litB += albedoB * light.B * contrib;
            }
        }

        litR = Contrast(litR);
        litG = Contrast(litG);
        litB = Contrast(litB);
        Saturate(ref litR, ref litG, ref litB, 1.16f);

        if (flash)
        {
            litR = litR * 0.35f + 0.65f;
            litG = litG * 0.35f + 0.65f;
            litB = litB * 0.35f + 0.65f;
        }

        litR = LinearToSrgb(litR);
        litG = LinearToSrgb(litG);
        litB = LinearToSrgb(litB);
    }

    public static float SrgbToLinear(float c) => MathF.Pow(Math.Clamp(c, 0f, 1f), 2.2f);

    public static float LinearToSrgb(float c) => MathF.Pow(Math.Clamp(c, 0f, 1f), 1f / 2.2f);

    private static float Contrast(float c) => Math.Clamp((c - 0.18f) * 1.12f + 0.18f, 0f, 1.4f);

    private static void Saturate(ref float r, ref float g, ref float b, float amount)
    {
        var luma = r * 0.30f + g * 0.50f + b * 0.20f;
        r = luma + (r - luma) * amount;
        g = luma + (g - luma) * amount;
        b = luma + (b - luma) * amount;
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;
}
